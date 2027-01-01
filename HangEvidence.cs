using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

// Tray only. No messages are injected into the application. The ordinary probe
// boundary is the only trigger, and an unresponsive foreground window is required.
// https://learn.microsoft.com/windows/win32/api/wct/nf-wct-getthreadwaitchain
// https://learn.microsoft.com/windows/win32/api/wct/ns-wct-waitchain_node_info
internal sealed class HangEvidence {
    const string FileName="foreground-waits.tsv";
    const int Limit=32*1024,MaxNodes=16;
    const long Second=TimeSpan.TicksPerSecond;
    // Windows x64: 2 DWORDs and the aligned LockObject / ThreadObject union.
    // Never decode the union's object names or keep raw nodes on disk.
    [StructLayout(LayoutKind.Explicit,Size=280)]
    internal struct Node {
        [FieldOffset(0)] internal int kind;
        [FieldOffset(4)] internal int status;
        [FieldOffset(8)] internal int pid;
        [FieldOffset(12)] internal uint thread;
    }
    [DllImport("user32")] static extern bool IsHungAppWindow(IntPtr hwnd);
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
    [DllImport("advapi32",SetLastError=true)] static extern IntPtr OpenThreadWaitChainSession(uint flags,IntPtr callback);
    [DllImport("advapi32")] static extern void CloseThreadWaitChainSession(IntPtr session);
    [DllImport("advapi32",SetLastError=true)] static extern bool GetThreadWaitChain(IntPtr session,IntPtr context,uint flags,
        uint thread,ref int count,[Out] Node[] nodes,out bool cycle);
    internal enum Result { Unavailable, Busy, Unknown, Local, External, Cycle, Lock, Message, Rpc }
    readonly string folder;
    long next,reset;
    int attempts,pending;
    internal HangEvidence(string folder){this.folder=folder;}
    internal static long Birth(Fact f){
        if(f.provider!="Application Hang" || f.id!=1002)return 0;
        string field=RunReports.Field(f,"StartTime","3");
        bool hex=field.StartsWith("0x",StringComparison.OrdinalIgnoreCase);
        if(hex)field=field.Substring(2);
        long n;
        if(!long.TryParse(field,hex || field.Length<=16?NumberStyles.HexNumber:NumberStyles.None,CultureInfo.InvariantCulture,out n) || n<=0)return 0;
        try{
            long born=DateTime.FromFileTimeUtc(n).Ticks;
            return born<=f.time.ToUniversalTime().Ticks?born:0;
        }catch(ArgumentOutOfRangeException){return 0;}
    }
    // Called serially, on the pipe server. Only the cheap OS status check is synchronous.
    internal void Check(IntPtr hwnd,int pid,long since){
        long at=DateTime.UtcNow.Ticks;
        if(hwnd==IntPtr.Zero || pid<=0 || since<=0 || since>at || at<next)return;
        try{
            if(!IsHungAppWindow(hwnd))return;
            if(at>=reset){reset=at+3600*Second;attempts=0;}
            if(attempts>=30 || Interlocked.Exchange(ref pending,1)!=0)return;
            next=at+30*Second;attempts++;
            if(!ThreadPool.QueueUserWorkItem(delegate{
                try{
                    var app=AppUsage.Resolve(pid,since);
                    if(app==null || GetForegroundWindow()!=hwnd || DateTime.UtcNow.Ticks-at>Second)return;
                    Result outcome;
                    if(Capture(hwnd,pid,out outcome))Save(folder,app,at,outcome);
                }catch(Exception e){Trace.WriteLine("等待链采样跳过 "+e.GetType().Name);}
                finally{Interlocked.Exchange(ref pending,0);}
            }))Interlocked.Exchange(ref pending,0);
        }catch(Exception){Interlocked.Exchange(ref pending,0);}
    }
    internal static bool Capture(IntPtr hwnd,int pid,out Result outcome){
        outcome=Result.Unavailable;
        int owner;
        uint thread=GetWindowThreadProcessId(hwnd,out owner);
        if(thread==0 || pid!=owner || !IsHungAppWindow(hwnd))return false;
        var clock=Stopwatch.StartNew();
        // One synchronous WCT call on an isolated pool worker. No cross-process
        // traversal, privilege changes or unbounded retries if a call stalls.
        IntPtr handle=OpenThreadWaitChainSession(0,IntPtr.Zero);
        if(handle==IntPtr.Zero)return true;
        try{
            var nodes=new Node[MaxNodes];int count=MaxNodes;bool cycle;
            if(GetThreadWaitChain(handle,IntPtr.Zero,0,thread,ref count,nodes,out cycle) && clock.ElapsedMilliseconds<=1000)
                outcome=Classify(nodes,count,pid,thread,cycle);
            return GetWindowThreadProcessId(hwnd,out owner)==thread && owner==pid;
        }finally{CloseThreadWaitChainSession(handle);}
    }
    internal static Result Classify(Node[] nodes,int count,int pid,uint thread,bool cycle){
        if(count<1 || count>nodes.Length || count>MaxNodes || nodes[0].kind!=8 || nodes[0].thread!=thread ||
            nodes[0].pid!=pid || nodes[0].status==1)return Result.Unavailable;
        if(nodes[0].status==2)return Result.Busy;
        if(nodes[0].status!=3 || count<2)return Result.Unknown;
        if(cycle && count>=3)return Result.Cycle;
        for(int i=1;i<count;i++){
            if(nodes[i].kind!=8 || nodes[i].pid<=0)continue;
            if(nodes[i].pid!=pid)return Result.External;
            if(nodes[i].thread!=0 && nodes[i].thread!=thread)return Result.Local;
        }
        switch(nodes[1].kind){
            case 1:case 3:return Result.Lock;
            case 2:return Result.Message;
            case 4:case 5:case 9:return Result.Rpc;
            default:return Result.Unknown;
        }
    }
    static string Explain(Result r){
        switch(r){
            case Result.Cycle:return "Windows 检测到循环等待，存在死锁线索。";
            case Result.External:return "界面线程的等待链涉及其他进程，不能认定对方有故障。";
            case Result.Local:return "界面线程正在等待本程序内的其他线程。";
            case Result.Lock:return "界面线程正在等待同步锁，未确定锁的持有者。";
            case Result.Message:return "界面线程正在等待窗口消息返回。";
            case Result.Rpc:return "界面线程正在等待组件或进程间调用返回。";
            case Result.Busy:return "取样时界面线程处于运行状态，无法确认阻塞原因。";
            case Result.Unknown:return "取样时无法辨认等待对象。";
            default:return "等待链不可用，可能受权限、超时或线程退出影响。";
        }
    }
    internal static void Save(string folder,AppUsage.Entry app,long at,Result outcome){
        string path=Path.Combine(folder,FileName);
        Directory.CreateDirectory(folder);
        var bytes=Recorder.Utf8.GetBytes(string.Join("\t",app.identity,app.version,app.born,at,(int)outcome)+"\r\n");
        if(File.Exists(path) && new FileInfo(path).Length+bytes.Length>Limit){
            if(File.Exists(path+".previous"))File.Replace(path,path+".previous",null);
            else File.Move(path,path+".previous");
        }
        using(var fs=new FileStream(path,FileMode.Append,FileAccess.Write,FileShare.Read,1))fs.Write(bytes,0,bytes.Length);
    }
    internal static string View(string folder,ProblemFact f){
        if(f==null || f.kind!="软件无响应")return "";
        const string gap="\r\n等待链　";
        if(f.hungBorn<=0 || f.hungBorn>f.occurred || string.IsNullOrEmpty(f.identity) || f.identity.Length!=64 || string.IsNullOrEmpty(f.version))
            return gap+"历史记录缺少程序身份、版本或进程启动时间，无法还原当时的等待链。";
        long best=0;Result result=Result.Unavailable;
        try{
            foreach(string suffix in new[]{"",".previous"}){
                var file=new FileInfo(Path.Combine(folder,FileName+suffix));
                if(!file.Exists || file.Length>Limit)continue;
                using(var fs=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var reader=new StreamReader(fs)){
                    string line;
                    while((line=reader.ReadLine())!=null){
                        var c=line.Split('\t');long born,at;int kind;
                        if(c.Length!=5 || c[0]!=f.identity || c[1]!=f.version || !long.TryParse(c[2],out born) || born!=f.hungBorn ||
                            !long.TryParse(c[3],out at) || at<born || at>f.occurred || f.occurred-at>90*Second || at<=best ||
                            !int.TryParse(c[4],out kind) || kind<0 || kind>(int)Result.Rpc)continue;
                        best=at;result=(Result)kind;
                    }
                }
            }
        }catch(IOException){return gap+"本地记录暂时不可读。";}
        catch(UnauthorizedAccessException){return gap+"当前用户无权读取本地记录。";}
        if(best==0)return gap+"事件前 90 秒没有同一进程的有效现场。短时或非前台无响应可能漏采。";
        return gap+RunReports.Stamp(new DateTime(best,DateTimeKind.Utc))+" 前台窗口无响应。"+Explain(result)+
            "仅代表采样瞬间，不能推断当前状态或唯一原因。";
    }
}
