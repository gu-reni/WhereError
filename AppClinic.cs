using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Diagnostics;

internal sealed class AppClinic {
    internal readonly HistoryInsights history=new HistoryInsights();
    internal sealed class Profile {
        internal string id,name;
        internal AppUsage.Entry[] use;
        internal ProblemFact[] faults;
        internal long last;
        public override string ToString(){return name.StartsWith("应用 ")?name:name+"   ·   "+id.Substring(0,6);}
        static string Duration(IEnumerable<AppUsage.Entry> input,long start){
            var rows=input.ToArray();
            if(rows.Length==0)return "无有效样本";
            var time=TimeSpan.FromTicks(rows.Sum(x=>x.to-x.from));
            return (time.TotalHours>=1?(int)time.TotalHours+" 小时 ":"")+time.Minutes+" 分 "+time.Seconds+" 秒    ·    "+
                rows.Where(x=>x.born>=start).Select(x=>x.born).Distinct().Count()+" 次启动";
        }
        internal string Report(DateTime now){
            var b=new StringBuilder("最近 30 天　"+name).AppendLine();
            var start=now.AddDays(-30).Ticks;
            b.AppendLine("前台活动　"+Duration(use,start));
            b.AppendLine("已记录问题　"+faults.Length+" 条 · "+faults.Count(x=>x.kind=="软件闪退")+" 次闪退 · "+
                faults.Count(x=>x.kind=="软件无响应")+" 次无响应 · "+faults.Count(x=>x.kind==ResourceGrowth.Kind)+" 次资源增长");
            if(use.Length>0)b.AppendLine("最后观测　"+Local(use.Max(x=>x.to))+"，仅表示已确认的前台活动。");
            foreach(var v in use.OrderByDescending(x=>x.to).Select(x=>x.version).Concat(faults.Select(x=>x.version)).Where(x=>!string.IsNullOrEmpty(x)).Distinct().Take(12)){
                b.AppendLine().AppendLine("版本 "+v+"　"+Duration(use.Where(x=>x.version==v),start))
                    .AppendLine("同版本问题　"+faults.Count(x=>x.version==v)+" 条");
            }
            if(faults.Length>0)b.AppendLine().AppendLine("最近一次　"+faults[0].Next);
            foreach(var f in faults.Take(16))b.AppendLine(Local(f.occurred)+"　"+f.kind+"  "+f.errorCode);
            return b.AppendLine().Append("仅统计已载入、可匹配的本机记录。启动按进程出生时间去重。未观测不代表正常，匿名编号无法推断程序名称。").ToString();
        }
    }
    internal Profile[] apps=new Profile[0];
    internal AppUsage.Entry[] usage=new AppUsage.Entry[0];
    internal DeviceTrend.Reading[] sensors=new DeviceTrend.Reading[0];
    internal DateTime[] runs=new DateTime[0];
    internal static string Local(long ticks){return new DateTime(ticks,DateTimeKind.Utc).ToLocalTime().ToString("MM-dd HH:mm:ss");}
    static bool Valid(string id){return id!=null && id.Length==64 && id.All(Uri.IsHexDigit);}
    internal void Build(DateTime now,Dictionary<string,string> names){
        long start=now.AddDays(-30).Ticks;
        var u=usage.Where(x=>Valid(x.identity) && x.from>=start && x.to<=now.Ticks).ToLookup(x=>x.identity);
        var f=history.facts.Where(x=>Valid(x.identity) && x.occurred>=start && x.occurred<=now.Ticks &&
            x.timeBasis!="仅发现时间" && (ProblemCard.Category(x)==1 || x.kind==ResourceGrowth.Kind)).ToLookup(x=>x.identity);
        apps=u.Select(x=>x.Key).Union(f.Select(x=>x.Key)).Select(id=>{
            var rows=u[id].ToArray();var problems=f[id].OrderByDescending(x=>x.occurred).ToArray();
            string name;
            if(!names.TryGetValue(id,out name))name=problems.Length>0?problems[0].app:"应用 "+id.Substring(0,8);
            return new Profile{id=id,name=name,use=rows,faults=problems,last=Math.Max(rows.Select(x=>x.to).DefaultIfEmpty().Max(),problems.Select(x=>x.occurred).DefaultIfEmpty().Max())};
        }).OrderByDescending(x=>x.last).ToArray();
    }
    internal void Load(){
        var folder=Tracking.Folder;
        history.Load(Recorder.DefaultRoot,folder,true);
        usage=AppUsage.Read(folder,null).ToArray();
        sensors=DeviceTrend.Read(Recorder.DefaultRoot).Where(x=>x.at>=DateTime.UtcNow.AddDays(-14).Ticks && x.at<=DateTime.UtcNow.Ticks).ToArray();
        runs=ReadRuns(folder,DateTime.UtcNow);
        var names=new Dictionary<string,string>();
        // Resolve running names in memory. No path or title is written to the usage log.
        foreach(var p in Process.GetProcesses())using(p)try{
            if(p.MainWindowHandle==IntPtr.Zero)continue;
            string path=p.MainModule.FileName,name=Path.GetFileName(path);
            string id=ProblemFact.Identity(path,name);
            if(Valid(id))names[id]=name;
        }catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}catch(NotSupportedException){}
        Build(DateTime.UtcNow,names);
    }
    const string Log="retest37.tsv";
    internal static DateTime[] ReadRuns(string folder,DateTime now){
        return Health.Load(folder,Log).Split('\n').Select(x=>{long t;return long.TryParse(x,out t)?t:0;})
            .Where(t=>t>now.AddDays(-30).Ticks && t<=now.Ticks).Distinct().OrderByDescending(t=>t).Take(12)
            .Select(t=>new DateTime(t,DateTimeKind.Utc)).ToArray();
    }
    internal static void Mark(string folder,DateTime start){
        Directory.CreateDirectory(folder);
        RunReports.Write(Path.Combine(folder,Log),string.Join("\n",new[]{start}.Concat(ReadRuns(folder,start)).Distinct().Take(12).Select(x=>x.Ticks)));
    }
    internal string Trial(DateTime start,DateTime now){
        DateTime stop=start.AddMinutes(5);
        if(now<stop)stop=now;
        var b=new StringBuilder("复现时间　"+Local(start.Ticks)+" 至 "+Local(stop.Ticks)).AppendLine();
        var candidates=apps.Select(a=>new{app=a,seconds=a.use.Where(x=>x.from>=start.Ticks && x.to<=stop.Ticks).Sum(x=>x.to-x.from)/1e7})
            .Where(x=>x.seconds>0).OrderByDescending(x=>x.seconds).ToArray();
        var target=candidates.FirstOrDefault();
        if(target!=null)b.AppendLine("主要前台　"+target.app.name+" · "+target.seconds.ToString("0")+" 秒，按确认时长推测。");
        else b.AppendLine("未取得可识别的前台片段。");
        var rows=history.facts.Where(x=>x.timeBasis!="仅发现时间" && x.occurred>=start.Ticks && x.occurred<=stop.Ticks).ToArray();
        foreach(var f in rows.Take(12))b.AppendLine(Local(f.occurred)+"　"+f.app+" · "+f.kind);
        var previous=runs.Where(t=>t.AddMinutes(5)<=start).OrderByDescending(t=>t).FirstOrDefault();
        var before=previous==default(DateTime)?start.AddMinutes(-5):previous;
        b.AppendLine("对照时段　"+(previous==default(DateTime)?"开始前五分钟":"上一次复现")+" · "+Local(before.Ticks));
        var prior=history.facts.Where(x=>x.timeBasis!="仅发现时间" && x.occurred>=before.Ticks && x.occurred<before.AddMinutes(5).Ticks).ToArray();
        b.AppendLine("同期问题　"+prior.Length+" → "+rows.Length+" 条，可能包含其他进程。");
        if(target!=null){
            var a=target.app;
            var versions=a.use.Where(x=>x.from>=start.Ticks && x.to<=stop.Ticks).Select(x=>x.version).Distinct().ToArray();
            var old=a.use.Where(x=>x.from>=before.Ticks && x.to<=before.AddMinutes(5).Ticks && versions.Contains(x.version)).ToArray();
            double oldSeconds=old.Sum(x=>x.to-x.from)/1e7;
            bool repeat=rows.Any(f=>f.identity==a.id && !string.IsNullOrEmpty(f.signature) && prior.Any(p=>p.identity==a.id && p.kind==f.kind && p.signature==f.signature));
            bool comparable=versions.Length==1 && oldSeconds>=60 && target.seconds>=60 && Math.Min(oldSeconds,target.seconds)>=.75*Math.Max(oldSeconds,target.seconds);
            b.AppendLine("同版本前台时间　"+oldSeconds.ToString("0")+" → "+target.seconds.ToString("0")+" 秒");
            b.AppendLine("验收状态　"+(repeat?"同一应用、同签名问题再次出现。":stop<start.AddMinutes(5)?"复现进行中，尚未结束。":
                !comparable?"覆盖不足，需保持相同版本和操作。":rows.Any(x=>x.identity==a.id)?"仍有该应用的问题，核对故障类型。":
                prior.Any(x=>x.identity==a.id)?"本次可比片段未见复发，仍需观察。":"缺少该应用的原始故障，暂不判定修复。"));
        }
        foreach(var g in history.rounds.Where(x=>x.at>=start && x.at<=stop).GroupBy(x=>new{x.name,x.mode}).Take(6)){
            b.AppendLine(g.Key.name+"　"+g.Key.mode+" · "+g.Count()+" 个窗口");
            b.AppendLine(GamePulse.Impact(history.rounds.Where(x=>x.name==g.Key.name && x.mode==g.Key.mode && x.at>=before && x.at<before.AddMinutes(5)).ToArray(),g.ToArray()));
        }
        return b.Append("依据现有日志回放五分钟，提前结束增强采集或日志延迟会影响结果。未见复发不保证已修复。").ToString();
    }
}
