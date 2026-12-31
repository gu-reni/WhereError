using System;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics.Eventing.Reader;
using System.Linq;
using System.Text;

// No background polling. Facts are collected on an incident or on an explicit lookup.
internal static class FaultContext {
    internal const string StorageFilter="((Provider[@Name='disk'] or Provider[@Name='storahci'] or Provider[@Name='stornvme'] or Provider[@Name='storport'] or Provider[@Name='iaStorAC']) and (EventID=7 or EventID=51 or EventID=129 or EventID=153 or EventID=157))";
    internal const string PowerFilter="((Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=42) or (Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and EventID=1) or (Provider[@Name='User32'] and EventID=1074) or (Provider[@Name='EventLog'] and EventID=6006))";
    internal static bool Storage(Fact e){
        return (e.provider=="disk" || e.provider=="storahci" || e.provider=="stornvme" || e.provider=="storport" || e.provider=="iaStorAC") &&
            (e.id==7 || e.id==51 || e.id==129 || e.id==153 || e.id==157);
    }
    internal static string DiskKind(int id){
        return id==129?"存储请求超时或重置":id==153?"磁盘 I/O 重试":id==157?"磁盘意外移除":id==7?"设备报告坏块":"磁盘 I/O 异常";
    }
    internal static string Disk(IEnumerable<Fact> events,DateTime at){
        var items=events.Where(e=>Storage(e) && e.time<=at && e.time>=at.AddSeconds(-30)).OrderByDescending(e=>e.time).ToArray();
        if(items.Length==0)return "";
        var e0=items[0];
        return "存储线索　"+DiskKind(e0.id)+" #"+e0.id+"，前 30 秒 "+items.Length+" 次，最近距标线 "+
            (at-e0.time).TotalSeconds.ToString("0.###",CultureInfo.InvariantCulture)+" 秒。全机延迟不能定位游戏所在盘。"+
            "先核对设备和系统日志，再对照暂停下载后的读延迟；若同时有集中读页，分别复测。";
    }
    internal static string CheckDisk(DateTime at){
        try{return Disk(Analysis.Events(at.AddSeconds(-30),at,StorageFilter,64),at);}
        catch(EventLogException){}catch(UnauthorizedAccessException){}
        return "存储线索　系统日志不可用，存储重试情况未知。";
    }
    static string Field(Fact e,string key){
        string value;
        return e.fields!=null && e.fields.TryGetValue(key,out value) && value!=null?value.Trim():"";
    }
    internal static string Hardware(Fact e){
        string severity=Field(e,"ErrorSeverity");
        if(severity=="")severity=Field(e,"Severity");
        string level;
        switch(severity.ToLowerInvariant()){
            case "0":case "recoverable":case "wheaerrsevrecoverable":level="可恢复";break;
            case "1":case "fatal":case "wheaerrsevfatal":level="致命";break;
            case "2":case "corrected":case "wheaerrsevcorrected":level="已纠正";break;
            case "3":case "informational":case "wheaerrsevinformational":level="信息";break;
            default:level="未知";break;
        }
        string type=Field(e,"Component")+" "+Field(e,"ErrorType")+" "+Field(e,"SectionType");
        type=type.ToLowerInvariant();
        string kind=Field(e,"PrimaryDeviceName").StartsWith("PCI\\",StringComparison.OrdinalIgnoreCase) ||
            type.Contains("pci express") || type.Contains("pcie")?"PCIe 链路（可能是上游桥）":
            type.Contains("memory") || type.Contains("内存")?"内存子系统":
            type.Contains("cache") || type.Contains("缓存")?"处理器缓存":
            type.Contains("processor") || Field(e,"ApicId")!=""?"处理器相关":"设备类别未知";
        return kind+"，严重程度"+level+"，"+(Analysis.WheaDevice(e)==null?"设备身份不足":"有设备位置记录")+"。";
    }
    internal static string Baseline(IEnumerable<Tracking.Round> rounds,List<Fact> history,DateTime prior,DateTime at){
        var start=at.AddMinutes(-5);
        var smooth=rounds.Where(r=>r.at>=prior && r.at<start && !r.bad && !r.brief && r.ms>0 && r.mode!=Tracking.Legacy).ToArray();
        var b=new StringBuilder();
        foreach(var id in history.Where(e=>e.provider=="Microsoft-Windows-WHEA-Logger" && e.time>=start && e.time<=at)
            .Select(Analysis.WheaDevice).Where(s=>s!=null).Distinct()){
            var times=history.Where(e=>e.provider=="Microsoft-Windows-WHEA-Logger" && e.time<start && Analysis.WheaDevice(e)==id)
                .Select(e=>e.time).ToArray();
            int overlap=smooth.Count(r=>times.Any(t=>t<=r.at && t>=r.at.AddMilliseconds(-r.ms)));
            b.AppendLine("位置平稳期对照　"+id+"　"+(smooth.Length==0?"无可比窗口":overlap+"/"+smooth.Length+
                " 个较早的平稳帧窗口也记录该位置事件")+"。仅限已查系统日志，不代表整机健康。");
        }
        return b.ToString();
    }
    internal static string Interruption(List<Fact> recovery,List<Fact> history,List<Sample> samples,DateTime? end,DateTime boot){
        if(!end.HasValue)return "中断复盘　缺少可靠中断时间，不能按启动时间推断死机原因。";
        var at=end.Value;
        var b=new StringBuilder("中断复盘　");
        bool blue=recovery.Any(e=>e.code!=0),hot=recovery.Any(e=>e.id==86);
        b.AppendLine(blue?"有蓝屏记录，优先核对停止码及转储。":hot?"存在临界温度关机记录。":"未确认蓝屏或临界温度关机，无法区分卡死后强制重启、断电或未记录的系统崩溃。");
        var rows=history.Where(e=>e.time<=at && e.time>=at.AddMinutes(-5)).OrderBy(e=>e.time).ToArray();
        foreach(var e in rows.Take(30)){
            string kind=Storage(e)?DiskKind(e.id):e.provider=="Display" && e.id==4101?"显示驱动恢复":
                e.provider=="Microsoft-Windows-WHEA-Logger"?Hardware(e):
                e.provider=="Microsoft-Windows-Resource-Exhaustion-Detector"?"系统报告资源耗尽":
                e.provider=="Application Hang"?"应用无响应":null;
            if(kind!=null)b.AppendLine(RunReports.Stamp(e.time)+"　中断前 "+(at-e.time).TotalSeconds.ToString("0.#")+" 秒　"+kind);
        }
        foreach(var id in rows.Where(e=>e.provider=="Microsoft-Windows-WHEA-Logger").Select(Analysis.WheaDevice).Where(x=>x!=null).Distinct()){
            int prior=history.Count(e=>e.provider=="Microsoft-Windows-WHEA-Logger" && e.time<at.AddMinutes(-5) && Analysis.WheaDevice(e)==id);
            b.AppendLine("同一位置对照　中断前五分钟 "+rows.Count(e=>e.provider=="Microsoft-Windows-WHEA-Logger" && Analysis.WheaDevice(e)==id)+
                " 次，更早的已查记录 "+prior+" 次。更早时段未必流畅，不能仅凭重复认定损坏。");
        }
        var last=samples.Where(s=>s.utc<=at.Ticks).OrderByDescending(s=>s.utc).FirstOrDefault();
        if(last!=null){
            double gap=(at.Ticks-last.utc)/(double)TimeSpan.TicksPerSecond;
            b.AppendLine("末次系统样本　"+RunReports.Stamp(new DateTime(last.utc,DateTimeKind.Utc))+
                (gap>8?"　存在采样缺口，服务停止、休眠也可能导致记录中断。":"　接近中断时刻，不能说明最后几秒的状态。"));
        }
        b.AppendLine("估计中断　"+RunReports.Stamp(at)).Append("下次启动发现　"+RunReports.Stamp(boot));
        return b.ToString();
    }
}
