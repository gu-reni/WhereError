using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

internal sealed class HistoryInsights {
    internal sealed class Change {
        internal DateTime at;
        internal string title;
        internal string identity;
        public override string ToString(){return RunReports.Stamp(at)+"    "+title;}
    }
    internal readonly List<Change> changes=new List<Change>();
    internal readonly HashSet<DateTime> days=new HashSet<DateTime>();
    internal Tracking.Round[] rounds=new Tracking.Round[0];
    internal GamePerformance[] games=new GamePerformance[0];
    internal ProblemFact[] facts=new ProblemFact[0];
    internal readonly List<Tracking.Mark> fixes=new List<Tracking.Mark>();
    internal readonly List<string> deviceAlerts=new List<string>();
    internal string devices="暂无设备趋势。";
    internal string resources,network,warning="";
    internal string folder;
    internal const string Coverage="coverage-days.tsv";
    internal static void Mark(string root,DateTime utc){
        var path=Path.Combine(root,Coverage);
        var ticks=Health.Load(root,Coverage).Split('\n').Select(x=>x.Trim()).Where(s=>s.Length==18).Take(92);
        RunReports.Write(path,string.Join("\n",new[]{utc.Ticks.ToString()}.Concat(ticks)),false);
    }
    static string Scheme(Guid value){
        switch(value.ToString("D")){
            case "381b4222-f694-41f0-9685-ff5bb260df2e":return "平衡";
            case "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c":return "高性能";
            case "a1841308-3541-4fab-bc81-f71556f20b4a":return "节能";
            default:return "其他计划 "+value.ToString("N").Substring(0,6);
        }
    }
    internal static string PowerChange(Fact e){
        string a,b;Guid from,to;
        if(e.fields==null || !e.fields.TryGetValue("OldSchemeGuid",out a) || !e.fields.TryGetValue("NewSchemeGuid",out b) ||
            !Guid.TryParse(a,out from) || !Guid.TryParse(b,out to) || from==to)return null;
        return "电源计划   "+Scheme(from)+" → "+Scheme(to);
    }
    internal void Load(string root,string local,bool live){
        folder=local;
        var now=DateTime.UtcNow;
        var index=new RecentProblems(local);
        index.Load(root,160,false);
        if(live)index.HealthEvents(now);
        if(live)new DesktopHistory(root,Recorder.Boot()).Include(index);
        warning=index.warning+(index.skipped>0?" 有 "+index.skipped+" 份记录未载入。":"");
        facts=index.Groups(false).SelectMany(g=>g).Where(f=>f.occurred>0 && f.occurred<=now.Ticks && f.kind!="桌面帧间隔")
            .GroupBy(f=>string.IsNullOrEmpty(f.incident)?f.key:f.incident).Select(g=>g.First()).ToArray();
        foreach(string s in Health.Load(root,Coverage).Split('\n')){
            long stamp;
            if(long.TryParse(s,out stamp) && stamp>0 && stamp<=now.Ticks)days.Add(new DateTime(stamp,DateTimeKind.Utc).ToLocalTime().Date);
        }
        rounds=Tracking.Rounds(root,true).Where(r=>r.at<=now).ToArray();
        games=GamePerformance.Sessions(rounds);
        foreach(var row in rounds)days.Add(row.at.ToLocalTime().Date);
        foreach(var name in new[]{"followup.tsv","repairs.tsv"})fixes.AddRange(Tracking.History(Path.Combine(local,name)));
        foreach(string s in Health.Load(root,Health.Changes).Split('\n').Where(x=>x.Contains("新增或变更")).Take(120)){
            DateTime t;
            if(s.Length>20 && DateTime.TryParse(s.Substring(0,19),out t))changes.Add(new Change{at=t.ToUniversalTime(),title="驱动首次观测   "+s.Substring(20).Trim()});
        }
        if(live)try{
            foreach(var e in Analysis.Events(now.AddDays(-60),now,"(Provider[@Name='Microsoft-Windows-WindowsUpdateClient'] and EventID=19) or (Provider[@Name='Service Control Manager'] and EventID=7045)",96)){
                string name;
                changes.Add(new Change{at=e.time,title=(e.id==19?"Windows 更新   ":"新增服务   ")+
                    (e.fields.TryGetValue(e.id==19?"updateTitle":"ServiceName",out name)?name:"事件 "+e.id)});
            }
        }catch(Exception){warning+=" 更新日志不可用。";}
        if(live){
            try{
                foreach(var e in Analysis.Events(now.AddDays(-30),now,"Provider[@Name='Microsoft-Windows-UserModePowerService'] and EventID=12",128)){
                    string label=PowerChange(e);
                    if(label!=null)changes.Add(new Change{at=e.time,title=label});
                }
            }catch(Exception){warning+=" 电源日志不可用。";}
            try{
                foreach(var e in Analysis.Events(now.AddDays(-30),now,"Provider[@Name='MsiInstaller'] and EventID=11707",48,"Application"))
                    changes.Add(new Change{at=e.time,title="Windows Installer 安装成功记录 · #"+e.record});
            }catch(Exception){warning+=" 安装日志不可用。";}
        }
        foreach(var group in facts.Where(f=>ProblemCard.Category(f)==1 && !string.IsNullOrEmpty(f.identity)).GroupBy(f=>f.identity).Take(12)){
            try{
                var versions=AppUsage.Read(local,group.Key).GroupBy(x=>x.version).Select(x=>new{version=x.Key,at=x.Min(e=>e.from)}).OrderBy(x=>x.at).ToArray();
                foreach(var v in versions.Skip(1).Take(12))changes.Add(new Change{identity=group.Key,at=new DateTime(v.at,DateTimeKind.Utc),
                    title=group.First().app+"   v"+v.version+" 首次前台观测"});
            }catch(IOException){warning+=" 前台片段不可读。";}catch(UnauthorizedAccessException){warning+=" 前台片段权限不足。";}
        }
        foreach(var g in facts.Where(f=>!string.IsNullOrEmpty(f.identity) && !string.IsNullOrEmpty(f.version) && !string.IsNullOrEmpty(f.app))
            .GroupBy(f=>new{f.identity,f.version,f.app})){
            changes.Add(new Change{identity=g.Key.identity,at=new DateTime(g.Min(x=>x.occurred),DateTimeKind.Utc),title=g.Key.app+"   v"+g.Key.version+" 首次见于故障"});
        }
        changes.Sort((a,z)=>z.at.CompareTo(a.at));
        var episodes=ResourceGrowth.Read(root);
        var b=new StringBuilder("进程资源   /   私有内存、句柄与线程").AppendLine().AppendLine(ResourceGrowth.LimitText);
        foreach(string line in Health.Load(root,Health.FileName).Split('\n').Where(x=>x.StartsWith("显存趋势　")))b.AppendLine(line.Trim());
        if(episodes.Count==0)b.AppendLine("尚无达到持续增长条件的记录。");
        foreach(var g in episodes.GroupBy(x=>new{x.app,x.metric})){
            b.AppendLine().AppendLine(g.Key.app+"   ·   "+g.Count()+" 段增长，"+g.Count(x=>x.state==1)+" 段已回落");
            foreach(var e in g.Take(3))b.AppendLine(e.Describe());
        }
        b.AppendLine().AppendLine("前台图形对象   /   GDI 与 USER");
        var findings=GuiGrowth.Findings(local).ToArray();
        b.AppendLine(findings.Length==0?"暂无达到条件的记录。":string.Join("\r\n",findings));
        resources=b.AppendLine("同一前台进程约每分钟至多观察一次，需要连续 11 个有效样本。受保护进程或缺失版本可能无法读取。").ToString();
        try{devices=DeviceTrend.Report(DeviceTrend.Read(root),now,deviceAlerts)+"\r\n\r\n"+string.Join("\r\n",RiskReview.Storage(root).Take(8));}
        catch(Exception){devices="设备趋势记录暂不可读。";}
        network=live?LinkReview.Report(root,now):"离线示例";
    }
    internal int Count(DateTime day){return facts.Count(x=>x.At.Date==day.Date);}
    internal bool Known(DateTime day){return days.Contains(day.Date) || Count(day)>0 || changes.Any(c=>c.at.ToLocalTime().Date==day.Date) || fixes.Any(f=>f.time.Date==day.Date);}
    internal string Day(DateTime day){
        var b=new StringBuilder(day.ToString("yyyy 年 M 月 d 日")+"   /   "+Count(day)+" 条问题记录").AppendLine();
        b.AppendLine(days.Contains(day.Date)?"当天有采样记录，未必覆盖全天。":"缺少当天采样依据，无法区分未开机与未记录。");
        foreach(var f in facts.Where(x=>x.At.Date==day.Date).OrderByDescending(x=>x.occurred).Take(60))
            b.AppendLine(f.At.ToString("HH:mm:ss")+"    "+f.kind+"    "+f.app+(f.timeBasis=="仅发现时间"?"（发现时间）":""));
        foreach(var g in rounds.Where(x=>x.at.ToLocalTime().Date==day.Date).GroupBy(x=>x.name))
            b.AppendLine("图形采样　"+g.Key+"   "+g.Count()+" 窗口 · "+g.Count(x=>x.bad || x.brief)+" 异常");
        foreach(var c in changes.Where(c=>c.at.ToLocalTime().Date==day.Date).Take(24))b.AppendLine(c.ToString());
        foreach(var m in fixes.Where(x=>x.time.Date==day.Date).Take(20))b.AppendLine("处理记录　"+m.action+"   "+m.status);
        return b.AppendLine().Append("仅统计已载入且未排除的记录。"+warning).ToString();
    }
    internal static string Impact(IEnumerable<ProblemFact> facts,DateTime pivot,IEnumerable<AppUsage.Entry> usage){
        var b=new StringBuilder();
        foreach(bool after in new[]{false,true}){
            long lo=(after?pivot:pivot.AddDays(-7)).Ticks,hi=(after?pivot.AddDays(7):pivot).Ticks;
            var subset=facts.Where(f=>f.occurred>=lo && f.occurred<hi && f.timeBasis!="仅发现时间").ToArray();
            var samples=usage.Where(x=>x.from>=lo && x.to<=hi).ToArray();
            b.AppendLine((after?"之后":"之前")+"　"+subset.Length+" 条问题记录，前台已观察 "+(samples.Sum(x=>x.to-x.from)/1e7).ToString("0")+" 秒，"+
                samples.Where(x=>x.born>=lo && x.born<hi).Select(x=>x.born).Distinct().Count()+" 次启动");
            foreach(var v in samples.Select(x=>x.version).Union(subset.Select(x=>x.version)).Where(x=>!string.IsNullOrEmpty(x)).Take(8)){
                var seen=samples.Where(x=>x.version==v).ToArray();
                int faults=subset.Count(x=>x.version==v);
                b.AppendLine("    v"+v+"   "+faults+" 条问题   /   前台 "+(seen.Sum(x=>x.to-x.from)/1e7).ToString("0")+" 秒");
            }
        }
        return b.ToString();
    }
    internal static string ChangeEvidence(ProblemFact[] near,Change c,IEnumerable<DateTime> days,DateTime now){
        var result=new StringBuilder();
        var known=days.Select(x=>x.Date).Distinct().ToArray();
        DateTime day=c.at.ToLocalTime().Date;
        int left=known.Count(x=>x>=day.AddDays(-7) && x<day);
        int right=known.Count(x=>x>day && x<day.AddDays(7) && x<now.ToLocalTime().Date);
        result.AppendLine("观察覆盖　变更日前 "+left+" 个有记录日，之后 "+right+" 个已结束的有记录日，不含变更当天。");
        foreach(var g in near.GroupBy(x=>x.kind).OrderByDescending(g=>g.Count()).Take(8)){
            int a=g.Count(x=>x.occurred<c.at.Ticks),z=g.Count()-a;
            result.AppendLine(g.Key+"　"+a+" → "+z+" 条");
        }
        if(left<2 || right<2 || now<c.at.AddDays(2))result.AppendLine("覆盖不足　暂缓判断趋势，至少各观察两个有记录日。");
        else result.AppendLine("观察限制　有记录日不代表全天在线，需对照版本、启动次数与使用时间。");
        return result.ToString().TrimEnd();
    }
    internal string Compare(Change c){
        var b=new StringBuilder(c.ToString()).AppendLine().AppendLine("对照范围   /   变更前后各 7 天，之后最多统计至当前。");
        var near=facts.Where(f=>f.timeBasis!="仅发现时间" && Math.Abs((f.occurred-c.at.Ticks)/(double)TimeSpan.TicksPerDay)<=7 &&
            (c.identity==null || f.identity==c.identity)).ToArray();
        int before=near.Count(x=>x.occurred<c.at.Ticks);
        b.AppendLine(ChangeEvidence(near,c,days,DateTime.UtcNow));
        b.AppendLine("已记录问题　"+before+" → "+(near.Length-before)+" 条。");
        foreach(var g in near.Where(x=>!string.IsNullOrEmpty(x.identity) && ProblemCard.Category(x)==1)
            .GroupBy(x=>x.identity).OrderByDescending(x=>x.Count()).Take(4)){
            b.AppendLine().AppendLine(g.First().app);
            try{b.Append(Impact(g,c.at,AppUsage.Read(folder,g.Key).ToArray()));}catch(Exception){b.AppendLine("前台对照暂不可读。");}
        }
        b.AppendLine().AppendLine("软件兼容性   /   同签名复发").AppendLine(CaseReview.Compatibility(near,c.at));
        if(c.identity==null)foreach(var g in rounds.Where(x=>Math.Abs((x.at-c.at).TotalDays)<=7).GroupBy(x=>new{x.name,x.mode}).Take(8)){
            var a=g.Where(x=>x.at<c.at).ToArray();var z=g.Where(x=>x.at>=c.at).ToArray();
            if(a.Length==0 || z.Length==0)continue;
            b.AppendLine(g.Key.name+" · "+g.Key.mode+"   异常窗口   "+a.Count(x=>x.bad || x.brief)+"/"+a.Length+" → "+z.Count(x=>x.bad || x.brief)+"/"+z.Length);
            b.AppendLine(GamePulse.Impact(a,z));
        }
        b.AppendLine().AppendLine("首次观测与安装时刻可能不同。若以首次故障为界，起点本身即包含故障，不能用于判断升级导致故障。");
        if(changes.Any(x=>x!=c && Math.Abs((x.at-c.at).TotalDays)<1))b.AppendLine("相邻 24 小时还有其他变更，请逐项复测。");
        return b.Append("启动和时长仅来自前台片段，未观察到不等于零使用。故障与前台覆盖不同，不能据此推算真实故障率。"+warning).ToString();
    }
}
