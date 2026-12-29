using System;
using System.Drawing;
using System.Windows.Forms;

internal static class MetricGuide {
    internal static string Explain(string key){
        string[] fields=key.Split(new[]{" | "},StringSplitOptions.None);
        string k=fields[fields.Length-1].ToLowerInvariant();
        if(k=="memory commit %")return "系统已经承诺分配的内存与提交上限的比例。物理内存和分页文件共同影响这一上限，接近上限时应用申请内存可能失败。";
        if(k=="cpu dpc %" || k=="cpu isr %")return "反映采样期间处理器用于驱动延迟过程调用或硬件中断的时间比例。可与卡顿时段对照，单次延迟和具体驱动还需专门追踪。";
        if(k.Contains("resolution"))return "表示传感器能分辨的最小变化。例如测温分辨率为 1 °C 时，连续样本可能显示相同温度，即使实际温度在小幅变化。";
        if(k.Contains("threshold") || k.Contains("critical temperature") || k.Contains("warning temperature") || k.Contains("limit") && k.EndsWith(" temperature"))return "这是设备固件提供的判定阈值。将同一设备、同一单位的实时读数与它对照，可以了解设备在什么条件下会报告警告或启动保护。";
        if(k.Contains("distance") && k.EndsWith(" temperature"))return "表示当前测点距离芯片温度上限还剩多少摄氏度。把余量和同一时刻的频率放在一起看，可以辨认温度逼近上限时是否伴随降频。";
        if(k.EndsWith("thermal limit"))return "记录显卡在采样时是否报告温度限制。它能把温度和性能联系起来：游戏掉帧时，如果温度限制标志与核心频率下降同时出现，就有了显卡受热约束的直接线索。";
        if(k.Contains("hot spot") || k.Contains("junction"))return "记录芯片热点或显存结点的局部温度。与核心温度对照，可以发现整卡平均读数掩盖的局部发热，也能看出卡顿前哪个测点最先升温。";
        if(k.Contains("temperature"))return "记录这个部件在采样时的温度。游戏启动、持续运行和退出时的温度曲线能展示热量积累与散去的过程；与功耗、风扇和频率同步观察，可以区分负载变化和散热限制。";
        if(k.EndsWith(" timing"))return "这是内存模块描述特定操作等待时间的时序参数，例如打开一行、访问列或完成刷新所需的时间。它用于比较内存配置和解释访问延迟，通常不会逐帧跟随游戏负载变化。";
        if(k.EndsWith(" factor") && k.StartsWith("core"))return "表示核心相对基准时钟的倍频。倍频与基准时钟相乘可估算核心频率，用于观察处理器何时进入加速或节能状态。";
        if(k.Contains("effective") && k.EndsWith(" clock"))return "有效频率把采样期间核心工作和休眠的时间都考虑在内。将它与核心时钟对照，可以看出核心是持续计算，还是只短暂加速后又进入空闲。";
        if(k.Contains("memory clock"))return "显存时钟描述显存芯片传输数据的节奏，纹理、渲染目标和计算数据都会经过显存。它与显存容量、控制器忙碌程度分别说明传得多快、装了多少和控制器有多忙。";
        if(k.Contains("soc clock"))return "SoC 时钟对应芯片中负责互连、控制器等功能的时钟域，具体范围依架构而定。它可以说明核心之外的数据通路如何随负载和电源策略切换工作状态。";
        if(k=="bus speed clock")return "总线基准时钟是生成其他工作频率的参考。将它与核心倍频配合，可以解释处理器展示的核心时钟是怎样得到的。";
        if(k.Contains("used space"))return "记录该卷已用容量占总容量的比例，反映游戏安装、更新或缓存写入留下了多少空间。它用于解释磁盘空间压力；磁盘正在忙于读写的程度由活动率描述。";
        if(k.Contains("network utilization"))return "表示网卡的传输负载相对于接口能力的占比。与实际收发速率和延迟一起看，可以区分流量增加与线路响应变慢这两种现象。";
        if(k.EndsWith(" clock") || k.EndsWith(" mhz") || k.EndsWith(" frequency"))return "表示这个部件的时钟节奏。核心时钟关系到执行计算的速度，显存时钟关系到显存传输。用同一测点的频率、负载与功耗对照，可以看到游戏切换场景时的加速和降频过程。";
        if(k.Contains("available spare"))return "表示固态硬盘还保留多少备用空间用于替换失效单元。与硬盘报告的备用空间警戒阈值配合，可判断设备是否已接近其设定的健康告警条件。";
        if(k.Contains("life level") || k.Contains("percentage used") || k.Contains("degradation"))return "这是固件对设备长期损耗的估算。剩余寿命、已用寿命和电池损耗分别描述不同方向的变化，适合与几周前的同一指标比较，用来了解设备老化。";
        if(k.Contains("capacity") && k.EndsWith(" energy"))return "表示电池的设计容量、当前满充容量或剩余能量。设计容量是出厂参考，满充容量反映目前能存多少电，剩余能量用于结合当前功耗估算续航。";
        if(k.Contains("charge/discharge"))return "表示电池正在以多大电流或功率充放电。将它与插电状态、剩余能量一起看，可以解释游戏过程中电量变化和适配器接入后的供电表现。";
        if(k.EndsWith(" fan"))return "表示风扇或泵的实测转速。温度开始上升后，把转速响应与温度曲线对齐，可以看出散热系统何时开始加速，以及转速变化后温度是否回落。";
        if(k.Contains("fps"))return "记录驱动可见的全屏帧率，用于了解画面更新速度。结合帧提交间隔可以区分整体帧率变化和短时长帧；驱动在部分窗口模式下可能没有读数。";
        if(k.StartsWith("d3d ") && k.EndsWith(" load")){
            string task=k.Contains("decode")?"把压缩视频解码成画面":k.Contains("encode")?"把画面压缩成视频，常见于录屏或直播":k.Contains("copy")?"在显存或系统内存之间复制资源":k.Contains("compute")?"执行通用并行计算":k.Contains("3d load")?"执行三维场景的渲染指令":"执行「"+SensorLabels.Name(key).Split('·')[0].Trim()+"」对应的图形任务";
            return "记录 GPU 对应引擎在采样期间用于"+task+"的忙碌程度。各引擎可以并行工作，这个读数能区分游戏渲染、视频处理和数据搬运分别占用了哪一部分 GPU。";
        }
        if(k.Contains("memory controller") && k.EndsWith(" load"))return "记录显存控制器处理数据访问时的忙碌程度。它描述显卡读写显存的活动，与显存已占用容量、GPU 核心计算负载分别对应不同资源。";
        if(k.Contains("memory") && (k.EndsWith(" load") || k.EndsWith("load %")))return "表示已占用内存或显存占可用总量的比例。结合容量读数，可以看出游戏加载资源、切换场景和退出后内存的分配与释放过程。";
        if(k.Contains("core max") && k.EndsWith(" load"))return "记录采样时最忙核心的使用率。与 CPU 总使用率对照，可以发现少数线程已经占满核心、但整颗处理器仍有大量空闲的情况。";
        if(k.EndsWith(" load") || k.EndsWith("load %"))return "描述该资源在采样期间的占用程度。CPU 总使用率汇总各逻辑核心，单核、GPU 或磁盘活动则只针对对应部件。与同一时间的帧间隔对照，可以定位卡顿时哪类资源变得繁忙。";
        if(k.Contains("power on") || k.Contains("data written") || k.Contains("data read") || k.Contains("data uploaded") || k.Contains("data downloaded"))return "记录设备累计的通电或数据传输历史。比较两次读数的差值，可以了解这段时间新增的工作量；单次累计值主要用于追踪长期使用情况。";
        if(k.Contains("upload") || k.Contains("download") || k.EndsWith(" throughput"))return "记录采样期间每秒传输的数据量，用于观察网卡、磁盘或 PCIe 链路何时在收发数据。把传输速率与延迟对齐，可以判断流量增长是否和卡顿出现在同一时段。";
        if(k.EndsWith(" power") || k.EndsWith("power w"))return "表示该测点对应部件此时消耗的功率。它可以说明负载变化带来的供电与散热需求，也能用来观察频率下降时功耗是否同步变化。";
        if(k.EndsWith(" voltage") || k.EndsWith(" current"))return "描述该供电测点的电压或电流。它能展示设备在待机、加速和持续负载间切换时的供电变化；带 VID 的读数描述核心请求的电压。";
        if(k.Contains("free") || k.Contains("available") || k.Contains("used") || k.EndsWith(" gib") || k.EndsWith(" data") || k.EndsWith(" smalldata"))return "记录设备可用、已分配或总的资源容量，具体范围见指标名称。把已用量与总量一起看，可以了解游戏资源加载后占用了多少空间，以及退出时是否释放。";
        if(k.Contains("charge level"))return "记录电池当前可用电量占满充容量的比例。它可以与充放电功率对照，了解外接电源与电池之间的切换是否影响了游戏期间的供电。";
        if(k.EndsWith(" control"))return "表示控制器请求的输出比例，例如风扇控制占空比。与实测转速对照，可以看出调速指令发出后，散热设备是否随之响应。";
        return "这是设备驱动提供的「"+SensorLabels.Name(key).Split('·')[0].Trim()+"」测点。将同一设备在游戏启动、卡顿和恢复时的读数按时间对齐，可以判断这个测点是否随故障一起变化。具体测量口径由设备厂商定义。";
    }
    internal static void Show(Form owner,string key){
        var f=new Form{Text="指标用途",Icon=owner.Icon,Size=new Size(540,270),StartPosition=FormStartPosition.CenterParent,Font=owner.Font,BackColor=Color.White,Padding=new Padding(22)};
        var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoScroll=true,FlowDirection=FlowDirection.TopDown,WrapContents=false};
        panel.Controls.Add(new Label{Text=SensorLabels.Name(key),AutoSize=true,MaximumSize=new Size(450,0),Font=new Font(owner.Font,FontStyle.Bold)});
        panel.Controls.Add(new Label{Text=Explain(key),AutoSize=true,MaximumSize=new Size(450,0),Margin=new Padding(3,16,3,3)});
        f.Controls.Add(panel);f.Show(owner);
    }
}
