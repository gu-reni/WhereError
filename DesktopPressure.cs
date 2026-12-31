using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

public sealed class PressureWindow {
    public long at {get;set;}
    public long since {get;set;}
    public string kind {get;set;}
    public string readings {get;set;}
    public string context {get;set;}
}

internal sealed class DesktopPressure {
    const long Second=TimeSpan.TicksPerSecond;
    internal const string Loaded="持续 CPU 高负载",Tight="持续低可用内存",Paging="低内存伴频繁读页",Disk="持续磁盘读取等待";
    internal readonly PerformanceBaseline baseline=new PerformanceBaseline();
    sealed class Hit {
        internal int count;
        internal string name,role;
        internal double peak,coverage;
    }
    readonly Dictionary<Tuple<int,long,string>,Hit> hits=new Dictionary<Tuple<int,long,string>,Hit>();
    long last,since;
    int streak,compared;
    string cause,scope;
    static string Number(double n,string unit){return n<0?"未知":n.ToString("0.#")+unit;}
    internal static string Supply(){
        switch(SystemInformation.PowerStatus.PowerLineStatus){
            case PowerLineStatus.Online:return "外接电源";
            case PowerLineStatus.Offline:return "电池";
            default:return "供电未知";
        }
    }
    internal PressureWindow Observe(long at,double cpu,PagingEvidence p,string power,string mode,
        int foreground,long born,Dictionary<int,ProcessComparison.Counter> before,
        Dictionary<int,ProcessComparison.Counter> after,double seconds){
        if(p==null)p=new PagingEvidence();
        if(!(cpu>=0 && cpu<=100))cpu=-1;
        string bucket=power+" · "+mode;
        int id=PerformanceBaseline.Group(power,mode);
        var reference=baseline.Read(id,at);
        // An adaptive threshold requires both an absolute floor and deviation from comparable non-pressure windows.
        bool waiting=p.queue>=1 && (p.latency>=30 || (reference.latency.p90>=0 && p.latency>=Math.Max(15,reference.latency.p90*3)));
        bool low=p.Tight || (p.available>=0 && p.total>0 && p.available<Math.Min(2048,p.total*.1) && reference.free.median>3*p.available);
        bool busy=cpu>=90 || (reference.cpu.p90>=0 && cpu>=Math.Max(70,reference.cpu.p90+25) && cpu>=reference.cpu.median+40);
        string signal=low && p.input>=256 && p.reads>=30?Paging:waiting?Disk:low?Tight:busy?Loaded:"";
        if(last>=at || at-last>45*Second || cause!=signal || scope!=bucket || signal==""){
            since=at;streak=compared=0;hits.Clear();
        }
        last=at;cause=signal;scope=bucket;streak++;
        var result=new PressureWindow{at=at,since=since,kind="",context=""};
        result.readings=bucket+"　CPU "+Number(cpu,"%")+"　可用 "+Number(p.available," MiB")+
            "　读入 "+Number(p.input," 页/秒")+"　读页操作 "+Number(p.reads," 次/秒")+
            "　读延迟 "+Number(p.latency," ms")+"　队列 "+Number(p.queue,"")+
            "\r\n"+reference.range+"，同条件中位数　CPU "+reference.cpu.Display("%",cpu)+
            "　可用 "+reference.free.Display(" MiB",p.available)+"　读延迟 "+reference.latency.Display(" ms",p.latency);
        if(signal=="" && seconds>=1 && seconds<=12)baseline.Learn(id,at,cpu,p.available,p.latency);
        if(signal=="" || streak<3 || at-since<40*Second){
            result.context=signal==""?"本窗口没有达到持续压力判据。缺失读数不参与判断。":"已有高读数，仍需更多窗口确认。";
            return result;
        }
        result.kind=signal;
        result.context=signal==Loaded?"可能是压缩、渲染或导出等主动任务。单凭 CPU 占用不能认定卡慢。":
            signal==Paging?"同时有低可用内存和密集读页。读页也可能来自映射文件。":
            signal==Disk?"读延迟与队列同时升高，不能据此判定硬盘损坏。":"仅确认可用内存较低，不能据此判定泄漏。";
        result.context+="\r\n"+Compare(before,after,seconds,foreground,born,signal);
        return result;
    }
    static string Format(Hit h,string signal,int count){
        return h.role+" "+h.name+"　"+(signal==Loaded?"CPU 峰值 "+Number(h.peak,"%"):signal==Disk?"读取峰值 "+Number(h.peak," MiB/s"):
            "单窗私有内存最大增加 "+Number(h.peak," MiB"))+"　"+h.count+" 个压力窗口达到阈值（共对照 "+count+" 窗），采样覆盖 "+Number(h.coverage," 秒");
    }
    string Compare(Dictionary<int,ProcessComparison.Counter> before,Dictionary<int,ProcessComparison.Counter> after,
        double seconds,int foreground,long born,string signal){
        if(before==null || after==null || seconds<1 || seconds>12)return "缺少可比的进程快照。";
        ProcessComparison.Counter focus,initial;
        bool confirmed=foreground>0 && born>0 && after.TryGetValue(foreground,out focus) &&
            before.TryGetValue(foreground,out initial) && initial.born==focus.born &&
            focus.born>0 && DateTime.FromFileTimeUtc(focus.born).Ticks==born;
        compared++;
        var current=new List<Hit>();
        foreach(var pair in after){
            ProcessComparison.Counter a;var b=pair.Value;
            if(!before.TryGetValue(pair.Key,out a) || b.born<=0 || a.born!=b.born)continue;
            double rate;
            if(signal==Loaded)rate=(b.cpu-a.cpu)*100.0/Second/seconds/Environment.ProcessorCount;
            else if(signal==Disk){
                if(a.read<0 || b.read<a.read)continue;
                rate=(b.read-a.read)/1048576.0/seconds;
            }else rate=(b.privateBytes-a.privateBytes)/1048576.0;
            if(rate<(signal==Loaded?3:signal==Disk?2:8))continue;
            string role=!confirmed?"前后台未确认":pair.Key==foreground?"前台":"后台";
            var key=Tuple.Create(pair.Key,b.born,role);
            Hit h;
            if(!hits.TryGetValue(key,out h)){
                if(hits.Count>=64){
                    var weakest=hits.OrderBy(entry=>entry.Value.count).ThenBy(entry=>entry.Value.peak).First();
                    if(weakest.Value.peak>=rate && role!="前台")continue;
                    hits.Remove(weakest.Key);
                }
                hits[key]=h=new Hit{role=role,name=(b.name??"未知程序").Replace('\r',' ').Replace('\n',' ').Replace('\t',' ')};
            }
            h.count++;h.coverage+=seconds;h.peak=Math.Max(h.peak,rate);current.Add(h);
        }
        if(current.Count==0)return "本窗口没有明显增长或占用突出的单个进程。";
        var ranked=current.OrderByDescending(h=>h.count).ThenByDescending(h=>h.peak).ToList();
        var chosen=ranked.GroupBy(h=>h.role).Select(g=>g.First()).Concat(ranked).Distinct().Take(3);
        return string.Join("\r\n",chosen.Select(h=>Format(h,signal,compared)))+"\r\n仅表示同期活动，覆盖时长只合计命中的采样窗口。";
    }
}
