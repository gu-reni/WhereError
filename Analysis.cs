using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Text;
using System.Threading;
using System.Xml.Linq;

internal sealed class Fact {
    public Dictionary<string,string> fields;
    public string provider,detail;
    public int id;
    public long code;
    public DateTime time;
    public DateTime? bootTime,interruption;
    public long? record;
}
internal static class Analysis {
    static string Stamp(DateTime utc){return utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");}
    internal static List<Fact> Events(DateTime from,DateTime to,string filter,int limit,string channel="System",bool newest=true){
        Func<DateTime,string> iso=t=>t.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ",CultureInfo.InvariantCulture);
        string query="*[System[TimeCreated[@SystemTime >= '"+iso(from)+"' and @SystemTime <= '"+iso(to)+"'] and ("+filter+")]]";
        var q=new EventLogQuery(channel,PathType.LogName,query){ReverseDirection=newest};
        var result=new List<Fact>();
        using(var reader=new EventLogReader(q)){
            for(int i=0;i<limit;i++)using(var ev=reader.ReadEvent()){
                if(ev==null)break;
                var xml=XDocument.Parse(ev.ToXml());
                if(ev.ProviderName=="Microsoft-Windows-AppLocker" && ev.Id==8004){
                    var blocked=StartupDiagnosis.BlockedFile(xml);
                    blocked.time=ev.TimeCreated.Value.ToUniversalTime();blocked.record=ev.RecordId;
                    result.Add(blocked);continue;
                }
                var fields=xml.Descendants().Where(x=>x.Name.LocalName=="Data").ToList();
                var code=fields.FirstOrDefault(x=>(string)x.Attribute("Name")=="BugcheckCode");long number=0;
                if(code!=null)long.TryParse(code.Value,out number);
                // WER-SystemErrorReporting records its stop code in param1 as hexadecimal.
                if(ev.ProviderName=="Microsoft-Windows-WER-SystemErrorReporting"){
                    var param=fields.FirstOrDefault(x=>(string)x.Attribute("Name")=="param1");
                    if(param!=null){var match=System.Text.RegularExpressions.Regex.Match(param.Value,@"^0x([0-9a-fA-F]+)");if(match.Success)long.TryParse(match.Groups[1].Value,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out number);}
                }
                var startField=fields.FirstOrDefault(x=>(string)x.Attribute("Name")=="StartTime");
                DateTime start; DateTime? kernelStart=null;
                if(startField!=null && DateTime.TryParse(startField.Value,CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal|DateTimeStyles.AssumeUniversal,out start))kernelStart=start;
                string detail=string.Join(", ",fields.Where(x=>x.Value.Length>0&&x.Value.Length<240).Take(12).Select(x=>(string)x.Attribute("Name")+"="+x.Value));
                if(ev.ProviderName=="Microsoft-Windows-WHEA-Logger"){
                    try{
                        string description=ev.FormatDescription();
                        if(!string.IsNullOrWhiteSpace(description))detail=description.Substring(0,Math.Min(description.Length,1200))+" "+detail;
                    }catch(EventLogException){}
                }
                var data=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                for(int n=0;n<fields.Count;n++)data[(string)fields[n].Attribute("Name")??n.ToString()]=fields[n].Value;
                var binary=ev.Id==6008?xml.Descendants().FirstOrDefault(x=>x.Name.LocalName=="Binary"):null;
                result.Add(new Fact{interruption=binary==null?null:IncidentDetails.Event6008Time(binary.Value),fields=data,bootTime=kernelStart,provider=ev.ProviderName,id=ev.Id,time=ev.TimeCreated.Value.ToUniversalTime(),record=ev.RecordId,code=number,detail=detail});
            }
        }
        return result;
    }
    const string Recovery="(Provider[@Name='Microsoft-Windows-Kernel-Power'] and (EventID=41 or EventID=86)) or (Provider[@Name='EventLog'] and EventID=6008) or (Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001)";
    internal static bool Unexpected(List<Fact> recovery,List<Fact> ending){
        bool crash=recovery.Any(e=>(e.provider=="Microsoft-Windows-Kernel-Power" && (e.id==86 || (e.id==41 && e.code!=0)))
            || (e.provider=="Microsoft-Windows-WER-SystemErrorReporting" && e.id==1001 && e.code!=0));
        if(crash)return true;
        bool unclean=recovery.Any(e=>(e.provider=="Microsoft-Windows-Kernel-Power" && e.id==41) || (e.provider=="EventLog" && e.id==6008));
        // A request alone may have been cancelled or followed by a hang.
        var request=ending.FirstOrDefault(e=>e.provider.Equals("User32",StringComparison.OrdinalIgnoreCase) && e.id==1074);
        bool completed=request!=null && ending.Any(e=>e.provider=="EventLog" && e.id==6006 && e.time>=request.time && e.time-request.time<TimeSpan.FromMinutes(15));
        return unclean && !completed;
    }
    internal const string SceneTitle="重启前现场摘要";
    static DateTime? ResolveTime(List<Fact> recovery,List<Sample> samples,DateTime boot,DateTime? prior,out string warning){
        warning=null;
        var estimates=recovery.Where(e=>e.id==6008 && e.interruption.HasValue).Select(e=>e.interruption.Value).Distinct().ToArray();
        if(estimates.Length==0)return null;
        var end=estimates[0];
        if(estimates.Length>1 || end>=boot || end.Year<2000 || (prior.HasValue && end<prior.Value) || samples.Any(s=>s.utc>end.Ticks)){
            warning="时间冲突，6008 提供的时间 "+string.Join("、",estimates.Select(Stamp))+" 与采样、启动边界或其他记录不一致，不用于定位。";
            return null;
        }
        return end;
    }
    static string Seconds(TimeSpan gap){return gap.TotalSeconds.ToString("0.###",CultureInfo.InvariantCulture);}
    internal static string SceneSummary(List<Fact> recovery,List<Sample> samples,DateTime boot){
        string warning;
        var end=ResolveTime(recovery,samples,boot,null,out warning);
        return SceneSummary(recovery,samples,end,warning);
    }
    static string SceneSummary(List<Fact> recovery,List<Sample> samples,DateTime? end,string warning){
        var b=new StringBuilder(SceneTitle).AppendLine();
        if(warning!=null)b.AppendLine(warning);
        b.AppendLine(end.HasValue?"Windows 6008 估计中断于 "+Stamp(end.Value)+"。":"中断时间未知，启动时间仅代表发现异常。");
        var last=samples.OrderByDescending(s=>s.utc).FirstOrDefault();
        var app=samples.Select(s=>s.scene).Where(f=>f!=null && f.foregroundAt>0 && !string.IsNullOrEmpty(f.app)).OrderByDescending(f=>f.foregroundAt).FirstOrDefault();
        b.AppendLine(app==null?"前台应用：没有已确认的记录。":"最后确认的前台应用："+app.app+"（"+Stamp(new DateTime(app.foregroundAt,DateTimeKind.Utc))+"）。");
        if(last==null)b.AppendLine("上次启动没有可用的硬件采样。");
        else{
            var at=new DateTime(last.utc,DateTimeKind.Utc);
            b.AppendLine("末次系统采样："+Stamp(at)+"。");
            var warm=samples.Where(s=>s.utc>=last.utc-5*TimeSpan.TicksPerMinute).OrderByDescending(s=>s.utc).ToArray();
            b.AppendLine(end.HasValue?"距估计中断 "+Seconds(end.Value-at)+" 秒；此后的硬件状态未知。":"无法计算最后一条记录到中断的间隔。");
            foreach(bool cpu in new[]{true,false}){
                string label=(cpu?"CPU":"GPU")+" 最后可用温度：";
                var point=warm.FirstOrDefault(s=>Metrics.TemperatureKey(s.metrics,cpu)!=null);
                if(point==null){b.AppendLine(label+"暂无读数。");continue;}
                var key=Metrics.TemperatureKey(point.metrics,cpu);
                long ticks=key.Contains(" | ")?point.sensorUtc:point.utc;
                string stamp="采集时间未知";
                if(ticks>0 && ticks<=point.utc){
                    var measured=new DateTime(ticks,DateTimeKind.Utc);
                    stamp="记录于 "+Stamp(measured)+(end.HasValue?"，距估计中断 "+Seconds(end.Value-measured)+" 秒":"");
                }else if(ticks>point.utc)stamp="传感器时间冲突";
                b.AppendLine(label+Metrics.Temperature(point.metrics,cpu)+"（"+stamp+"）。");
            }
            var frame=warm.Select(s=>s.scene).FirstOrDefault(f=>f!=null);
            if(frame!=null && end.HasValue && end.Value.Ticks>=frame.pauseFrom && frame.pauseFrom>0 && end.Value.Ticks<frame.pauseUntil)b.AppendLine("估计中断时刻落在帧探测计划暂停区间。");
            if(frame!=null)b.AppendLine("最近帧窗口："+Stamp(new DateTime(frame.from,DateTimeKind.Utc))+" 至 "+Stamp(new DateTime(frame.to,DateTimeKind.Utc))+"，"+frame.state+"。");
        }
        var ids=recovery.Where(e=>e.id==41 || e.id==6008).Select(e=>e.id.ToString()).Distinct().ToArray();
        if(ids.Length>0)b.AppendLine("Windows 中断事件："+string.Join("、",ids)+"。");
        var bug=recovery.FirstOrDefault(e=>e.code!=0);
        if(bug!=null)b.AppendLine("Windows 蓝屏停止码 0x"+bug.code.ToString("X")+"。");
        if(recovery.Any(e=>e.id==86))b.AppendLine("Windows 记录了临界温度关机事件。");
        if(bug==null && !recovery.Any(e=>e.id==86))b.AppendLine("Windows 确认异常中断，当前证据无法判定供电、过热或驱动故障。");
        return b.ToString().TrimEnd();
    }
    internal static string WheaDevice(Fact e){
        if(e.fields==null)return null;
        var parts=new List<string>();
        foreach(var field in new[]{"PrimaryDeviceName","Segment","Bus","Device","Function"}){
            string value;
            if(!e.fields.TryGetValue(field,out value) || string.IsNullOrWhiteSpace(value) || value.Length>256 || value.Contains("\n") || value.Contains("\r"))return null;
            parts.Add(value.Trim());
        }
        return string.Join("/",parts);
    }
    internal static string Report(List<Fact> recovery,List<Fact> history,List<Sample> samples,int damaged,DateTime boot,DateTime? prior=null){
        var b=new StringBuilder();
        b.AppendLine("WhereError  ·  异常重启分析").AppendLine("本次启动（本地时间） "+Stamp(boot)).AppendLine();
        string warning;
        var interruption=ResolveTime(recovery,samples,boot,prior,out warning);
        b.AppendLine(SceneSummary(recovery,samples,interruption,warning));
        b.AppendLine("发现异常的启动时间："+Stamp(boot)+"。");
        var nearby=history.Where(e=>interruption.HasValue && e.time<=interruption.Value &&
            interruption.Value-e.time<=TimeSpan.FromMinutes(5) && (!prior.HasValue || e.time>=prior.Value)).OrderByDescending(e=>e.time).ToList();
        b.AppendLine(FaultContext.Interruption(recovery,history,samples,interruption,boot));
        var display=nearby.FirstOrDefault(e=>e.provider=="Display" && e.id==4101);
        if(display!=null)b.AppendLine("有迹象：估计中断前 "+Seconds(interruption.Value-display.time)+" 秒显示驱动超时并恢复（4101），无法仅凭恢复事件确认原因。");
        var whea=nearby.Where(e=>e.provider=="Microsoft-Windows-WHEA-Logger").ToList();
        if(whea.Count>0){
            b.AppendLine("硬件线索：存在 WHEA 硬件记录，最近一次在估计中断前 "+Seconds(interruption.Value-whea[0].time)+" 秒。请核对事件设备和严重程度。");
            foreach(string id in whea.Select(WheaDevice).Where(x=>x!=null).Distinct())b.AppendLine("同期 WHEA 设备　"+id);
        }
        int background=history.Count-nearby.Count;
        if(background>0)b.AppendLine("背景记录 "+background+" 条（含显示驱动恢复或硬件事件），无法确认发生在中断前五分钟，不参与归因。");
        if(display!=null)b.AppendLine("建议核对故障前后的显卡驱动版本和蓝屏停止码，观察相同场景是否复现。");
        else if(whea.Count==0 && !recovery.Any(e=>e.code!=0 || e.id==86))b.AppendLine("建议核对当时是否停电或长按电源键，并检查系统是否留下转储。");
        b.AppendLine();
        var bug=recovery.FirstOrDefault(e=>e.code!=0);
        if(bug!=null){
            b.AppendLine("已确认：Windows 报告蓝屏，停止码 0x"+bug.code.ToString("X")+(bug.code==0x116?"（显卡超时恢复失败）。驱动、显卡和其他诱因仍需区分。":"。"));
            b.AppendLine(IncidentDetails.Dumps(recovery,boot));
        }else if(!recovery.Any(e=>e.id==86)){
            b.AppendLine("已确认：Windows 报告上次异常中断。具体原因未定。");
            b.AppendLine("下一步：检查 Windows 转储配置，并核对故障时是否停电、长按电源键或死机。");
        }
        if(recovery.Any(e=>e.id==86))b.AppendLine("已确认：Kernel-Power 报告了临界温度关机事件。检查对应热区和散热。");
        b.AppendLine().AppendLine("最后一段采样（相对于最后有效读数）");
        if(samples.Count==0)b.AppendLine("没有可归入上次启动的有效采样。");
        else{
            long last=samples.Max(s=>s.utc);
            var recent=samples.Where(s=>s.utc>=last-TimeSpan.TicksPerMinute*5).OrderBy(s=>s.utc).ToList();
            b.AppendLine("最后有效采样 "+Stamp(new DateTime(last,DateTimeKind.Utc))+"；关机瞬间可能晚于此读数。");
            b.AppendLine("最近五分钟样本数 "+recent.Count+"，采样间隔超过 8 秒的缺口 "+recent.Zip(recent.Skip(1),(a,c)=>c.utc-a.utc).Count(g=>g>8*TimeSpan.TicksPerSecond));
            var timelineEnd=interruption??new DateTime(last,DateTimeKind.Utc);
            if(!interruption.HasValue)b.AppendLine("准确中断时刻未知，时间线截至末次有效采样。");
            b.AppendLine(IncidentDetails.Timeline(recent,nearby,timelineEnd.AddMinutes(-5),timelineEnd));
            var keys=recent.SelectMany(s=>s.metrics.Keys).Distinct().OrderBy(k=>k).ToList();
            if(!keys.Any(k=>k.EndsWith("temperature C")||k.EndsWith(" Temperature")))b.AppendLine("温度不可用，无法评价过热。");
            Func<bool,string> latestTemp=cpu=>recent.Select(s=>Metrics.Temperature(s.metrics,cpu)).LastOrDefault(v=>v!="暂无读数")??"暂无读数";
            b.AppendLine("CPU 温度（最后可用） "+latestTemp(true)+"；GPU 温度（最后可用） "+latestTemp(false));
            foreach(var section in keys.GroupBy(SensorIndex.Category).OrderBy(g=>Array.IndexOf(SensorIndex.Categories,g.Key))){
                b.AppendLine().AppendLine("【"+section.Key+" · "+section.Count()+" 项】");
                foreach(var key in section){
                    var readings=recent.Where(s=>s.metrics.ContainsKey(key)).ToList();
                    var end=readings.Last();
                    string peaks=string.Join(" / ",new[]{10,60,300}.Select(seconds=>{
                        var v=readings.Where(s=>s.utc>=last-seconds*TimeSpan.TicksPerSecond).ToList();
                        return v.Count==0?"—":Metrics.Display(key,v.Max(s=>s.metrics[key]));
                    }));
                    b.AppendLine(SensorLabels.Name(key)+"  末值 "+Metrics.Display(key,end.metrics[key])+" @ "+(key.Contains(" | ") && (end.sensorUtc<=0 || end.sensorUtc>end.utc)?"采集时间未知":Stamp(new DateTime(key.Contains(" | ")?end.sensorUtc:end.utc,DateTimeKind.Utc)))+"  峰值（10/60/300秒） "+peaks);
                    if(key.EndsWith("thermal limit")&&readings.Any(s=>s.metrics[key]==1))b.AppendLine("  已观察到该 GPU 的热限制标志。它与关机的因果关系未确定。");
                }
            }
        }
        if(damaged>0)b.AppendLine("已跳过损坏记录 "+damaged);
        b.AppendLine().AppendLine("Windows 系统事件（本地时间、来源、事件 ID、记录号及原始字段）");
        foreach(var e in history.Concat(recovery).OrderBy(x=>x.time))
            b.AppendLine(Stamp(e.time)+"  "+e.provider+"  ID "+e.id+"  #"+e.record+"  "+e.detail);
        return b.ToString();
    }
    internal static void Run(string root,DateTime boot){
        var recovery=Events(boot,boot.AddMinutes(15),Recovery,100);
        if(recovery.Count==0){Console.WriteLine("未发现本次启动对应的异常重启记录。");return;}
        var starts=Events(boot.AddYears(-1),boot.AddSeconds(-5),"Provider[@Name='Microsoft-Windows-Kernel-General'] and EventID=12",1);
        var ending=new List<Fact>();
        if(starts.Count>0){
            var previous=starts[0].bootTime??starts[0].time;
            // Only consider a completed shutdown at the end of the same session.
            var last=Events(previous,boot.AddTicks(-1),"EventRecordID > 0",1).FirstOrDefault();
            if(last!=null)ending=Events(last.time.AddMinutes(-15)>previous?last.time.AddMinutes(-15):previous,last.time.AddMilliseconds(1),
                "(Provider[@Name='User32'] and EventID=1074) or (Provider[@Name='EventLog'] and EventID=6006)",10);
        }
        if(Unexpected(recovery,ending))SaveIncident(root,boot,recovery,starts);
    }
    internal static void SaveIncident(string root,DateTime boot,List<Fact> recovery,List<Fact> starts,List<Fact> recordedHistory=null){
        string dir=null, sessions=Path.Combine(root,"sessions");
        DateTime prior=starts.Count==0?boot:(starts[0].bootTime??starts[0].time);
        if(starts.Count>0 && Directory.Exists(sessions))
            dir=Directory.GetDirectories(sessions).FirstOrDefault(d=>{
                DateTime t;return DateTime.TryParseExact(Path.GetFileName(d),"yyyyMMddTHHmmss",CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out t)&&Math.Abs((t-prior).TotalSeconds)<(starts[0].bootTime.HasValue?2:5) && t<boot.AddSeconds(-5);
            });
        var samples=new List<Sample>();int damaged=0;
        if(dir!=null){
            long newest=0;
            foreach(var file in Directory.GetFiles(dir,"*.log").OrderByDescending(f=>f)){
                foreach(var line in File.ReadLines(file)){
                    var s=Recorder.Decode(line);if(s==null){damaged++;continue;}
                    if(newest==0 || s.utc>=newest-5*TimeSpan.TicksPerMinute)samples.Add(s);
                    newest=Math.Max(newest,s.utc);
                }
                if(samples.Count>0 && newest-samples.Min(s=>s.utc)>=5*TimeSpan.TicksPerMinute)break;
            }
        }
        var driverNotes=new List<string>();
        var history=recordedHistory??(starts.Count==0?new List<Fact>():Events(prior,boot.AddSeconds(-3),"Provider[@Name='Microsoft-Windows-WHEA-Logger'] or (Provider[@Name='Display'] and EventID=4101)",100));
        if(recordedHistory==null && starts.Count>0){
            string reason;var end=ResolveTime(recovery,samples,boot,prior,out reason);
            if(end.HasValue)try{
                DateTime from=end.Value.AddMinutes(-5);if(from<prior)from=prior;
                try{
                    var related=Events(from,end.Value,SystemReview.Drivers+" or "+FaultContext.PowerFilter,64);
                    related.AddRange(Events(from,end.Value,"Provider[@Name='Windows Error Reporting'] and EventID=1001",64,"Application"));
                    driverNotes.AddRange(SystemReview.Nearby(end.Value,related));
                }catch(Exception){driverNotes.Add("驱动与电源事件读取不完整。");}
                history.AddRange(Events(from,end.Value,FaultContext.StorageFilter+" or (Provider[@Name='Microsoft-Windows-Resource-Exhaustion-Detector'] and EventID=2004)",100));
                history.AddRange(Events(from,end.Value,"Provider[@Name='Application Hang'] and EventID=1002",30,"Application"));
            }catch(EventLogException){}catch(UnauthorizedAccessException){}
        }
        if(recordedHistory==null && recovery.Any(e=>e.code!=0)){
            try{
                var appWer=Events(boot,boot.AddMinutes(15),"Provider[@Name='Windows Error Reporting'] and EventID=1001",100,"Application");
                foreach(var e in recovery.Where(e=>e.fields!=null && e.provider=="Microsoft-Windows-WER-SystemErrorReporting")){
                    string driver=IncidentDetails.DriverClue(e,appWer);
                    if(driver!=null)e.fields["MatchedDriver"]=driver;
                }
            }catch(EventLogException){}catch(UnauthorizedAccessException){}
        }
        string reports=Directory.CreateDirectory(Path.Combine(root,"reports")).FullName;
        string path=Path.Combine(reports,RunReports.FileStamp(boot)+"_启动时发现上次异常中断_整机诊断报告_"+Recorder.BootKey(boot)+".txt");
        var body=new StringBuilder(Report(recovery,history,samples,damaged,boot,starts.Count==0?(DateTime?)null:prior));
        if(starts.Count>0 && history.Any(e=>e.provider=="Microsoft-Windows-WHEA-Logger" && WheaDevice(e)!=null)){
            string reason;var end=ResolveTime(recovery,samples,boot,prior,out reason);
            if(end.HasValue)try{body.Append(FaultContext.Baseline(Tracking.Rounds(root),history,prior,end.Value));}
            catch(IOException){body.AppendLine("历史窗口读取失败。");}catch(UnauthorizedAccessException){body.AppendLine("历史窗口不可读。");}
        }
        foreach(var e in recovery.Where(x=>x.id==41))body.AppendLine().AppendLine(SystemReview.Describe(e));
        if(driverNotes.Count>0)body.AppendLine().AppendLine("估计中断前 90 秒 · 仅作关联").AppendLine(string.Join("\r\n",driverNotes));
        body.AppendLine().AppendLine(CompareReboots(reports,path,body.ToString()));
        if(dir!=null){
            string checkpoint=Path.Combine(dir,RunReports.Checkpoint);
            if(File.Exists(checkpoint))body.AppendLine().AppendLine("—— 上次运行报告快照 ——").AppendLine(RunReports.Read(checkpoint));
            var savedBoot=DateTime.ParseExact(Path.GetFileName(dir),"yyyyMMddTHHmmss",CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal);
            if(recordedHistory==null){
                try{RunReports.RecoverTail(root,savedBoot,boot);}
                catch(EventLogException){body.AppendLine("上次应用程序日志未能补查。");}
                catch(UnauthorizedAccessException){body.AppendLine("上次应用程序日志读取权限不足。");}
            }
            string apps=Path.Combine(reports,RunReports.AppFolder,Path.GetFileName(dir));
            if(Directory.Exists(apps)){
                body.AppendLine().AppendLine("上次会话软件事件索引（含关机前补查）");
                foreach(var f in Directory.GetFiles(apps,"*.txt").OrderBy(f=>f)){
                    string summary=ReportFiles.Summary(f);if(summary!=null)body.AppendLine(summary);
                }
            }
        }
        ReportFiles.Publish(root,path,body.ToString());
        Console.WriteLine(path);
    }
    internal static string CompareReboots(string dir,string current,string raw){
        var text=new StringBuilder("近期异常重启对比（按发现异常的启动时间）");
        var earlier=Directory.GetFiles(dir,"*_整机诊断报告_*.txt").Where(p=>string.CompareOrdinal(Path.GetFileName(p),Path.GetFileName(current))<0)
            .OrderByDescending(p=>Path.GetFileName(p),StringComparer.Ordinal).Take(3);
        var signals=new List<string>();int total=0;
        foreach(string file in new[]{current}.Concat(earlier)){
            string content;
            try{content=file==current?raw:RunReports.Read(file);}catch(IOException){continue;}
            content=content.Split(new[]{"近期异常重启对比","—— 上次运行报告快照"},StringSplitOptions.None)[0];
            var lines=content.Split('\n').Select(l=>l.Trim()).ToArray();
            var code=System.Text.RegularExpressions.Regex.Match(content,@"已确认：Windows 报告蓝屏，停止码 (0x[A-Fa-f0-9]+)");
            var clues=new List<string>();
            if(code.Success)clues.Add("蓝屏 "+code.Groups[1].Value);
            if(lines.Any(l=>l.StartsWith("已确认：Kernel-Power")))clues.Add("临界温度关机");
            if(lines.Any(l=>l.StartsWith("硬件线索：存在 WHEA")))clues.Add("WHEA");
            // PCI location and model alone cannot establish hardware identity across boots.
            foreach(var location in lines.Where(l=>l.StartsWith("同期 WHEA 设备　")).Distinct())
                signals.Add("WHEA 位置相同（不能确认同一硬件）　"+location.Substring("同期 WHEA 设备　".Length));
            if(lines.Any(l=>l.StartsWith("有迹象：估计中断前")))clues.Add("显示驱动超时");
            signals.AddRange(clues.Where(c=>c!="WHEA"));total++;
            text.AppendLine().Append(file==current?"本次　":"之前　").Append(Path.GetFileName(file).Substring(0,19).Replace('_',' ')).Append("　")
                .Append(clues.Count==0?"原因未定":string.Join(" / ",clues)).Append("　")
                .Append(lines.FirstOrDefault(l=>l.StartsWith("CPU 温度（最后可用）"))??"末次温度不可用");
        }
        if(total==1)text.AppendLine().Append("尚无更早的异常重启报告可对照。");
        foreach(var same in signals.GroupBy(c=>c).Where(g=>g.Count()>1))
            text.AppendLine().Append("重复线索　").Append(same.Key).Append(" 出现在 ").Append(total).Append(" 次中的 ").Append(same.Count()).Append(" 次。");
        return text.ToString();
    }
    internal static void Schedule(string root,DateTime boot){
        new Thread(delegate(){
            foreach(int delay in new[]{0,30,120,750}){
                if(Recorder.Shutdown.WaitOne(delay*1000))return;
                try{
                    Run(root,boot);
                    File.Delete(Path.Combine(root,"analysis-error.txt"));
                    var sessions=Path.Combine(root,"sessions");
                    foreach(var old in Directory.GetDirectories(sessions).Where(x=>System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(x),@"^\d{8}T\d{6}$")).OrderByDescending(x=>x).Skip(3)){
                        foreach(var f in Directory.GetFiles(old,"*.log"))File.Delete(f);
                        File.Delete(Path.Combine(old,RunReports.Checkpoint));
                        if(!Directory.EnumerateFileSystemEntries(old).Any())Directory.Delete(old);
                    }
                }catch(Exception e){File.WriteAllText(Path.Combine(root,"analysis-error.txt"),DateTime.Now+" "+e.Message);}
            }
        }){IsBackground=true,Name="Boot analysis"}.Start();
    }
}


