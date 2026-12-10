using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

public sealed class TrafficRate {
    public int pid {get;set;}
    public string name {get;set;}
    public double up {get;set;}
    public double down {get;set;}
}
public sealed class TrafficWindow {
    public long frameEndUtc {get;set;}
    public long frameProcessStart {get;set;}
    public int framePid {get;set;}
    public long frameUtc {get;set;}
    public string frameEvidence {get;set;}
    public long start {get;set;}
    public long end {get;set;}
    public TrafficRate[] top {get;set;}
    public string status {get;set;}
}

// Windows x64 ETW ABI (evntrace.h / evntcons.h). Real-time consumption only.
internal static class ProcessTraffic {
    static readonly Guid Provider=new Guid("7dd42a49-5329-4832-8dfd-43d979153a88");
    static readonly Guid SessionId=new Guid("5ffc52c1-e165-45cf-9863-ca6427b41d15");
    [StructLayout(LayoutKind.Explicit,Size=376)] struct Properties {
        [FieldOffset(0)] public uint size;
        [FieldOffset(24)] public Guid guid;
        [FieldOffset(40)] public uint clock;
        [FieldOffset(44)] public uint flags;
        [FieldOffset(48)] public uint bufferKB;
        [FieldOffset(52)] public uint minBuffers;
        [FieldOffset(56)] public uint maxBuffers;
        [FieldOffset(64)] public uint mode;
        [FieldOffset(68)] public uint flushSeconds;
        [FieldOffset(88)] public uint eventsLost;
        [FieldOffset(100)] public uint buffersLost;
        [FieldOffset(116)] public uint nameOffset;
    }
    [StructLayout(LayoutKind.Explicit,Size=448)] struct Logfile {
        [FieldOffset(8)] public IntPtr loggerName;
        [FieldOffset(28)] public uint mode;
        [FieldOffset(424)] public IntPtr callback;
    }
    [StructLayout(LayoutKind.Explicit,Size=112)] struct Record {
        [FieldOffset(12)] public int pid;
        [FieldOffset(16)] public long timestamp;
        [FieldOffset(4)] public ushort flags;
        [FieldOffset(24)] public Guid provider;
        [FieldOffset(40)] public ushort id;
        [FieldOffset(42)] public byte version;
        [FieldOffset(86)] public ushort length;
        [FieldOffset(96)] public IntPtr data;
    }
    delegate void Receive(ref Record record);
    [DllImport("advapi32",CharSet=CharSet.Unicode)] static extern uint StartTraceW(out ulong handle,string name,ref Properties props);
    [DllImport("advapi32",CharSet=CharSet.Unicode)] static extern uint ControlTraceW(ulong handle,string name,ref Properties props,uint code);
    [DllImport("advapi32")] static extern uint EnableTraceEx2(ulong handle,ref Guid provider,uint enable,byte level,ulong any,ulong all,uint timeout,IntPtr parameters);
    [DllImport("advapi32",SetLastError=true)] static extern ulong OpenTraceW(ref Logfile file);
    [DllImport("advapi32")] static extern uint ProcessTrace([In] ulong[] handles,uint count,IntPtr from,IntPtr to);
    [DllImport("advapi32")] static extern uint CloseTrace(ulong handle);

    static Properties Options(){
        return new Properties{size=376,guid=SessionId,clock=1,flags=0x20000,bufferKB=32,minBuffers=4,maxBuffers=16,mode=0x10000100,flushSeconds=1,nameOffset=120};
    }
    internal static bool Direction(int id,out bool upload){
        upload=id==10 || id==26 || id==42 || id==58;
        return upload || id==11 || id==27 || id==43 || id==59;
    }
    static void Check(uint code){if(code!=0)throw new Win32Exception((int)code);}
    // The service runs a single producer. A separate name is used for standalone validation.
    internal static TrafficWindow Measure(WaitHandle stop,string sessionName){
        var totals=new Dictionary<int,TrafficRate>();
        Receive receive=delegate(ref Record r){
            bool up;
            if(r.provider!=Provider || r.version!=0 || r.length<8 || !Direction(r.id,out up))return;
            int pid=Marshal.ReadInt32(r.data);uint bytes=unchecked((uint)Marshal.ReadInt32(r.data,4));
            TrafficRate rate;
            if(!totals.TryGetValue(pid,out rate))totals[pid]=rate=new TrafficRate{pid=pid};
            if(up)rate.up+=bytes;else rate.down+=bytes;
        };
        var window=new TrafficWindow();
        double seconds=Trace(stop,sessionName,Provider,0x30,4000,receive,window);
        var best=totals.Values.OrderByDescending(p=>p.up+p.down).Take(5).ToArray();
        foreach(var p in best){
            try{using(var process=Process.GetProcessById(p.pid))p.name=process.StartTime.ToUniversalTime().Ticks<=window.end?process.ProcessName:"已退出";}
            catch(ArgumentException){p.name="已退出";}catch(InvalidOperationException){p.name="已退出";}catch(Win32Exception){p.name="系统进程";}
            p.up/=seconds;p.down/=seconds;
        }
        window.top=best;
        return window;
    }
    internal static string FrameEvidence(List<long> stamps){
        long start,end;return FrameEvidence(stamps,false,out start,out end);
    }
    internal static string FrameEvidence(List<long> stamps,bool focused,out long start,out long end){
        start=end=0;
        if(stamps.Count<45)return null;
        stamps.Sort();
        var gaps=stamps.Zip(stamps.Skip(1),(a,b)=>(b-a)/10000.0).ToArray();
        double median=gaps.OrderBy(g=>g).ElementAt(gaps.Length/2);
        if(median<1 || median>40)return null;
        int slow=0;bool freeze=false;
        for(int i=0;i<gaps.Length;i++){
            double ms=gaps[i];
            if(ms<Math.Max(65,median*3))continue;
            if(ms>=500){
                if(!focused || i<3 || i+3>=gaps.Length)continue;
                bool stable=true;
                for(int n=1;n<=3;n++)if(gaps[i-n]<=0 || gaps[i+n]<=0 || gaps[i-n]>median*2 || gaps[i+n]>median*2)stable=false;
                if(!stable)continue;
                freeze=true;
            }
            slow++;
            if(stamps[i+1]-stamps[i]>end-start){start=stamps[i];end=stamps[i+1];}
        }
        if(!freeze && slow<2)return null;
        return (freeze?"前台画面冻结线索。":"")+"帧提交间隔中位数 "+median.ToString("0.#")+" ms，出现 "+slow+" 次长帧，最长 "+((end-start)/10000.0).ToString("0.#")+" ms。";
    }
    internal static void MeasureFrames(WaitHandle stop,TrafficWindow result){
        var dxgi=new Guid("ca11c036-0102-4a2d-a6ad-f03cfed5d3c9");
        var chains=new Dictionary<Tuple<int,long>,List<long>>();
        Receive receive=delegate(ref Record r){
            if(r.provider!=dxgi || r.id!=42 || r.version!=0)return;
            int size=(r.flags&0x20)!=0?4:8;
            if(r.length<size+4 || (Marshal.ReadInt32(r.data,size)&1)!=0)return;
            var key=Tuple.Create(r.pid,size==4?(long)Marshal.ReadInt32(r.data):Marshal.ReadInt64(r.data));
            List<long> times;
            if(!chains.TryGetValue(key,out times)){
                if(chains.Count>=128)return;
                chains[key]=times=new List<long>();
            }
            if(times.Count<8192)times.Add(r.timestamp);
        };
        var window=new TrafficWindow();
        Trace(stop,"WhereError.FrameRates",dxgi,2,4000,receive,window);
        if(window.status!=null)return;
        var sessions=new Dictionary<int,Tuple<int,long>>();
        foreach(var chain in chains.OrderByDescending(c=>c.Value.Count)){
            long begin,end;
            string evidence=FrameEvidence(chain.Value,true,out begin,out end);
            if(evidence==null)continue;
            try{using(var proc=Process.GetProcessById(chain.Key.Item1)){
                string name=proc.ProcessName;
                if(proc.SessionId==0 || name.Equals("dwm",StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("explorer",StringComparison.OrdinalIgnoreCase) || proc.StartTime.ToUniversalTime().Ticks>window.start)continue;
                // ProcessTrace delivers UTC FILETIME when raw timestamps are disabled.
                Tuple<int,long> focus;
                if(!sessions.TryGetValue(proc.SessionId,out focus))sessions[proc.SessionId]=focus=ForegroundTracker.Read(proc.SessionId);
                bool focused=focus!=null && focus.Item1==proc.Id && focus.Item2<=DateTime.FromFileTimeUtc(chain.Value.First()).Ticks;
                if(focus!=null && !focused)continue;
                evidence=FrameEvidence(chain.Value,focused,out begin,out end);
                if(evidence==null)continue;
                result.frameUtc=DateTime.FromFileTimeUtc(begin).Ticks;
                result.frameEndUtc=DateTime.FromFileTimeUtc(end).Ticks;
                result.framePid=proc.Id;
                result.frameProcessStart=proc.StartTime.ToUniversalTime().Ticks;
                result.frameEvidence=name+"（PID "+proc.Id+"） "+evidence;
                // Preserve peak intervals per 100 ms only for a detected incident.
                var points=chain.Value.Zip(chain.Value.Skip(1),(a,b)=>new {time=b,ms=(b-a)/10000.0})
                    .GroupBy(v=>v.time/1000000).Select(g=>g.OrderByDescending(v=>v.ms).First());
                result.frameEvidence+="\r\n"+string.Join("\r\n",points.Select(point=>DateTime.FromFileTimeUtc(point.time).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff")+"  帧提交间隔峰值 "+point.ms.ToString("0.0",System.Globalization.CultureInfo.InvariantCulture)+" ms"));
                break;
            }}catch(ArgumentException){}catch(InvalidOperationException){}catch(Win32Exception){}
        }
    }
    static double Trace(WaitHandle stop,string sessionName,Guid provider,ulong keywords,int duration,Receive receive,TrafficWindow window){
        var props=Options();ulong session;
        bool managed=sessionName=="WhereError.NetworkRates" || sessionName=="WhereError.FrameRates";
        if(!managed)props.guid=Guid.NewGuid();
        else if(sessionName=="WhereError.FrameRates")props.guid=new Guid("e1d76ee9-28ac-4b1f-8943-4a5467a70b8e");
        uint code=StartTraceW(out session,sessionName,ref props);
        if(code==183 && managed){
            var previous=Options();
            if(ControlTraceW(0,sessionName,ref previous,0)==0 && previous.guid==props.guid){
                Check(ControlTraceW(0,sessionName,ref previous,1));code=StartTraceW(out session,sessionName,ref props);
            }
        }
        Check(code);
        ulong reader=ulong.MaxValue;IntPtr name=IntPtr.Zero;Thread consumer=null;uint readStatus=0;
        var watch=new Stopwatch();
        try{
            name=Marshal.StringToHGlobalUni(sessionName);
            var file=new Logfile{loggerName=name,mode=0x10000100,callback=Marshal.GetFunctionPointerForDelegate(receive)};
            reader=OpenTraceW(ref file);if(reader==ulong.MaxValue)throw new Win32Exception(Marshal.GetLastWin32Error());
            var handles=new[]{reader};
            consumer=new Thread(delegate(){readStatus=ProcessTrace(handles,1,IntPtr.Zero,IntPtr.Zero);}){IsBackground=true};
            consumer.Start();
            window.start=DateTime.UtcNow.Ticks;watch.Start();
            // IPv4 (0x10) and IPv6 (0x20) are the manifest keywords for TCP/UDP events.
            Check(EnableTraceEx2(session,ref provider,1,5,keywords,0,2000,IntPtr.Zero));
            stop.WaitOne(duration);
        }finally{
            window.end=DateTime.UtcNow.Ticks;watch.Stop();
            uint stopped=ControlTraceW(session,null,ref props,1);
            if(stopped!=0 && reader!=ulong.MaxValue){CloseTrace(reader);reader=ulong.MaxValue;}
            if(consumer!=null)consumer.Join();
            if(reader!=ulong.MaxValue)CloseTrace(reader);
            if(name!=IntPtr.Zero)Marshal.FreeHGlobal(name);
            GC.KeepAlive(receive);
        }
        Check(readStatus);
        if(props.eventsLost!=0 || props.buffersLost!=0)window.status="采样期间丢失部分事件，结果可能不完整。";
        return Math.Max(0.1,watch.Elapsed.TotalSeconds);
    }
}
