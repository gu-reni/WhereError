using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Node=HangEvidence.Node;
using Result=HangEvidence.Result;

internal static class HangEvidenceReplay {
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS hang "+label);}
    internal static void Run(bool ui){
        var nodes=new[]{new Node{kind=8,status=3,pid=42,thread=22},new Node{kind=3},new Node{kind=8,pid=42,thread=39}};
        Check(HangEvidence.Classify(nodes,2,42,22,false)==Result.Lock,"lock without inferred owner");
        Check(HangEvidence.Classify(nodes,3,42,22,false)==Result.Local,"same process thread");
        Check(HangEvidence.Classify(nodes,3,42,22,true)==Result.Cycle,"explicit wait cycle");
        nodes[2].pid=43;
        Check(HangEvidence.Classify(nodes,3,42,22,false)==Result.External,"cross process boundary");
        nodes[0].status=2;
        Check(HangEvidence.Classify(nodes,3,42,22,false)==Result.Busy,"running thread not blamed");
        nodes[0].status=1;
        Check(HangEvidence.Classify(nodes,3,42,22,true)==Result.Unavailable &&
            HangEvidence.Classify(nodes,17,42,22,true)==Result.Unavailable &&
            HangEvidence.Classify(nodes,1,42,7,false)==Result.Unavailable,"no access, exceeded budget and thread reuse");
        var root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE-hangs-"+Guid.NewGuid())).FullName;
        try{
            var now=DateTime.UtcNow.AddMinutes(-1);
            var born=now.AddMinutes(-4);
            var fields=new Dictionary<string,string>{{"AppName","Desk.exe"},{"AppVersion","1.2.3.4"},{"ExeFileName",@"C:\Example\Desk.exe"},
                 {"StartTime","0x"+born.ToFileTimeUtc().ToString("X")},{"HangType","Cross-thread"}};
            var ev=new Fact{provider="Application Hang",id=1002,time=now,record=928,fields=fields};
            var reports=new RunReports(root,now.AddHours(-1));reports.Initialize();reports.Add(ev,new List<Fact>());
            var index=new RecentProblems(root);index.Load(root,64,true);
            var target=index.facts.Single();
            Check(target.hungBorn==born.Ticks && target.identity.Length==64 && HangEvidence.View(root,target).Contains("没有同一进程"),"event creation timestamp parsed before matching");
            var app=new AppUsage.Entry{born=born.Ticks,version=target.version,identity=target.identity};
            HangEvidence.Save(root,app,now.AddSeconds(-91).Ticks,Result.Cycle);
            HangEvidence.Save(root,app,now.AddSeconds(1).Ticks,Result.Cycle);
            app.born++;HangEvidence.Save(root,app,now.AddSeconds(-1).Ticks,Result.Cycle);app.born--;
            app.version="2.0";HangEvidence.Save(root,app,now.AddSeconds(-2).Ticks,Result.Cycle);app.version=target.version;
            Check(!HangEvidence.View(root,target).Contains("循环等待"),"time bounds, process restart and version mismatch");
            HangEvidence.Save(root,app,now.AddSeconds(-14).Ticks,Result.Local);
            var detail=HangEvidence.View(root,target);
            Check(detail.Contains("本程序内") && detail.Contains("采样瞬间"),"historical snapshot clearly scoped");
            string path=Path.Combine(root,"foreground-waits.tsv");
            Check(!File.ReadAllText(path).Contains("Desk.exe"),"no executable name stored");
            File.AppendAllText(path,"broken\trow\r\n");
            Check(HangEvidence.View(root,target)==detail,"malformed row ignored");
            for(int n=0;n<700;n++)HangEvidence.Save(root,app,now.AddSeconds(-14).Ticks,Result.Local);
            Check(new FileInfo(path).Length<=32768 && new FileInfo(path+".previous").Length<=32768,"bounded rolling cache");
            target.hungBorn=0;
            Check(HangEvidence.View(root,target).Contains("历史记录缺少"),"legacy fallback");
            target.kind="软件闪退";
            Check(HangEvidence.View(root,target)=="","crash excluded");
            fields["StartTime"]="0xffffffffffffffff";
            Check(HangEvidence.Birth(ev)==0,"invalid FILETIME rejected");
        }finally{Directory.Delete(root,true);}
    }
    [System.Runtime.InteropServices.DllImport("kernel32")]
    static extern uint WaitForSingleObject(IntPtr handle,uint timeout);
    // Only our invisible fixture's window thread is blocked. Never inspect other applications.
    internal static void Live(){
        using(var ready=new ManualResetEvent(false))
        using(var mutex=new Mutex(true)){
            IntPtr hwnd=IntPtr.Zero;
            var worker=new Thread(delegate(){
                using(var window=new InvisibleForm{ShowInTaskbar=false,Opacity=0,StartPosition=FormStartPosition.Manual,
                    Location=new System.Drawing.Point(-30000,-30000)}){
                    window.Show();Application.DoEvents();hwnd=window.Handle;
                    window.BeginInvoke(new Action(()=>{}));
                    ready.Set();
                    if(WaitForSingleObject(mutex.SafeWaitHandle.DangerousGetHandle(),14000)==0)mutex.ReleaseMutex();
                }
            }){IsBackground=true};
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
            try{
                Check(ready.WaitOne(3000),"isolated UI fixture ready");
                using(var proc=Process.GetCurrentProcess()){
                    Result result;
                    Check(!HangEvidence.Capture(hwnd,-1,out result),"wrong process rejected");
                    var elapsed=Stopwatch.StartNew();
                    bool seen=false;
                    while(!seen && elapsed.ElapsedMilliseconds<8500){
                        Thread.Sleep(400);
                        seen=HangEvidence.Capture(hwnd,proc.Id,out result);
                    }
                    Console.WriteLine("Real wait chain "+seen+" "+result+" ms "+elapsed.ElapsedMilliseconds);
                    Check(seen && (result==Result.Local || result==Result.Lock),"temporary mutex wait captured without false deadlock");
                }
            }finally{mutex.ReleaseMutex();worker.Join(3000);}
            Check(!worker.IsAlive,"fixture released");
        }
    }
    sealed class InvisibleForm:Form {
        protected override bool ShowWithoutActivation{get{return true;}}
    }
}
