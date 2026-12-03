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
    public string provider,detail;
    public int id;
    public long code;
    public DateTime time;
    public DateTime? bootTime;
    public long? record;
}
internal static class Analysis {
    static string Stamp(DateTime utc){return utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");}
    static List<Fact> Events(DateTime from,DateTime to,string filter,int limit){
        Func<DateTime,string> iso=t=>t.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ",CultureInfo.InvariantCulture);
        string query="*[System[TimeCreated[@SystemTime >= '"+iso(from)+"' and @SystemTime <= '"+iso(to)+"'] and ("+filter+")]]";
        var q=new EventLogQuery("System",PathType.LogName,query){ReverseDirection=true};
        var result=new List<Fact>();
        using(var reader=new EventLogReader(q)){
            for(int i=0;i<limit;i++)using(var ev=reader.ReadEvent()){
                if(ev==null)break;
                var fields=XDocument.Parse(ev.ToXml()).Descendants().Where(x=>x.Name.LocalName=="Data").ToList();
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
                result.Add(new Fact{bootTime=kernelStart,provider=ev.ProviderName,id=ev.Id,time=ev.TimeCreated.Value.ToUniversalTime(),record=ev.RecordId,code=number,detail=detail});
            }
        }
        return result;
    }
    const string Recovery="(Provider[@Name='Microsoft-Windows-Kernel-Power'] and (EventID=41 or EventID=86)) or (Provider[@Name='EventLog'] and EventID=6008) or (Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001)";
    internal static string Report(List<Fact> recovery,List<Fact> history,List<Sample> samples,int damaged,DateTime boot){
        var b=new StringBuilder();
        b.AppendLine("WhereError  ·  异常重启分析").AppendLine("本次启动（本地时间） "+Stamp(boot)).AppendLine();
        var bug=recovery.FirstOrDefault(e=>e.code!=0);
        if(bug!=null){
            b.AppendLine("已确认：Windows 报告蓝屏，停止码 0x"+bug.code.ToString("X")+(bug.code==0x116?"（显卡超时恢复失败）。驱动、显卡和其他诱因仍需区分。":"。"));
            b.AppendLine("下一步：使用本次 Windows 错误报告记录的转储路径进一步分析。");
        }else if(!recovery.Any(e=>e.id==86)){
            b.AppendLine("已确认：Windows 报告上次异常中断。具体原因未定。");
            b.AppendLine("下一步：检查 Windows 转储配置，并核对故障时是否停电、长按电源键或死机。");
        }
        if(recovery.Any(e=>e.id==86))b.AppendLine("已确认：Kernel-Power 报告了临界温度关机事件。检查对应热区和散热。");
        if(history.Any(e=>e.provider=="Display"))b.AppendLine("有迹象：上次会话记录过显示驱动超时并恢复。查看其与最后采样的时间关系。");
        if(history.Any(e=>e.provider=="Microsoft-Windows-WHEA-Logger"))b.AppendLine("硬件线索：存在 WHEA 硬件记录。请按事件记录号核对严重程度和涉及的设备。");
        b.AppendLine().AppendLine("最后一段采样（相对于最后有效读数）");
        if(samples.Count==0)b.AppendLine("没有可归入上次启动的有效采样。");
        else{
            long last=samples.Max(s=>s.utc);
            var recent=samples.Where(s=>s.utc>=last-TimeSpan.TicksPerMinute*5).OrderBy(s=>s.utc).ToList();
            b.AppendLine("最后有效采样 "+Stamp(new DateTime(last,DateTimeKind.Utc))+"；关机瞬间可能晚于此读数。");
            b.AppendLine("最近五分钟样本数 "+recent.Count+"，采样间隔超过 8 秒的缺口 "+recent.Zip(recent.Skip(1),(a,c)=>c.utc-a.utc).Count(g=>g>8*TimeSpan.TicksPerSecond));
            var keys=recent.SelectMany(s=>s.metrics.Keys).Distinct().OrderBy(k=>k).ToList();
            if(!keys.Any(k=>k.EndsWith("temperature C")||k.EndsWith(" Temperature")))b.AppendLine("温度不可用，无法评价过热。");
            var latestValues=recent.SelectMany(s=>s.metrics).GroupBy(p=>p.Key).ToDictionary(g=>g.Key,g=>g.Last().Value);
            b.AppendLine("CPU 温度（最后可用） "+Metrics.Temperature(latestValues,true)+"；GPU 温度（最后可用） "+Metrics.Temperature(latestValues,false));
            foreach(var key in keys){
                var readings=recent.Where(s=>s.metrics.ContainsKey(key)).ToList();
                var end=readings.Last();
                string peaks=string.Join(" / ",new[]{10,60,300}.Select(seconds=>{
                    var v=readings.Where(s=>s.utc>=last-seconds*TimeSpan.TicksPerSecond).ToList();
                    return v.Count==0?"—":v.Max(s=>s.metrics[key]).ToString("0.##");
                }));
                b.AppendLine(key+"  末值 "+end.metrics[key].ToString("0.##")+" "+Metrics.Unit(key)+" @ "+Stamp(new DateTime(key.Contains(" | ") && end.sensorUtc>0 ? end.sensorUtc : end.utc,DateTimeKind.Utc))+"  峰值（10/60/300秒） "+peaks);
                if(key.EndsWith("thermal limit")&&readings.Any(s=>s.metrics[key]==1))b.AppendLine("  已观察到该 GPU 的热限制标志。它与关机的因果关系未确定。");
            }
        }
        if(damaged>0)b.AppendLine("已跳过损坏记录 "+damaged);
        b.AppendLine().AppendLine("Windows 系统事件（本地时间、来源、事件 ID、记录号及原始字段）");
        foreach(var e in history.Concat(recovery).OrderBy(x=>x.time))
            b.AppendLine(Stamp(e.time)+"  "+e.provider+"  ID "+e.id+"  #"+e.record+"  "+e.detail);
        return b.ToString();
    }
    internal static void Run(string root,DateTime boot){
        var recovery=Events(boot.AddSeconds(-3),boot.AddMinutes(15),Recovery,100);
        if(recovery.Count==0){Console.WriteLine("未发现本次启动对应的异常重启记录。");return;}
        var starts=Events(boot.AddYears(-1),boot.AddSeconds(-5),"Provider[@Name='Microsoft-Windows-Kernel-General'] and EventID=12",1);
        SaveIncident(root,boot,recovery,starts);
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
        var history=recordedHistory??(starts.Count==0?new List<Fact>():Events(prior,boot.AddSeconds(-3),"Provider[@Name='Microsoft-Windows-WHEA-Logger'] or (Provider[@Name='Display'] and EventID=4101)",100));
        string reports=Directory.CreateDirectory(Path.Combine(root,"reports")).FullName;
        string path=Path.Combine(reports,Recorder.BootKey(boot)+".txt"), temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(temp,Report(recovery,history,samples,damaged,boot),new UTF8Encoding(true));
        if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
        Console.WriteLine(path);
    }
    internal static void Schedule(string root,DateTime boot){
        new Thread(delegate(){
            foreach(int delay in new[]{0,30,120,750}){
                Thread.Sleep(delay*1000);
                try{
                    Run(root,boot);
                    File.Delete(Path.Combine(root,"analysis-error.txt"));
                    var sessions=Path.Combine(root,"sessions");
                    foreach(var old in Directory.GetDirectories(sessions).Where(x=>System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(x),@"^\d{8}T\d{6}$")).OrderByDescending(x=>x).Skip(3)){
                        foreach(var f in Directory.GetFiles(old,"*.log"))File.Delete(f);
                        if(!Directory.EnumerateFileSystemEntries(old).Any())Directory.Delete(old);
                    }
                }catch(Exception e){File.WriteAllText(Path.Combine(root,"analysis-error.txt"),DateTime.Now+" "+e.Message);}
            }
        }){IsBackground=true,Name="Boot analysis"}.Start();
    }
}


