using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;

// One query owned by the existing frame probe thread. No timer or continuous ETW stream.
internal sealed class PagingProbe : IDisposable {
    [StructLayout(LayoutKind.Explicit,Size=16)]
    struct Value {
        [FieldOffset(0)] internal uint status;
        [FieldOffset(8)] internal double number;
    }
    [DllImport("pdh.dll")] static extern uint PdhOpenQueryW(IntPtr source,IntPtr user,out IntPtr query);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint PdhAddEnglishCounterW(IntPtr query,string path,IntPtr user,out IntPtr counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterValue(IntPtr handle,uint format,IntPtr type,out Value value);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);
    static readonly string[] paths={@"\Memory\Pages Input/sec",@"\Memory\Pages Output/sec",@"\Memory\Page Reads/sec",
        @"\PhysicalDisk(_Total)\Avg. Disk sec/Read",@"\PhysicalDisk(_Total)\Avg. Disk Queue Length"};
    readonly IntPtr[] handles=new IntPtr[paths.Length];
    IntPtr query;
    bool ready;
    DateTime retry;
    PagingEvidence current;
    public void Dispose(){
        if(query!=IntPtr.Zero)PdhCloseQuery(query);
        query=IntPtr.Zero;Array.Clear(handles,0,handles.Length);ready=false;
    }
    bool Collect(){
        if(DateTime.UtcNow<retry)return false;
        try{
            if(query==IntPtr.Zero && PdhOpenQueryW(IntPtr.Zero,IntPtr.Zero,out query)==0){
                for(int i=0;i<paths.Length;i++){
                    IntPtr h;
                    if(PdhAddEnglishCounterW(query,paths[i],IntPtr.Zero,out h)==0)handles[i]=h;
                }
            }
            if(query!=IntPtr.Zero && PdhCollectQueryData(query)==0)return true;
        }catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
        Dispose();retry=DateTime.UtcNow.AddMinutes(5);return false;
    }
    double Read(int i){
        Value v;
        if(handles[i]==IntPtr.Zero || PdhGetFormattedCounterValue(handles[i],0x200,IntPtr.Zero,out v)!=0 ||
            v.status>1 || v.number<0 || double.IsNaN(v.number) || double.IsInfinity(v.number))return -1;
        return v.number;
    }
    internal void Begin(){
        ready=Collect();
        current=new PagingEvidence();
        Hardware.MemoryPoint(current);
    }
    internal PagingEvidence End(){
        var p=current;current=null;
        if(p==null)return null;
        Hardware.MemoryPoint(p);
        if(ready && Collect()){
            p.input=Read(0);p.output=Read(1);p.reads=Read(2);
            double seconds=Read(3);p.latency=seconds<0?-1:seconds*1000;p.queue=Read(4);
        }
        ready=false;
        return p;
    }
}

internal sealed class PagingEvidence {
    internal double background=-1;
    internal double available=-1,total=-1,commit=-1,input=-1,output=-1,reads=-1,latency=-1,queue=-1;
    internal double faults=-1,seconds,gameRead=-1,growth,gameGrowth,backgroundMiB;
    internal string growing;
    internal const string Pressure="疑似内存压力与分页";
    internal const string Storage="疑似存储读取等待";
    internal const string Low="可用内存偏低";
    internal const string Missing="内存证据不足";
    internal const string Quiet="未见明显分页压力";
    internal const string Loading="游戏读取活动较多";
    internal static readonly string[] Labels={Pressure,Storage,Low,Missing,Quiet,Loading};
    internal const string Prefix="内存诊断　";
    internal const string Absent=Prefix+Missing+"｜未取得同一前台进程的完整采样，无法判断分页是否参与卡顿。";
    internal bool Tight {get{return available>=0 && total>0 && available<=Math.Min(1024,total*0.06);}}
    internal bool Paging {get{return input>=256 && reads>=30 && seconds>0 && faults>=10*seconds;}}
    internal bool Delayed {get{return latency>=20 || (latency>=10 && queue>=2);}}
    internal bool Complete {get{return available>=0 && total>0 && input>=0 && reads>=0 && faults>=0 && seconds>0;}}
    static string N(double n){return n<0?"未知":n.ToString("0.##",CultureInfo.InvariantCulture);}
    static double Median(IEnumerable<double> values){
        var data=values.Where(x=>x>=0).OrderBy(x=>x).ToArray();
        return data.Length<3?-1:data[data.Length/2];
    }
    internal string Explain(IEnumerable<ProcessComparison.Window> windows){
        var usable=windows.Where(w=>w.paging!=null && w.paging.Complete).ToArray();
        var good=usable.Where(w=>!w.slow).Select(w=>w.paging).ToArray();
        var bad=usable.Where(w=>w.slow).Select(w=>w.paging).ToArray();
        double baseFault=Median(good.Select(p=>p.faults/p.seconds)),baseReads=Median(good.Select(p=>p.reads));
        int slowHits=bad.Count(p=>p.Tight && p.Paging),smoothHits=good.Count(p=>p.Tight && p.Paging);
        bool ordinary=baseFault>=0 && baseReads>=0 && faults<=baseFault*seconds*1.5 && reads<=baseReads*1.5;
        bool repeated=slowHits>=2 && good.Length>=3 && (double)slowHits/bad.Length-(double)smoothHits/good.Length>=0.4;
        string kind,why;
        if(!Complete){kind=Missing;why="部分计数器缺失，无法确认分页与卡顿的关系。";}
        else if(Tight && Paging && !ordinary && (Delayed || output>=128 || repeated)){
            kind=Pressure;
            why="可用内存很少，同一窗口内游戏硬缺页和系统读页都较多。"+(Delayed?"同期磁盘读取较慢。":output>=128?"同期有较多页面写出。":"多次卡顿都出现类似情况。")+
                "建议关闭高内存后台应用后复测，比较缺页次数和长帧是否一起减少。";
        }else if(Tight){
            kind=Low;why=ordinary?"流畅时也有相近的读页活动，无法归因于分页。":"缺少足够的同期分页等待证据，不能只凭内存占用判断。";
        }else if(Delayed && (gameRead>=2 || Paging)){
            kind=Storage;why="游戏出现读取活动，系统磁盘响应较慢。可能涉及资源加载或其他进程争用，暂不支持内存不足的判断。";
        }else if(Paging || gameRead>=8){
            kind=Loading;why="游戏有较多读取或硬缺页，未看到明显内存紧张。可能是加载资源，无法确认读取导致了长帧。";
        }else{
            kind=Quiet;why="本窗口未见低可用内存和游戏集中硬缺页同时出现，无法排除更短的瞬时波动。";
        }
        bool busy=background>=8;
        string grade=ordinary || busy || !repeated || kind!=Pressure?"线索":"较强关联";
        string hint=kind==Pressure?"关闭高内存后台应用":busy?"暂停后台下载": "重复进入同一地图";
        string candidate=kind==Pressure || kind==Storage || kind==Loading?
            "\r\n初判　"+grade+"｜"+kind+"｜可用 "+N(available)+" MiB，硬缺页 "+N(faults)+" 次，读取延迟 "+N(latency)+" ms｜"+
            (busy?"后台读写较多":ordinary?"流畅时也有相近读页":bad.Length<2 || good.Length<3?"可比窗口不足":"全机读写不能确认阻塞游戏")+"｜"+hint:"";
        string text=Prefix+kind+"｜"+why+"硬缺页也可能读取映射文件，无法确认来自分页文件。"+
            "\r\n内存现场　窗口 "+N(seconds)+" 秒，两端最低可用 "+N(available)+" / "+N(total)+" MiB，最高提交率 "+N(commit)+"%，游戏硬缺页 "+N(faults)+" 次，游戏读取 "+N(gameRead)+" MiB/s。"+
            "\r\n分页现场　读入 "+N(input)+" 页/s，写出 "+N(output)+" 页/s，硬缺页读取 "+N(reads)+" 次/s，全机平均读取延迟 "+N(latency)+" ms，平均磁盘队列 "+N(queue)+"。"+
            "\r\n内存对照　低内存伴集中读页，卡顿 "+slowHits+"/"+bad.Length+"，流畅 "+smoothHits+"/"+good.Length+"。"+
            (good.Length<3?"流畅窗口不足 3 个，暂无基线。":"流畅中位数，游戏硬缺页 "+N(baseFault)+" 次/s，系统硬缺页读取 "+N(baseReads)+" 次/s。");
        text+="\r\n后台单进程最高读写　"+N(background)+" MiB/s。"+candidate;
        if(growing!=null && growth>=32)text+="\r\n后台内存　"+growing+" 私有提交量增加 "+N(growth)+" MiB，达到 "+N(backgroundMiB)+" MiB，不能据此认定内存泄漏。";
        if(gameGrowth>=32)text+="\r\n游戏内存　私有提交量增加 "+N(gameGrowth)+" MiB。";
        return text;
    }
}
