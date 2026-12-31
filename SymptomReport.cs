using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

internal static class SymptomReport {
    sealed class Hit {
        internal string kind,app="",key,detail,startup;
        internal DateTime at;
        internal int strength;
        internal ApplicationIncident incident;
        internal bool Matches(string symptom){
            if(kind==symptom)return true;
            if(symptom=="黑屏后恢复")return kind=="显卡驱动恢复";
            if(symptom=="整机无响应后重启")return kind=="蓝屏" || kind=="整机中断";
            if(symptom=="黑屏或蓝屏")return kind=="蓝屏" || kind=="显卡驱动恢复";
            if(symptom=="突然关机或重启")return kind=="蓝屏" || kind=="整机中断";
            if(symptom=="电脑运行缓慢")return kind=="资源耗尽" || kind=="存储设备异常" ||
                detail.Contains(PagingEvidence.Pressure) || detail.Contains(PagingEvidence.Storage);
            return symptom=="USB 设备异常" && kind.StartsWith("USB ");
        }
    }
    static string Name(string s){
        s=(s??"").Trim().Split('/','\\').Last();
        return s.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)?s.Substring(0,s.Length-4):s;
    }
    static string Line(string text,string prefix){
        int i=text.IndexOf(prefix,StringComparison.Ordinal);
        if(i<0)return "";
        i+=prefix.Length;int end=text.IndexOf('\n',i);
        return text.Substring(i,(end<0?text.Length:end)-i).Trim();
    }
    internal static DateTime Time(string s){
        DateTime t;
        if(s.Length>=23 && DateTime.TryParseExact(s.Substring(0,23),StutterReports.Clock,CultureInfo.InvariantCulture,DateTimeStyles.None,out t))return t;
        if(s.Length>=19 && DateTime.TryParseExact(s.Substring(0,19),"yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture,DateTimeStyles.None,out t))return t;
        return DateTime.MinValue;
    }
    static string Availability(int state){
        return state==1?"有同期窗口":state==2?"采集不完整":"无可确认记录";
    }
    internal static string Session(string root,DateTime at){
        string folder=Path.Combine(root,"sessions");
        if(!Directory.Exists(folder))return null;
        string key=Recorder.BootKey(at);
        return Directory.GetDirectories(folder).Where(d=>{
            DateTime boot;string name=Path.GetFileName(d);
            return string.CompareOrdinal(name,key)<=0 && DateTime.TryParseExact(name,"yyyyMMddTHHmmss",
                CultureInfo.InvariantCulture,DateTimeStyles.None,out boot);
        }).OrderByDescending(d=>d,StringComparer.Ordinal).FirstOrDefault();
    }
    internal static string Coverage(string root,DateTime local,string target){
        var at=local.ToUniversalTime();
        long tick=at.Ticks;
        var b=new StringBuilder("查询时刻的采样覆盖 · "+local.ToString("HH:mm:ss")).AppendLine();
        var samples=new List<Sample>();var scenes=new List<FrameScene>();
        try{
            var session=Session(root,at);
            if(session!=null)StutterReports.ReadWindow(at.AddSeconds(-5),at.AddSeconds(5),session,samples,scenes);
        }catch(IOException){b.AppendLine("部分采样日志读取失败。");}
        catch(UnauthorizedAccessException){b.AppendLine("采样日志读取权限不足。");}
        var frame=scenes.FirstOrDefault(s=>s.from<=tick && tick<s.to);
        var net=scenes.FirstOrDefault(s=>s.networkFrom>0 && s.networkFrom<=tick && tick<s.networkTo);
        bool pause=net!=null || scenes.Any(s=>s.pauseFrom>0 && s.pauseFrom<=tick && tick<s.pauseUntil);
        bool known=frame!=null && frame.gameStart>0 && !string.IsNullOrEmpty(frame.app);
        bool matches=known && (target=="" || Name(frame.app).Equals(target,StringComparison.OrdinalIgnoreCase));
        b.AppendLine("前台进程　"+(!known?"身份未确认":frame.app+(matches?"":"，与查询应用不同")));
        b.AppendLine("帧探测　"+(frame!=null?(frame.state??"状态未知"):(pause?"计划内未采样":"无覆盖记录，状态未知")));
        b.AppendLine("进程对照　"+Availability(matches?frame.processState:0)+"　分页　"+Availability(matches?frame.pagingState:0));
        var nearest=samples.OrderBy(s=>Math.Abs(s.utc-tick)).FirstOrDefault();
        b.AppendLine("系统　"+(nearest==null?"前后 5 秒没有采样":"最近采样 "+new DateTime(nearest.utc,DateTimeKind.Utc).ToLocalTime().ToString("HH:mm:ss.fff")));
        var probe=Health.Load(root,NetworkMonitor.ReportName).Split('\n').Where(s=>s.Contains("  网关 ")).Select(Time)
            .Where(d=>Math.Abs((d-local).TotalSeconds)<=5).OrderBy(d=>Math.Abs((d-local).TotalSeconds)).FirstOrDefault();
        return b.AppendLine("网络　"+(probe==DateTime.MinValue?"前后 5 秒没有探测记录":"最近探测 "+probe.ToString("HH:mm:ss"))+
            "　进程流量　"+Availability(net==null?0:net.trafficState)).ToString();
    }
    // Cache time bounds, never report bodies. Re-enumerate live files so deletion wins.
    sealed class Bounds {internal long stamp,size;internal DateTime first,last;}
    static readonly Dictionary<string,Bounds> ranges=new Dictionary<string,Bounds>();
    internal static bool Overlaps(string path,DateTime from,DateTime to){
        var info=new FileInfo(path);long stamp=info.LastWriteTimeUtc.Ticks,size=info.Length;
        Bounds b;
        lock(ranges)if(ranges.TryGetValue(path,out b) && b.stamp==stamp && b.size==size)
            return b.last>=from && b.first<=to;
        const string prefix="WhereError · 游戏会话　最近卡顿 ";
        var header=File.ReadLines(path).FirstOrDefault();
        if(header==null || !header.StartsWith(prefix))return true;
        DateTime last=Time(header.Substring(prefix.Length)),first;
        string name=info.Name;
        if(name.Length<19 || last==DateTime.MinValue ||
            !DateTime.TryParseExact(name.Substring(0,19),"yyyy-MM-dd_HH-mm-ss",CultureInfo.InvariantCulture,DateTimeStyles.None,out first) ||
            first>last || TimeZoneInfo.Local.IsAmbiguousTime(first) || TimeZoneInfo.Local.IsAmbiguousTime(last))return true;
        b=new Bounds{stamp=stamp,size=size,first=first.AddMinutes(-1),last=last.AddMinutes(1)};
        lock(ranges){if(ranges.Count>=4096)ranges.Clear();ranges[path]=b;}
        return b.last>=from && b.first<=to;
    }
    static IEnumerable<Hit> Saved(string root,DateTime from,DateTime to){
        foreach(var file in ReportFiles.Reports(root)){
            string name=Path.GetFileName(file);
            if(name.Contains("_软件启动失败_")){
                if(!name.StartsWith(from.ToString("yyyy-MM-dd")) && !name.StartsWith(to.ToString("yyyy-MM-dd")))continue;
                ProblemFact[] launches;
                try{launches=RecentProblems.Read(file,File.GetLastWriteTimeUtc(file).Ticks);}
                catch(IOException){continue;}catch(UnauthorizedAccessException){continue;}
                foreach(var f in launches.Where(f=>f.kind=="启动失败" && f.At>=from && f.At<=to))
                    yield return new Hit{kind="软件启动失败",app=f.app,key=f.key,at=f.At,strength=3,startup=f.startup,
                        detail=f.source+"　"+StartupDiagnosis.Explain(f.startup)};
                continue;
            }
            bool machine=name.Contains("_整机诊断报告_"),game=GameArchive.IsGame(file);
            if(!machine && !game && !name.EndsWith("_自动卡顿线索.txt"))continue;
            if(!machine && !game && !name.StartsWith(from.ToString("yyyy-MM-dd")) && !name.StartsWith(to.ToString("yyyy-MM-dd")))continue;
            if(machine){
                DateTime at=FaultChart.Occurred(file);
                if(at<from || at>to)continue;
            }
            string raw;
            try{if(game && !Overlaps(file,from,to))continue;raw=RunReports.Read(file);}catch(IOException){continue;}catch(UnauthorizedAccessException){continue;}
            if(machine){
                string body=raw.Split(new[]{"近期异常重启对比","—— 上次运行报告快照","Windows 系统事件（"},StringSplitOptions.None)[0];
                string stop=Line(body,"Windows 蓝屏停止码 ");
                bool blue=stop!="" || body.Contains("已确认：Windows 报告蓝屏");
                string clue=Line(body,"已确认：");
                string context=Line(body,"有迹象：估计中断前 ");
                if(context!="")clue+=" 估计中断前 "+context;
                if(body.Contains("硬件线索：存在 WHEA"))clue+=" 同期有 WHEA 记录。";
                string recap=Line(body,"中断复盘　");
                if(recap!="")clue+=" "+recap;
                var label=FaultChart.ArchiveCaption(file);var stamp=Time(label);
                yield return new Hit{kind=blue?"蓝屏":"整机中断",at=stamp,key="boot:"+Line(body,"本次启动（本地时间） ")+stamp.Ticks,
                    strength=label.Contains("（估计）")?3:1,detail=label.Substring(Math.Min(20,label.Length))+"。"+clue};
                continue;
            }
            IEnumerable<string> items=game?(IEnumerable<string>)new GameArchive(raw,true).entries:RunReports.Sections(raw);
            foreach(string part in items){
                var frame=Line(part,"应用帧提交波动　");
                var start=Time(Line(part,StutterReports.Span));
                var fallback=Time(Line(part,"WhereError · 自动卡顿线索　"));
                if(start==DateTime.MinValue)start=fallback;
                if((frame!="" || game) && start>=from && start<=to){
                    string app=frame==""?GameArchive.First(part).Split('　').Last():frame.Split(new[]{"（PID "},StringSplitOptions.None)[0];
                    string memory=Line(part,PagingEvidence.Prefix);
                    string comparison=Line(part,"进程对照　");
                    string duration=Line(part,"最长帧间隔 ");
                    bool summary=part.Contains(GameArchive.Legacy);
                    string detail=(duration==""?"应用长帧":"最长帧间隔 "+duration)+"。"+
                        (summary?GameArchive.Legacy+"。":memory!=""?memory.Replace("｜","。"):frame);
                    if(frame.Contains(ProcessTraffic.Short))detail=ProcessTraffic.Short+"　"+detail;
                    var candidates=Bottleneck.Candidates(part);
                    if(candidates.Length>0)detail=string.Join("。",candidates)+"。"+detail;
                    string disk=Line(part,"存储线索　");
                    if(disk!="")detail+=" "+disk;
                    string later=Line(part,"后续内存对照　");
                    if(later!="")detail+=" 后续内存对照　"+later;
                    if(comparison.Contains("升高，卡顿"))detail+=" "+comparison;
                    yield return new Hit{kind="游戏卡顿",app=app,at=start,key="frame:"+Name(app)+start.Ticks,
                        strength=summary?1:duration==""?2:3,detail=detail};
                }
                var net=Time(Line(part,"网络异常首轮　"));
                if(net==DateTime.MinValue && part.Contains("网络探测波动　"))net=fallback;
                if(net>=from && net<=to){
                    string detail=Line(part,"本次判断　").Replace("｜","。");
                    yield return new Hit{kind="网络异常",at=net,key="net:"+net.Ticks,strength=detail==""?1:3,
                        detail=detail==""?"双目标波动，缺少同期归因。":detail};
                }
            }
        }
    }
    static string Reconstruction(string symptom,string root,DateTime local,Hit[] hits,string target){
        bool screen=symptom=="黑屏后恢复";
        if(!screen && symptom!="整机无响应后重启" && symptom!="蓝屏" && symptom!="突然关机或重启" &&
            symptom!="存储设备异常" && symptom!="硬件错误记录")return "";
        var center=hits.FirstOrDefault(h=>h.Matches(symptom) && Math.Abs((h.at-local).TotalSeconds)<=90);
        var pivot=center==null?local:center.at;
        var nearby=hits.Where(h=>Math.Abs((h.at-pivot).TotalSeconds)<=90).ToArray();
        var lines=new List<Tuple<DateTime,string>>();
        foreach(var h in nearby)lines.Add(Tuple.Create(h.at,h.kind+"　"+h.app));
        var b=new StringBuilder("现场时间线 · 前后 90 秒").AppendLine();
        if(screen)b.AppendLine(center==null?"没有同期显示驱动恢复证据。未记录屏幕可见性，无法确定黑屏原因。":
            "Windows 记录到显示驱动恢复。无法确认实际黑屏时长或显卡是否损坏。");
        if(nearby.Any(h=>h.kind=="整机中断" || h.kind=="蓝屏"))b.AppendLine("附近有整机中断或蓝屏，不能把下一次启动的帧当作原会话恢复。");
        if(nearby.Any(h=>h.kind=="进入睡眠" || h.kind=="系统唤醒" || h.kind=="关机或重启请求" || h.kind=="日志服务停止"))
            b.AppendLine("同期有电源或服务状态变化，请先排除睡眠、正常退出和主动重启。");
        try{
            DateTime at=pivot.ToUniversalTime();
            var dir=Session(root,at);
            if(dir!=null){
                var samples=new List<Sample>();var scenes=new List<FrameScene>();
                StutterReports.ReadWindow(at.AddSeconds(-90),at.AddSeconds(90),dir,samples,scenes);
                var prior=samples.Where(s=>s.utc<=at.Ticks).OrderByDescending(s=>s.utc).FirstOrDefault();
                var next=samples.Where(s=>s.utc>at.Ticks).OrderBy(s=>s.utc).FirstOrDefault();
                if(prior!=null)lines.Add(Tuple.Create(new DateTime(prior.utc,DateTimeKind.Utc).ToLocalTime(),"标线前最近系统采样"));
                if(next!=null)lines.Add(Tuple.Create(new DateTime(next.utc,DateTimeKind.Utc).ToLocalTime(),"同次启动的后续系统采样"));
                if(prior==null || next==null || next.utc-prior.utc>8*TimeSpan.TicksPerSecond)
                    b.AppendLine("标线附近系统采样不连续。记录中断不能单独证明死机或断电。");
                var valid=scenes.Where(s=>s.gameStart>0 && s.to>0 && s.to<=DateTime.MaxValue.Ticks &&
                    (target=="" || Name(s.app).Equals(target,StringComparison.OrdinalIgnoreCase))).ToArray();
                var before=valid.Where(s=>s.to<=at.Ticks).OrderByDescending(s=>s.to).FirstOrDefault();
                if(before!=null){
                    lines.Add(Tuple.Create(new DateTime(before.to,DateTimeKind.Utc).ToLocalTime(),"前台 "+before.app+" · "+before.state));
                    var after=valid.Where(s=>s.from>=at.Ticks && s.gameStart==before.gameStart && s.app==before.app)
                        .OrderBy(s=>s.from).FirstOrDefault();
                    if(after!=null)lines.Add(Tuple.Create(new DateTime(after.to,DateTimeKind.Utc).ToLocalTime(),"同一进程再次采到帧提交 · "+after.state));
                    else if(screen)b.AppendLine("没有同一进程的后续有效帧证据。");
                }
            }
        }catch(IOException){b.AppendLine("现场日志不可用。");}catch(UnauthorizedAccessException){b.AppendLine("现场日志读取受限。");}
        foreach(var item in lines.OrderBy(p=>p.Item1).Take(30))b.AppendLine(item.Item1.ToString("HH:mm:ss.fff")+"　"+item.Item2);
        if(lines.Count==0)b.AppendLine("没有可用的同期记录。");
        return b.ToString();
    }
    internal static string Analyze(string symptom,DateTime local,string root,string app,string events){
        var from=local.AddMinutes(-10);var to=local.AddMinutes(10);
        string target=Name(app);
        Func<string,bool> match=s=>target=="" || Name(s).Equals(target,StringComparison.OrdinalIgnoreCase);
        var hits=Saved(root,from,to).ToList();
        var apps=ApplicationIncident.Read(root,from,to).ToList();
        foreach(var e in apps)hits.Add(new Hit{at=e.at,kind=e.Kind,app=e.name,key="app:"+e.id,detail=e.Finding(),incident=e,strength=3});
        foreach(var row in events.Split('\n')){
            DateTime time=Time(row);
            if(time<from || time>to)continue;
            var fields=row.Split('　');
            if(fields.Length<2)continue;
            string kind=fields[1].Trim();
            if(!new[]{"进入睡眠","系统唤醒","关机或重启请求","日志服务停止","显卡驱动恢复","资源耗尽","硬件错误记录","存储设备异常","设备驱动异常","服务意外退出","更新失败","USB 启动失败","USB 设备移除"}.Contains(kind))continue;
            hits.Add(new Hit{kind=kind,at=time,key="system:"+row.Trim(),strength=2,detail=fields.Length>=3?fields[2]:kind+"，详见同期系统事件。"});
        }
        var ranked=hits.Where(h=>h.at>=from && h.at<=to && (h.app=="" || match(h.app)))
            .OrderByDescending(h=>h.Matches(symptom)).ThenByDescending(h=>target!="" && match(h.app))
            .ThenBy(h=>Math.Abs((h.at-local).TotalSeconds)).ThenByDescending(h=>h.strength)
            .GroupBy(h=>h.key,StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).ToArray();
        var best=ranked.FirstOrDefault(h=>h.Matches(symptom));
        var b=new StringBuilder(symptom+"　"+local.ToString("yyyy-MM-dd HH:mm:ss")+" 前后 10 分钟"+(target==""?"":"　应用 "+target)).AppendLine().AppendLine();
        string advice="确认发生时间及应用名称，保留下一次故障现场。";
        if(best==null)b.AppendLine("证据不足，未找到直接匹配该症状的记录。同期其他事件仅供对照。");
        else{
            if(best.kind=="游戏卡顿"){
                var disk=ranked.Where(h=>h.kind=="存储设备异常" && Math.Abs((h.at-best.at).TotalSeconds)<=30)
                    .OrderBy(h=>Math.Abs((h.at-best.at).TotalSeconds)).FirstOrDefault();
                if(disk!=null)b.AppendLine("存储对照　"+(disk.at<best.at?"卡顿前":disk.at>best.at?"卡顿后":"同一时刻")+
                    " "+Math.Abs((disk.at-best.at).TotalSeconds).ToString("0.#")+" 秒　"+disk.detail+"。先后顺序不能证明因果。");
            }
            b.AppendLine("最匹配记录　"+best.at.ToString("HH:mm:ss.fff")+"　"+best.kind+"　"+best.app);
            if(best.incident!=null){
                b.AppendLine(best.incident.Explain(ApplicationIncident.Read(root,best.at.AddDays(-30),best.at)));
                advice=best.incident.hang?"核对应用无响应时的资源占用和等待情况。":"对照应用日志、版本变化和崩溃转储。";
            }else{
                b.AppendLine(best.detail);
                if(best.kind=="软件启动失败")advice=StartupDiagnosis.Next(best.startup);
                else if(best.detail.Contains(PagingEvidence.Pressure))advice="关闭高内存后台应用后复测，比较游戏硬缺页和帧间隔。";
                else if(best.detail.Contains(PagingEvidence.Storage) || best.kind=="存储设备异常")advice="核对磁盘响应延迟及读写进程，确认有无设备错误。";
                else if(best.kind=="游戏卡顿")advice="打开本次曲线，核对帧间隔、分页和进程对照。";
                else if(best.kind=="网络异常")advice="对照同期网关、公网延迟和进程流量覆盖。";
                else if(best.kind=="蓝屏" || best.kind=="显卡驱动恢复")advice="核对停止码、转储和显卡驱动变化。";
                else if(best.kind=="硬件错误记录")advice="核对重复设备和严重程度。上游桥记录无法确定下游故障设备。";
                else if(best.kind=="整机中断")advice="查看重启前现场。事件 41 本身无法确认供电故障。";
                else if(best.kind=="资源耗尽")advice="检查提交量与持续增长的进程。";
                else if(best.kind.StartsWith("USB "))advice="核对同一设备的移除和启动时间。";
            }
        }
        b.AppendLine("建议　"+advice).AppendLine("时间相近只能作为关联线索。").AppendLine();
        string context=Reconstruction(symptom,root,local,ranked,target);
        if(context!="")b.AppendLine(context);
        b.AppendLine(Coverage(root,local,target));
        b.AppendLine("匹配与同期记录 · "+ranked.Length+" 条");
        foreach(var h in ranked.Take(30))b.AppendLine((h.Matches(symptom)?"匹配　":"同期　")+h.at.ToString("HH:mm:ss.fff")+"　"+h.kind+"　"+h.app+"　"+h.detail);
        if(ranked.Length>30)b.AppendLine("仅列出排序靠前的 30 条。");
        if(symptom.Contains("网络")){
            var probes=Health.Load(root,NetworkMonitor.ReportName).Split('\n').Where(s=>s.Contains("  网关 ") && Time(s)>=from && Time(s)<=to)
                .OrderBy(v=>Math.Abs((Time(v)-local).TotalSeconds)).Take(4);
            foreach(string p in probes)b.AppendLine(p.Trim());
        }
        if(symptom.Contains("卡顿") || symptom.Contains("缓慢")){
            var related=Tracking.Rounds(root).Where(r=>match(r.name) && r.at.ToLocalTime()>=from && r.at.ToLocalTime()<=to).GroupBy(r=>r.name+" · "+r.mode).ToArray();
            foreach(var group in related)b.AppendLine(group.Key+"　"+Tracking.Stats(group)+"　"+Tracking.BriefStats(group.ToArray()));
            if(related.Length==0 && !ranked.Any(h=>h.detail.Contains(ProcessTraffic.Short)))b.AppendLine("缺少同期前台帧窗口统计，无法排除游戏冻结。");
        }
        return b.AppendLine().AppendLine("设备与系统事件").AppendLine(events).ToString();
    }
}
