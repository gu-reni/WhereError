using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;

internal static class SystemReview {
    internal const string Drivers="(Provider[@Name='Display'] and EventID=4101) or (Provider[@Name='Microsoft-Windows-Kernel-PnP'] and (EventID=219 or EventID=411)) or (Provider[@Name='Service Control Manager'] and EventID=7026) or Provider[@Name='Microsoft-Windows-WHEA-Logger']";
    static string Value(Fact e,params string[] keys){
        string s;
        foreach(var k in keys)if(e.fields!=null && e.fields.TryGetValue(k,out s) && !string.IsNullOrWhiteSpace(s) && s.Length<=256 && !s.Any(char.IsControl))return s.Trim();
        return "";
    }
    internal static string Describe(Fact e){
        if(e.provider=="Microsoft-Windows-WHEA-Logger")return "WHEA　"+FaultContext.Hardware(e);
        if(FaultContext.Storage(e))return FaultContext.DiskKind(e.id)+"　"+e.provider+" 存储路径，需核对介质、连接与控制器。";
        if(e.provider=="Microsoft-Windows-Kernel-Power"){
            if(e.id==42)return "进入睡眠。";
            if(e.id==41){
                string state=Value(e,"SleepInProgress");
                return (e.code>0?Stop("0x"+e.code.ToString("X")):"上次未正常关机。事件 41 无法区分断电、强制关机和死机。")+
                    (state=="1" || state.Equals("true",StringComparison.OrdinalIgnoreCase)?" 中断时处于睡眠转换，核对唤醒和设备供电记录。":"");
            }
        }
        if(e.provider=="Microsoft-Windows-Power-Troubleshooter" && e.id==1)return "系统从睡眠恢复，核对恢复后是否出现设备启动错误。";
        if(e.provider=="Windows Error Reporting" && e.id==1001 && Value(e,"EventName")=="LiveKernelEvent"){
            string code=Value(e,"P1");
            var module=Regex.Match(Value(e,"Bucket"),@"(?i)(?:IMAGE_|MODULE_)([a-z0-9_.-]{1,80}\.sys)\b");
            string clue=module.Success?"　报告分组提到 "+module.Groups[1].Value+"，需用调用栈核对。":"";
            return "LiveKernelEvent "+code+((code=="141" || code=="117")?"　图形引擎或显示超时，核对显卡驱动、温度和供电。":"　内核实时报告，不能单独确认蓝屏。")+clue;
        }
        bool display=e.provider=="Display" && e.id==4101;
        bool pnp=e.provider=="Microsoft-Windows-Kernel-PnP" && (e.id==219 || e.id==411);
        bool loader=e.provider=="Service Control Manager" && e.id==7026;
        if(!display && !pnp && !loader)return "";
        string name=display?Value(e,"DriverName","0"):loader?Value(e,"param1","0"):Value(e,"FailureName","ServiceName","Service","DriverName");
        if(name.StartsWith("\\Driver\\",StringComparison.OrdinalIgnoreCase))name=name.Substring(8);
        if(!Regex.IsMatch(name,@"\A[\w.-]{1,80}\z"))name="模块未标明";
        string type=display?"显示驱动超时后恢复，可能伴随黑屏":loader?"启动驱动未加载":"设备驱动加载异常";
        if(pnp){
            var device=DeviceEvidence.Read(e);
            if(!string.IsNullOrEmpty(device.label))type+=" · "+device.label;
        }
        return type+"　"+name+"。对照版本变更并在相同负载下复测。";
    }
    internal static string Stop(string hex){
        uint code;
        if(string.IsNullOrEmpty(hex) || !hex.StartsWith("0x",StringComparison.OrdinalIgnoreCase) ||
            !uint.TryParse(hex.Substring(2),System.Globalization.NumberStyles.HexNumber,null,out code) || code==0)return "缺少可核对的停止码。";
        string tip;
        switch(code){
            case 0x116:tip="显示超时恢复失败，核对显卡驱动和温度。";break;
            case 0x124:tip="硬件错误报告，结合对应 WHEA 设备和严重程度核对。";break;
            case 0x9f:tip="电源状态转换超时，对照睡眠、唤醒和设备启动日志。";break;
            case 0x133:tip="看门狗检测到 DPC 或高优先级执行超时，需用转储核对调用栈。";break;
            case 0x7a:case 0x154:tip="优先检查存储路径、分页读取与介质错误。";break;
            case 0x1a:case 0x50:tip="检查内存稳定性和驱动访问记录。";break;
            default:tip="建议查看同次转储及故障前后的系统事件。";break;
        }
        return "停止码 0x"+code.ToString("X")+"　"+tip;
    }
    internal static IEnumerable<string> Nearby(DateTime at,IEnumerable<Fact> events){
        return events.Where(e=>Math.Abs((e.time-at).TotalSeconds)<=90).OrderBy(e=>Math.Abs((e.time-at).Ticks))
            .Select(e=>new{e,text=Describe(e)}).Where(x=>x.text!="").Take(12)
            .Select(x=>RunReports.Stamp(x.e.time)+"   "+x.e.provider+" / "+x.e.id+"   "+x.text);
    }
    internal static List<string> Read(DateTime at){
        var rows=new List<Fact>();var notes=new List<string>();
        Action<string,string> read=(channel,filter)=>{
            try{
                var events=Analysis.Events(at.AddSeconds(-90),at.AddSeconds(90),filter,65,channel);
                rows.AddRange(events.Take(64));if(events.Count>64)notes.Add(channel+" 日志仅核对最近 64 条。");
            }catch(Exception){notes.Add(channel+" 日志不可用。");}
        };
        read("System",Drivers+" or "+FaultContext.StorageFilter+" or "+FaultContext.PowerFilter+" or (Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41)");
        read("Application","Provider[@Name='Windows Error Reporting'] and EventID=1001");
        read(IncidentScene.Pnp,"EventID=411");
        var lines=Nearby(at,rows).ToList();
        if(lines.Count==0)lines.Add("前后 90 秒内没有可匹配的驱动、硬件或电源事件。");
        lines.AddRange(notes);return lines;
    }
    // Only consider local Windows minidumps. Event text is never used as a filename.
    internal static string Mini(string folder,DateTime at){
        try{
            if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)return null;
            return Directory.EnumerateFiles(folder,"*.dmp").Take(256).Select(p=>new FileInfo(p))
                .Where(f=>(f.Attributes&FileAttributes.ReparsePoint)==0 && f.Length>0 && f.Length<=128*1024*1024 &&
                    Math.Abs((f.LastWriteTimeUtc-at).TotalMinutes)<=5)
                .OrderBy(f=>Math.Abs((f.LastWriteTimeUtc-at).Ticks)).Select(f=>f.FullName).FirstOrDefault();
        }catch(Exception){return null;}
    }
}
