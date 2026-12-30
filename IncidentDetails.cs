using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;

internal static class IncidentDetails {
    internal static DateTime? Event6008Time(string hex){
        if(hex==null || hex.Length<64)return null;
        try{
            var bytes=Enumerable.Range(0,16).Select(i=>Convert.ToByte(hex.Substring(32+i*2,2),16)).ToArray();
            Func<int,int> word=i=>BitConverter.ToUInt16(bytes,i*2);
            return new DateTime(word(0),word(1),word(3),word(4),word(5),word(6),word(7),DateTimeKind.Utc);
        }catch(FormatException){return null;}catch(ArgumentOutOfRangeException){return null;}
    }
    internal static string Timeline(IEnumerable<Sample> samples,IEnumerable<Fact> events,DateTime start,DateTime end){
        var rows=new List<KeyValuePair<DateTime,string>>();
        foreach(var sample in samples.Where(s=>s.utc>=start.Ticks && s.utc<=end.Ticks)){
            var values=sample.metrics;
            var row=new StringBuilder();
            foreach(bool cpu in new[]{true,false}){
                string label=cpu?"CPU ":"　GPU ";
                string key=Metrics.TemperatureKey(values,cpu);
                if(key==null){row.Append(label+"暂无读数");continue;}
                string temp=values[key].ToString("0.#")+" °C";
                if(!key.Contains(" | ") || sample.sensorUtc==sample.utc){row.Append(label+temp);continue;}
                if(sample.sensorUtc<=0 || sample.sensorUtc>sample.utc){row.Append(label+"采集时间未知");continue;}
                row.Append(label+"见传感器采样");
                if(sample.sensorUtc>=start.Ticks)
                    rows.Add(new KeyValuePair<DateTime,string>(new DateTime(sample.sensorUtc,DateTimeKind.Utc),"传感器采样 "+label.Trim()+" "+temp));
            }
            foreach(var p in values.Where(p=>p.Key=="CPU DPC %" || p.Key=="CPU ISR %" || p.Key=="Memory commit %" || p.Key=="CPU load %" || p.Key.EndsWith("load %") && p.Key.StartsWith("GPU") ||
                p.Key.EndsWith("thermal limit") || p.Key.EndsWith("power W") ||
                p.Key.EndsWith("CPU Package Power") || p.Key.EndsWith("GPU Package Power") || p.Key.EndsWith("GPU Core Load")))
                row.Append("　").Append(SensorLabels.Name(p.Key)).Append(" ").Append(Metrics.Display(p.Key,p.Value));
            rows.Add(new KeyValuePair<DateTime,string>(new DateTime(sample.utc,DateTimeKind.Utc),row.ToString()));
        }
        foreach(var e in events.Where(e=>e.time>=start && e.time<=end))
            rows.Add(new KeyValuePair<DateTime,string>(e.time,e.provider+" / "+e.id+"　"+e.detail));
        var b=new StringBuilder("故障时间线（本地时间）").AppendLine();
        if(rows.Count==0)b.AppendLine("这段时间没有可用记录。");
        foreach(var row in rows.OrderBy(r=>r.Key))b.AppendLine(RunReports.Stamp(row.Key)+"  "+row.Value);
        return b.ToString();
    }
    internal static string DriverClue(Fact system,IEnumerable<Fact> application){
        string value;Guid id;
        if(!system.fields.TryGetValue("param3",out value) || !Guid.TryParse(value,out id) || id==Guid.Empty)return null;
        foreach(var e in application.Where(e=>e.fields!=null)){
            Guid other;string bucket;
            if(!e.fields.TryGetValue("EventName",out value) || value!="BlueScreen" ||
                !e.fields.TryGetValue("ReportId",out value) || !Guid.TryParse(value,out other) || other!=id ||
                !e.fields.TryGetValue("Bucket",out bucket))continue;
            var match=System.Text.RegularExpressions.Regex.Match(bucket,@"(?i)(?:IMAGE_|MODULE_)([a-z0-9_.-]+\.sys)\b");
            if(match.Success)return match.Groups[1].Value;
        }
        return null;
    }
    internal static string Dumps(IEnumerable<Fact> events,DateTime boot){
        var b=new StringBuilder("蓝屏转储关联").AppendLine();
        bool found=false;
        foreach(var e in events.Where(e=>e.provider=="Microsoft-Windows-WER-SystemErrorReporting" && e.id==1001 && e.time>=boot && e.fields!=null)){
            string driver;
            if(e.fields.TryGetValue("MatchedDriver",out driver))b.AppendLine("同一 Windows 错误报告的故障分组提到 "+driver+"，可优先核对该驱动的调用栈。");
            string path;
            if(!e.fields.TryGetValue("param2",out path) || string.IsNullOrWhiteSpace(path))continue;
            found=true;
            b.AppendLine(RunReports.Stamp(e.time)+"　WER 1001 #"+e.record+"　停止码 0x"+e.code.ToString("X")+"　事件登记路径 "+path);
            // Only inspect local drive paths. Never open a share named by an event.
            if(!System.Text.RegularExpressions.Regex.IsMatch(path,@"^[A-Za-z]:\\") || !path.EndsWith(".dmp",StringComparison.OrdinalIgnoreCase))continue;
            try{
                var f=new FileInfo(path);
                if(!f.Exists){b.AppendLine("文件已移除或当前服务无法读取。");continue;}
                b.AppendLine("当前文件 "+f.Length+" 字节，修改于 "+RunReports.Stamp(f.LastWriteTimeUtc)+"。同名转储可能被后续蓝屏覆盖。");
            }catch(IOException){b.AppendLine("文件信息不可用。");}catch(UnauthorizedAccessException){b.AppendLine("文件访问受限。");}
        }
        if(!found){
            b.AppendLine("本次启动的 Windows 错误报告中未找到转储路径。");
            DateTime near=events.Where(e=>e.id==6008 && e.interruption.HasValue && e.interruption<=boot)
                .Select(e=>e.interruption.Value).DefaultIfEmpty(boot).Max();
            string windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string mini=Path.Combine(windows,"Minidump");
            try{
                var paths=new List<string>{Path.Combine(windows,"MEMORY.DMP")};
                if(Directory.Exists(mini))paths.AddRange(Directory.GetFiles(mini,"*.dmp"));
                var candidates=paths.Select(path=>new FileInfo(path)).Where(f=>f.Exists &&
                    Math.Abs((f.LastWriteTimeUtc-near).TotalMinutes)<=5).OrderBy(f=>Math.Abs((f.LastWriteTimeUtc-near).Ticks)).Take(5);
                foreach(var f in candidates)b.AppendLine("时间接近的候选文件（待核对） "+f.FullName+"　修改于 "+RunReports.Stamp(f.LastWriteTimeUtc));
            }catch(IOException){b.AppendLine("默认转储目录读取失败。");}catch(UnauthorizedAccessException){b.AppendLine("默认转储目录访问受限。");}
        }
        b.AppendLine("停止码和事件时间可用于匹配转储。具体驱动需结合转储调用栈判断。");
        return b.ToString();
    }
}
