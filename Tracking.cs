using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text;

internal static class Tracking {
    internal static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WhereError");
    internal static readonly string DeepFile=Path.Combine(Recorder.DefaultRoot,"deep.until");
    internal static DateTime DeepUntil(){
        try{
            long ticks;
            if(File.Exists(DeepFile) && long.TryParse(RunReports.Read(DeepFile),out ticks) && ticks>DateTime.UtcNow.Ticks && ticks<=DateTime.UtcNow.AddMinutes(31).Ticks)
                return new DateTime(ticks,DateTimeKind.Utc);
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return DateTime.MinValue;
    }
    internal static void Record(string root,FrameScene scene){
        if(scene==null || scene.gameStart<=0 || string.IsNullOrEmpty(scene.app))return;
        string path=Path.Combine(root,"games.tsv");
        if(File.Exists(path) && new FileInfo(path).Length>=4*1024*1024){
            var copy=path+".previous";
            if(File.Exists(copy))File.Replace(path,copy,null);else File.Move(path,copy);
        }
        string name=scene.app.Replace('\t',' ').Replace('\n',' ').Replace('\r',' ');
        File.AppendAllText(path,string.Join("\t",scene.to,scene.gameStart,name,scene.state=="已采样，发现帧异常"?1:0,scene.deep?1:0)+"\r\n",Recorder.Utf8);
    }
    internal sealed class Round {
        internal DateTime at;internal string name,session;internal bool bad,deep;
    }
    internal static IEnumerable<Round> Rounds(string root){
        foreach(string suffix in new[]{".previous",""}){
            string file=Path.Combine(root,"games.tsv"+suffix);
            if(!File.Exists(file))continue;
            using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var reader=new StreamReader(stream)){
                string line;
                while((line=reader.ReadLine())!=null){
                    var cols=line.Split('\t');long ticks;
                    if(cols.Length!=5 || !long.TryParse(cols[0],out ticks) || ticks<1 || ticks>DateTime.MaxValue.Ticks)continue;
                    yield return new Round{at=new DateTime(ticks,DateTimeKind.Utc),session=cols[1],name=cols[2],bad=cols[3]=="1",deep=cols[4]=="1"};
                }
            }
        }
    }
    internal static string Stats(IEnumerable<Round> rounds){
        var items=rounds.ToArray();int bad=items.Count(r=>r.bad);
        return items.Length==0?"暂无有效窗口":items.Select(r=>r.session).Distinct().Count()+" 场　卡顿 "+bad+" / "+items.Length+" 个有效窗口（"+(100.0*bad/items.Length).ToString("0.#")+"%）";
    }
    internal static string Compare(IEnumerable<Round> rounds,DateTime at){
        var b=new StringBuilder();
        foreach(var mode in rounds.GroupBy(r=>r.deep)){
            var before=mode.Where(r=>r.at<at).ToArray();var after=mode.Where(r=>r.at>=at).ToArray();
            b.AppendLine(mode.Key?"深度诊断":"日常记录").AppendLine("变更前　"+Stats(before)).AppendLine("变更后　"+Stats(after));
            if(before.Length<10 || after.Length<10)b.AppendLine("任一侧少于 10 个有效窗口，暂不判断趋势。");
            else{
                double change=100*(after.Average(r=>r.bad?1.0:0)-before.Average(r=>r.bad?1.0:0));
                b.AppendLine("卡顿窗口比例变化 "+change.ToString("+0.0;-0.0;0.0")+" 个百分点。请结合游戏场景及设置变化判断。");
            }
        }
        return b.ToString();
    }
    internal static string Diagnose(string symptom,DateTime local,string root){
        var from=local.AddMinutes(-10);var to=local.AddMinutes(10);
        var rows=new List<string>();
        var signals=new List<string>();
        foreach(var file in ReportFiles.Reports(root)){
            string name=Path.GetFileName(file);
            if(name.Length<19)continue;
            if(!name.Contains("_整机诊断报告_") && !name.Contains("_游戏会话_") && !name.StartsWith(from.ToString("yyyy-MM-dd")) && !name.StartsWith(to.ToString("yyyy-MM-dd")))continue;
            foreach(string raw in RunReports.Sections(RunReports.Read(file))){
                if(name.Contains("_游戏会话_")){
                    foreach(string line in raw.Split('\n').Where(s=>s.StartsWith("卡顿记录　"))){
                        DateTime start;
                        if(line.Length<28 || !DateTime.TryParseExact(line.Substring(5,23),StutterReports.Clock,CultureInfo.InvariantCulture,DateTimeStyles.None,out start))continue;
                        if(start>=from && start<=to){
                            rows.Add(start.ToString("HH:mm:ss")+"　"+line.Trim());
                            signals.Add("同一游戏会话记录到长帧");
                        }
                    }
                }
                var plot=FaultChart.Parse(file,raw);
                DateTime at=plot.marker;
                if(at==default(DateTime) || at<from || at>to)continue;
                string body=raw.Split(new[]{"—— 上次运行报告快照","近期异常重启对比"},StringSplitOptions.None)[0];
                rows.Add(at.ToString("HH:mm:ss")+"　"+body.Split('\n')[0].Trim());
                if(plot.stutter)signals.Add(ReportBrief.Read(body,false).Split('\n')[0].Trim());
                if(body.Contains("临界温度关机事件"))signals.Add("系统记录了临界温度关机");
                if(body.Contains("Windows 报告蓝屏"))signals.Add("Windows 确认蓝屏");
                if(body.Contains("显示驱动曾超时") || body.Contains("显示驱动超时"))signals.Add("显示驱动超时恢复");
                string module=body.Split('\n').FirstOrDefault(s=>s.StartsWith("故障模块  "));
                if(module!=null)signals.Add(module.Trim());
                if(body.Contains("热限制标志有效") || body.Contains("已观察到该 GPU 的热限制标志"))signals.Add("采样记录到 GPU 热限制");
                string contention=body.Split('\n').FirstOrDefault(s=>s.StartsWith("进程对照　") && s.Contains("升高，卡顿"));
                if(contention!=null)signals.Add(contention.Trim());
            }
        }
        string events=Health.Timeline(root,from.ToUniversalTime(),to.ToUniversalTime());
        foreach(string clue in new[]{"显卡驱动恢复","资源耗尽","硬件错误记录","存储设备异常","设备驱动异常","服务意外退出","更新失败","USB 启动失败"})
            if(events.Contains(clue))signals.Add(clue);
        var network=Health.Load(root,NetworkMonitor.ReportName);
        var probes=new List<string>();
        foreach(var line in network.Split('\n')){
            DateTime probe;
            if(line.Length>19 && line.Contains("  网关 ") && DateTime.TryParseExact(line.Substring(0,19),"yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture,DateTimeStyles.None,out probe) && probe>=from && probe<=to)
                probes.Add(line.TrimEnd());
        }
        if(symptom.Contains("网络") && probes.Count>0)rows.AddRange(probes.OrderBy(v=>Math.Abs((DateTime.ParseExact(v.Substring(0,19),"yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture)-local).TotalSeconds)).Take(4));
        var related=Rounds(root).Where(r=>r.at.ToLocalTime()>=from && r.at.ToLocalTime()<=to).GroupBy(r=>r.name).ToArray();
        var b=new StringBuilder(symptom+"　"+local.ToString("yyyy-MM-dd HH:mm")+" 前后 10 分钟").AppendLine();
        b.AppendLine(signals.Count==0?"证据不足，无法定位具体原因。":"同期线索　"+string.Join("、",signals.Distinct().Take(6)));
        string advice="对照相同场景复测，检查近期驱动和系统变更。";
        if(events.Contains("资源耗尽"))advice="检查内存提交量和持续增长的进程，关闭对应程序后对照复测。";
        else if(events.Contains("存储设备异常"))advice="优先备份重要文件，再检查磁盘健康和连接。";
        else if(signals.Any(s=>s.Contains("显") && s.Contains("驱动")))advice="核对显卡驱动版本变化，比较更新前后的同一游戏。";
        else if(symptom.Contains("网络"))advice="对照网关和两个公网目标的延迟及未应答次数，核对进程流量覆盖。";
        else if(symptom.Contains("重启"))advice="查看重启前现场、停止码和转储。事件 41 本身无法确认供电故障。";
        else if(symptom.Contains("卡顿"))advice="打开卡顿报告查看进程对照，复现时可限时提高帧采样频率。";
        else if(symptom.Contains("闪退"))advice="对照同一应用的异常代码和故障模块，记录升级后是否复现。";
        else if(symptom.Contains("USB"))advice="核对同一设备的移除和启动时间，更换端口后对比。";
        if(signals.Any(s=>s.Contains("GPU 热限制")))advice="先检查散热、风扇与功耗设置，再用相同负载复测。";
        else if(signals.Any(s=>s.Contains("升高，卡顿")))advice="在安全退出对应后台应用后复测，比较同一游戏的卡顿窗口占比。";
        string strength=signals.Any(s=>s.Contains("确认蓝屏") || s.Contains("临界温度关机"))?"已确认系统事件，具体诱因需核对":
            signals.Count>0?"疑似关联，建议复测":"证据不足";
        b.AppendLine("证据强度　"+strength);
        if(related.Length>0)foreach(var group in related)b.AppendLine(group.Key+"　"+Stats(group));
        else if(symptom.Contains("卡顿"))b.AppendLine("缺少同期有效前台帧窗口，无法排除游戏冻结。");
        return b.AppendLine("建议　"+advice).AppendLine("时间相近只能作为关联线索。").AppendLine()
            .AppendLine("同期报告").AppendLine(rows.Count==0?"没有匹配的报告。":string.Join("\r\n",rows.OrderBy(v=>v)))
            .AppendLine().AppendLine("设备与系统事件").AppendLine(events).ToString();
    }
}
