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
public sealed class FrameScene {
    internal int candidatePid;
    internal long focusEpoch,candidateStart;
    internal bool rendering;
    public string mode {get;set;} public string nextMode {get;set;}
    public long focusSince {get;set;}
    public long baselineFrom {get;set;}
    public double peakMs {get;set;}
    public int[] intervalsUs {get;set;}
    public int[] spikes {get;set;}
    public int[] slowUs {get;set;}
    public long durationUs {get;set;}
    public bool concentrated {get;set;}
    public string automatic {get;set;}
    public int trafficState {get;set;}
    public int processState {get;set;}
    public int pagingState {get;set;}
    public long gameStart {get;set;}
    public bool deep {get;set;}
    public long from {get;set;} public long to {get;set;} public long pauseFrom {get;set;} public long networkFrom {get;set;} public long networkTo {get;set;}
    public long pauseUntil {get;set;}
    public long foregroundAt {get;set;} public string app {get;set;} public string state {get;set;}
}
public sealed class TrafficWindow {
    public string referenceData {get;set;}
    public PressureWindow pressure {get;set;}
    public string bootSummary {get;set;}
    public FrameScene scene {get;set;}
    public string comparison {get;set;}
    public string paging {get;set;}
    public Dictionary<string,string> updates {get;set;}
    public long controlFor {get;set;}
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
    // One lookup per Present. Keep both fields without allocating a Tuple or boxing its values.
    internal struct ChainKey : IEquatable<ChainKey> {
        internal readonly int pid;
        readonly long address;
        internal ChainKey(int pid,long address){this.pid=pid;this.address=address;}
        public bool Equals(ChainKey other){return pid==other.pid && address==other.address;}
        public override bool Equals(object obj){return obj is ChainKey && Equals((ChainKey)obj);}
        public override int GetHashCode(){return unchecked(pid*397)^address.GetHashCode();}
    }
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
    // Preserve the upper tail of a confirmed chain only. Never mix different swap chains.
    internal static void Tail(FrameScene scene,List<long> stamps,IntervalStats stats){
        int n=stamps.Count-1;
        if(n<44 || n>8191)return;
        scene.durationUs=(stamps[n]-stamps[0]+5)/10;
        double[] sorted=stats.sorted;
        if(sorted==null || stats.count!=n)return;
        var tail=new int[Math.Min(n,96)];
        for(int i=0;i<tail.Length;i++)tail[i]=(int)Math.Round(sorted[n-1-i]*1000);
        scene.slowUs=tail;
        scene.spikes=FrameBreakdown.Measure(stamps);
    }
    internal static string FrameEvidence(List<long> stamps){
        long start,end;return FrameEvidence(stamps,false,out start,out end);
    }
    internal static string FrameEvidence(List<long> stamps,bool focused,out long start,out long end){
        string reason;return FrameEvidence(stamps,focused,out start,out end,out reason);
    }
    internal const string Short="单次明显停顿";
    internal const string Edge="已见长间隔，恢复证据不足";
    internal static string FrameEvidence(List<long> stamps,bool focused,out long start,out long end,out string reason){
        IntervalStats stats;
        return FrameEvidence(stamps,focused,out start,out end,out reason,out stats);
    }
    internal struct IntervalStats {
        internal int count;
        internal double median,p50,p99,peak;
        internal double[] sorted;
    }
    static double Gap(List<long> stamps,int i){return (stamps[i+1]-stamps[i])/10000.0;}
    // Each frame worker reuses at most 16 KiB. Never sort stale entries from larger windows.
    [ThreadStatic] static double[] intervals;
    [ThreadStatic] static List<long> foregroundBuffer;
    internal static string FrameEvidence(List<long> stamps,bool focused,out long start,out long end,out string reason,out IntervalStats stats){
        stats=new IntervalStats();
        reason=null;start=end=0;
        if(stamps.Count<45)return null;
        for(int i=1;i<stamps.Count;i++)if(stamps[i]<stamps[i-1]){stamps.Sort();break;}
        int count=stamps.Count-1;
        if(count<=2048 && (intervals==null || intervals.Length<count))
            intervals=new double[count<=512?512:count<=1024?1024:2048];
        var gaps=count<=2048?intervals:new double[count];
        for(int i=0;i<count;i++)gaps[i]=Gap(stamps,i);
        Array.Sort(gaps,0,count);
        double median=gaps[count/2];
        stats.sorted=gaps;stats.count=count;stats.median=median;stats.peak=gaps[count-1];
        stats.p50=(gaps[(count-1)/2]+median)/2;
        stats.p99=gaps[(99*count-1)/100];
        if(median<1 || median>40)return null;
        if(stats.peak<Math.Max(65,median*3))return null;
        int slow=0;bool freeze=false,single=false;
        for(int i=0;i<count;i++){
            double ms=Gap(stamps,i);
            if(ms<Math.Max(65,median*3))continue;
            if(ms>=500 || (ms>=150 && ms>=median*5)){
                bool stable=focused && i>=3 && i+3<count;
                for(int n=1;stable && n<=3;n++){
                    double left=Gap(stamps,i-n),right=Gap(stamps,i+n);
                    if(left<=0 || right<=0 || left>median*2 || right>median*2)stable=false;
                }
                if(!stable && focused)reason=Edge;
                if(ms>=500){
                    if(!stable)continue;
                    freeze=true;
                }else if(stable)single=true;
            }
            slow++;
            if(stamps[i+1]-stamps[i]>end-start){start=stamps[i];end=stamps[i+1];}
        }
        if(!freeze && slow<2 && !single)return null;
        return (freeze?"前台画面冻结线索。":slow==1?Short+"。":"")+"帧提交间隔中位数 "+median.ToString("0.#")+" ms，出现 "+slow+" 次长帧，最长 "+((end-start)/10000.0).ToString("0.#")+" ms。";
    }
    static readonly ProcessComparison comparison=new ProcessComparison();
    [DllImport("kernel32")] static extern uint WTSGetActiveConsoleSessionId();
    static void ConfirmApp(FrameScene scene,int session,Tuple<int,long> focus){
        if(focus==null || focus.Item1<=0)return;
        long checkedAt=DateTime.UtcNow.Ticks;
        try{using(var app=Process.GetProcessById(focus.Item1)){
            long born=app.StartTime.ToUniversalTime().Ticks;
            if(app.SessionId==session && born<=focus.Item2){
                scene.candidateStart=born;
                scene.app=app.ProcessName;scene.foregroundAt=checkedAt;
            }
        }}catch(InvalidOperationException){}catch(ArgumentException){}catch(Win32Exception){}
    }
    internal static void MeasureFrames(WaitHandle stop,TrafficWindow result,PagingProbe probe,bool deep=false,long since=0,string mode=null,DesktopPressure desktop=null){
        var scene=result.scene=new FrameScene{from=DateTime.UtcNow.Ticks,state="采集失败"};
        int console=unchecked((int)WTSGetActiveConsoleSessionId());
        var initial=console>=0?ForegroundTracker.Read(console):null;
        scene.trafficState=result.status==null && result.top!=null?1:2;
        scene.networkFrom=result.start;scene.networkTo=result.end;
        ConfirmApp(scene,console,initial);
        bool haveFocus=initial!=null && initial.Item1>0;
        int idleDesktop=!deep && haveFocus && scene.candidateStart>0 && AutoMonitor.Desktop(scene.app)?initial.Item1:0;
        if(haveFocus || desktop!=null)probe.Begin();
        var initialCounts=haveFocus?ProcessComparison.Snapshot():null;
        var counterClock=Stopwatch.StartNew();
        bool capped=false;
        var dxgi=new Guid("ca11c036-0102-4a2d-a6ad-f03cfed5d3c9");
        var chains=new Dictionary<ChainKey,List<long>>();
        // The worker lends exactly one list to the ETW reader. Trace joins it before reuse.
        var spare=foregroundBuffer;foregroundBuffer=null;
        if(spare!=null)spare.Clear();
        List<long> primary=null;
        // Ignore compositor presents which cannot belong to a tracked application.
        var compositors=new HashSet<int>();
        if(initialCounts!=null)foreach(var row in initialCounts)
            if(string.Equals(row.Value.name,"dwm.exe",StringComparison.OrdinalIgnoreCase) ||
               string.Equals(row.Value.name,"explorer.exe",StringComparison.OrdinalIgnoreCase))
                compositors.Add(row.Key);
        Receive receive=delegate(ref Record r){
            if(r.pid==idleDesktop || r.provider!=dxgi || r.id!=42 || r.version!=0 || compositors.Contains(r.pid))return;
            int size=(r.flags&0x20)!=0?4:8;
            if(r.length<size+4 || (Marshal.ReadInt32(r.data,size)&1)!=0)return;
            var key=new ChainKey(r.pid,size==4?(long)Marshal.ReadInt32(r.data):Marshal.ReadInt64(r.data));
            List<long> times;
            if(!chains.TryGetValue(key,out times)){
                if(chains.Count>=128){capped=true;return;}
                if(primary==null && haveFocus && r.pid==initial.Item1)
                    primary=times=spare??new List<long>(512);
                else times=new List<long>(32);
                chains[key]=times;
            }
            if(times.Count<8192)times.Add(r.timestamp);else capped=true;
        };
        var window=new TrafficWindow();
        Trace(stop,"WhereError.FrameRates",dxgi,2,4000,receive,window);
        if(primary!=null && primary.Capacity<=2048)foregroundBuffer=primary;
        scene.from=window.start;scene.to=window.end;
        var finalCounts=initialCounts!=null?ProcessComparison.Snapshot(initialCounts):null;counterClock.Stop();
        var paging=haveFocus || desktop!=null?probe.End():null;
        var finalFocus=console>=0?ForegroundTracker.Read(console):null;
        long initialStart=scene.candidateStart;
        scene.candidateStart=0;
        ConfirmApp(scene,console,finalFocus);
        bool sameFocus=haveFocus && finalFocus!=null && finalFocus.Item1==initial.Item1 && finalFocus.Item2==initial.Item2 && initial.Item2<=window.start;
        if(sameFocus && initialStart>0 && initialStart==scene.candidateStart && scene.app!=null){
            scene.candidatePid=initial.Item1;
            scene.focusSince=scene.focusEpoch=initial.Item2;
            scene.baselineFrom=Math.Max(since,initial.Item2);
        }
        // Existing snapshots only, independent of DXGI coverage. Losing a frame probe must not hide pressure.
        if(desktop!=null && counterClock.Elapsed.TotalSeconds>=2 && counterClock.Elapsed.TotalSeconds<=10){
            try{
                result.pressure=desktop.Observe(DateTime.UtcNow.Ticks,SensorService.TotalLoad(),paging,
                    DesktopPressure.Supply(),mode,scene.candidatePid,scene.candidateStart,initialCounts,finalCounts,counterClock.Elapsed.TotalSeconds);
            }catch(Exception e){System.Diagnostics.Trace.WriteLine("性能窗口不可用。"+e.Message);}
        }
        if(window.status!=null || capped){scene.state="采集丢失";return;}
        // Pressure and foreground identity are already captured. Idle desktop redraws
        // have no continuous frame target and must not become automatic game reports.
        if(!deep && scene.candidatePid>0 && AutoMonitor.Desktop(scene.app)){
            scene.state="桌面程序，未判定游戏帧间隔";return;
        }
        scene.state=!haveFocus || finalFocus==null || finalFocus.Item1<=0?"前台未确认":
            initial.Item1!=finalFocus.Item1 || initial.Item2!=finalFocus.Item2?"前台已切换":"有效帧不足";
        var sessions=new Dictionary<int,Tuple<int,long>>();
        if(console>=0)sessions[console]=finalFocus;
        ProcessComparison.Window control=null;bool uncertain=false;
        foreach(var chain in chains.OrderByDescending(c=>c.Value.Count)){
            long begin,end;
            bool foregroundCandidate=finalFocus!=null && chain.Key.pid==finalFocus.Item1;
            if(foregroundCandidate && scene.candidatePid==chain.Key.pid && chain.Value.Count>=24 &&
                chain.Value.Max()-chain.Value.Min()>=(window.end-window.start)*0.75)scene.rendering=true;
            if(chain.Value.Count<45)continue;
            // Avoid sorting a background chain that the session focus check below will reject.
            ProcessComparison.Counter owner;
            if(!foregroundCandidate && finalFocus!=null && finalCounts!=null &&
                finalCounts.TryGetValue(chain.Key.pid,out owner) && owner.session==console)continue;
            if(!foregroundCandidate && FrameEvidence(chain.Value,true,out begin,out end)==null)continue;
            try{using(var proc=Process.GetProcessById(chain.Key.pid)){
                string name=proc.ProcessName;
                if(proc.SessionId==0 || (!deep && AutoMonitor.Desktop(name)) || name.Equals("dwm",StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("explorer",StringComparison.OrdinalIgnoreCase) || proc.StartTime.ToUniversalTime().Ticks>window.start)continue;
                // ProcessTrace delivers UTC FILETIME when raw timestamps are disabled.
                Tuple<int,long> focus;
                if(!sessions.TryGetValue(proc.SessionId,out focus))sessions[proc.SessionId]=focus=ForegroundTracker.Read(proc.SessionId);
                bool focused=focus!=null && focus.Item1==proc.Id && focus.Item2<=DateTime.FromFileTimeUtc(chain.Value.Min()).Ticks;
                if(focus!=null && !focused)continue;
                bool paired=Math.Abs(counterClock.Elapsed.TotalSeconds-(window.end-window.start)/(double)TimeSpan.TicksPerSecond)<=1 && focused && proc.SessionId==console && initial!=null && initial.Item1==proc.Id && initial.Item2==focus.Item2 && focus.Item2<=window.start;
                string reason;
                IntervalStats stats;
                string evidence=FrameEvidence(chain.Value,paired,out begin,out end,out reason,out stats);
                if(reason!=null && evidence==null)scene.state=reason;
                bool normal=false;
                if(evidence==null && paired){
                    double median=stats.median;
                    scene.peakMs=Math.Max(scene.peakMs,stats.peak);
                    normal=median>=1 && median<=40 && stats.peak<Math.Max(65,median*3) &&
                        (chain.Value.Last()-chain.Value.First())>=0.8*(window.end-window.start);
                    if(!normal)uncertain=true;
                }
                if(paired && (normal || evidence!=null)){
                    scene.gameStart=proc.StartTime.ToUniversalTime().Ticks;
                    // Chains are visited in descending sample count. Do not pool multiple swap chains.
                    if(scene.intervalsUs==null || evidence!=null){
                        scene.intervalsUs=new[]{stats.count,(int)Math.Round(stats.p50*1000),(int)Math.Round(stats.p99*1000)};
                        Tail(scene,chain.Value,stats);
                    }
                }
                if(normal || evidence!=null){
                    var w=paired?ProcessComparison.Delta(initialCounts,finalCounts,counterClock.Elapsed.TotalSeconds,proc.Id,paging):null;
                    if(evidence!=null)scene.peakMs=(end-begin)/10000.0;
                    scene.concentrated=w!=null && w.paging!=null && w.paging.Paging;
                    if(w!=null){w.mode=mode;w.focus=scene.focusSince;w.deep=deep;w.pid=proc.Id;w.game=proc.StartTime.ToUniversalTime().Ticks;w.at=window.end;w.slow=evidence!=null;if(w.slow)w.incident=DateTime.FromFileTimeUtc(begin).Ticks;}
                    scene.processState=w!=null?1:2;
                    scene.pagingState=w!=null && w.paging!=null && w.paging.Complete?1:2;
                    if(normal){control=w;if(!uncertain)scene.state="已采样，未发现帧异常";continue;}
                    scene.state=evidence.StartsWith(Short)?Short:"已采样，发现帧异常";
                    result.paging=PagingEvidence.Absent;
                    result.comparison=w==null?"本窗口缺少可比的前台进程计数。":comparison.Observe(w);
                    if(w!=null)result.paging=comparison.PagingReport(w);
                }
                if(evidence==null)continue;
                result.frameUtc=DateTime.FromFileTimeUtc(begin).Ticks;
                result.frameEndUtc=DateTime.FromFileTimeUtc(end).Ticks;
                result.framePid=proc.Id;
                result.frameProcessStart=proc.StartTime.ToUniversalTime().Ticks;
                result.frameEvidence=name+"（PID "+proc.Id+"） "+evidence;
                if(evidence.StartsWith(Short))break;
                // Preserve peak intervals per 100 ms only for a detected incident.
                var points=chain.Value.Zip(chain.Value.Skip(1),(a,b)=>new {time=b,ms=(b-a)/10000.0})
                    .GroupBy(v=>v.time/1000000).Select(g=>g.OrderByDescending(v=>v.ms).First());
                result.frameEvidence+="\r\n"+string.Join("\r\n",points.Select(point=>DateTime.FromFileTimeUtc(point.time).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff")+"  帧提交间隔峰值 "+point.ms.ToString("0.0",System.Globalization.CultureInfo.InvariantCulture)+" ms"));
                break;
            }}catch(ArgumentException){}catch(InvalidOperationException){}catch(Win32Exception){}
        }
        if(result.frameEvidence==null){
            if(uncertain){if(scene.state!=Edge)scene.state="有效帧不足";scene.gameStart=0;scene.intervalsUs=null;scene.slowUs=null;scene.spikes=null;scene.durationUs=0;scene.pagingState=scene.processState=0;}
            else if(control!=null){
                result.comparison=comparison.Observe(control);
                result.updates=comparison.LaterAll(control);result.controlFor=control.incident;
                if(result.comparison!=null || result.updates!=null){result.framePid=control.pid;result.frameProcessStart=control.game;}
            }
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
            consumer=new Thread(delegate(){readStatus=ProcessTrace(handles,1,IntPtr.Zero,IntPtr.Zero);}){IsBackground=true,Priority=ThreadPriority.BelowNormal};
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
