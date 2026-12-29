using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

// Presentation only. Logs and diagnosis rules continue to use stable sensor keys.
internal static class SensorLabels {
    static readonly Dictionary<string,string> Names=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
        {"Core","核心"},{"GPU Core","显卡核心"},{"GPU Core Voltage","显卡核心"},{"SoC","片上系统（SoC）"},{"GPU SoC","显卡片上系统（SoC）"},
        {"GPU VR SoC","显卡 SoC 供电模块"},{"GPU Memory","显存"},{"GPU Memory Controller","显存控制器"},
        {"GPU Package","显卡封装"},{"GPU Bus","显卡总线"},{"GPU Video Engine","视频引擎"},{"GPU Hot Spot","显卡热点"},
        {"GPU Memory Junction","显存结点"},{"GPU PCIe Rx","PCIe 接收"},{"GPU PCIe Tx","PCIe 发送"},
        {"Video Codec","视频编解码引擎"},{"Video Decode","视频解码引擎"},{"Video Encode","视频编码引擎"},
        {"Video JPEG","JPEG 图像处理引擎"},{"3D","3D 渲染引擎"},{"Compute","通用计算引擎"},{"Copy","数据复制引擎"},
        {"High Priority 3D","高优先级 3D 渲染引擎"},{"High Priority Compute","高优先级计算引擎"},
        {"Optical Flow Accelerator","光流加速引擎"},{"Overlay","画面叠加引擎"},{"Security","安全引擎"},{"Timer","计时引擎"},{"VR","虚拟现实引擎"},
        {"Core (Tctl/Tdie)","CPU 核心（Tctl/Tdie）"},{"CCDs Average (Tdie)","CCD 芯粒平均"},{"CCDs Max (Tdie)","CCD 芯粒最高"},
        {"Cores (Average Effective)","核心平均有效"},{"Cores (Average)","核心平均"},{"CPU Core Max","最高单核"},{"CPU Total","CPU 总"},
        {"Package","处理器封装"},{"Bus Speed","总线"},{"Memory","内存"},{"Fan","风扇"},{"Pump","水泵"},
        {"Composite Temperature","综合"},{"Warning Temperature","警告阈值"},{"Critical Temperature","临界阈值"},
        {"Voltage","电压"},{"Temperature","温度"},{"Network Utilization","网络带宽"},
        {"Total Activity","磁盘总活动"},{"Read Activity","磁盘读取活动"},{"Write Activity","磁盘写入活动"},
        {"Charge/Discharge Rate","充放电"},{"Charge/Discharge Current","充放电"}
    };
    // These names already describe the quantity; do not append the upstream type again.
    static readonly Dictionary<string,string> Complete=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
        {"Fullscreen FPS","全屏帧率"},{"Memory Available","可用内存"},{"Memory Used","已用内存"},
        {"GPU Memory Free","空闲显存"},{"GPU Memory Total","显存总容量"},{"GPU Memory Used","已用显存"},
        {"Dedicated Memory Free","空闲专用显存"},{"Dedicated Memory Total","专用显存总容量"},{"Dedicated Memory Used","已用专用显存"},
        {"Shared Memory Free","空闲共享显存"},{"Shared Memory Total","共享显存总容量"},{"Shared Memory Used","已用共享显存"},
        {"Read Rate","磁盘读取速度"},{"Write Rate","磁盘写入速度"},{"Data Read","累计读取量"},{"Data Written","累计写入量"},
        {"Download Speed","下载速度"},{"Upload Speed","上传速度"},{"Data Downloaded","累计下载量"},{"Data Uploaded","累计上传量"},
        {"Free Space","磁盘可用空间"},{"Total Space","磁盘总容量"},{"Used Space","磁盘空间使用率"},
        {"Power On Count","累计通电次数"},{"Power On Hours","累计通电时间"},{"Percentage Used","固态硬盘寿命已用比例"},
        {"Available Spare","可用备用空间比例"},{"Available Spare Threshold","备用空间警戒阈值"},{"Life","剩余寿命比例"},
        {"Charge Level","电池电量"},{"Degradation Level","电池损耗比例"},{"Designed Capacity","电池设计容量"},
        {"Fully-Charged Capacity","电池满充容量"},{"Remaining Capacity","电池剩余容量"},{"Capacity","容量"},
        {"Temperature Sensor Resolution","温度传感器分辨率"},{"Thermal Sensor Critical High Limit","临界温度上限"},
        {"Thermal Sensor Critical Low Limit","临界温度下限"},{"Thermal Sensor High Limit","温度上限"},{"Thermal Sensor Low Limit","温度下限"}
    };
    static readonly Dictionary<string,string> Types=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
        {"Clock","频率"},{"Temperature","温度"},{"Fan","转速"},{"Power","功耗"},{"Current","电流"},{"Voltage","电压"},
        {"Load","使用率"},{"Control","控制比例"},{"Factor","系数"},{"Level","水平"},{"Data","容量"},{"SmallData","容量"},
        {"Throughput","速率"},{"Frequency","频率"},{"Energy","能量"},{"Flow","流量"},{"Timing","时序"},{"TimeSpan","时长"}
    };
    static readonly Regex Numbered=new Regex(@"^(.+?)[ _](#?\d+)(?: (\(Effective\)|\(SMU\)|VID))?$",RegexOptions.CultureInvariant);
    static string Label(string name,string type){
        if(name.StartsWith("D3D ",StringComparison.OrdinalIgnoreCase))name=name.Substring(4);
        string label,suffix;
        if(Complete.TryGetValue(name,out label))return label;
        if(!Types.TryGetValue(type,out suffix))suffix=type;
        var m=Numbered.Match(name);
        string subject=m.Success?m.Groups[1].Value:name;
        if(subject=="CPU Core")label="CPU 核心";
        else if(subject=="DIMM")label="内存插槽";
        else if(subject.StartsWith("CCD") && subject.EndsWith(" (Tdie)"))label=subject.Replace(" (Tdie)"," 芯粒（Tdie）");
        else if(!Names.TryGetValue(subject,out label)){
            if(type=="Timing" && name.Contains(" ("))return "内存时序 "+name.Split(' ')[0];
            label=subject;
        }
        if(m.Success){
            label+=" "+m.Groups[2].Value;
            switch(m.Groups[3].Value){
                case "(Effective)":label+=" 有效";break;
                case "(SMU)":label+="（SMU）";break;
                case "VID":label+=" 请求";break;
            }
            if(type=="Factor" && subject=="Core")suffix="倍频";
            if(subject=="Temperature")return label;
        }
        return label.EndsWith(suffix,StringComparison.Ordinal)?label:label+(char.IsDigit(label[label.Length-1])?" ":"")+suffix;
    }
    internal static string Name(string key){
        string[] parts=key.Split(new[]{" | "},StringSplitOptions.None);
        if(parts.Length==3){
            int pos=parts[2].LastIndexOf(' ');
            if(pos>0){
                string name=parts[2].Substring(0,pos);
                if(name=="Memory" && parts[1].StartsWith("/gpu",StringComparison.OrdinalIgnoreCase))name="GPU Memory";
                return Label(name,parts[2].Substring(pos+1))+" · "+parts[0];
            }
        }
        switch(key){
            case "CPU load %":return "CPU 总使用率";
            case "Memory commit %":return "系统内存提交率";
            case "CPU DPC %":return "延迟过程调用占用";
            case "CPU ISR %":return "硬件中断占用";
            case "Memory load %":return "内存使用率";
            case "Memory available GiB":return "可用内存";
            case "Memory used GiB":return "已用内存";
        }
        var gpu=Regex.Match(key,@"^(GPU \d+) (.+)$");
        if(gpu.Success){
            string label;
            switch(gpu.Groups[2].Value){
                case "temperature C":label="显卡核心温度";break;
                case "clock MHz":label="显卡核心频率";break;
                case "power W":label="显卡功耗";break;
                case "load %":label="显卡核心使用率";break;
                case "thermal limit":label="显卡温度限制状态";break;
                default:return key;
            }
            return label+" · "+gpu.Groups[1].Value;
        }
        return key;
    }
}
