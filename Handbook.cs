using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

internal sealed partial class Dashboard {
    internal static string[] Articles(ProblemFact f){
        var items=new[]{
            "游戏卡顿与帧时间\n先看相同场景下的 P50 和 P99。只有尾部升高时，先找加载、读盘与其他任务。若两者同时升高，再对照满载、频率与供电。\n固定分辨率和帧率上限，重复相同路线。菜单帧率无法代表对局表现。",
            "黑屏与显卡恢复\nDisplay 4101、LiveKernelEvent 141 和 117 可提示图形超时。显存接近容量时，查看共享显存是否也上升。\n记录当前驱动和温度，降低纹理质量后单独复测。不同显卡的读数不要相加。",
            "软件闪退与无响应\n对照相同版本、模块和异常码。无响应期间先保存其他工作，关注等待链和磁盘延迟。\n只在一个软件复现时，核对扩展和最近更新。一次只停用一个可恢复的扩展。",
            "启动失败与依赖\n核对错误码来源、应用架构和官方运行库要求。找不到模块也可能是间接依赖缺失。\n优先使用软件自带的验证功能，不从陌生站点下载单个 DLL。",
            "内存、硬缺页和存储\n提交率衡量系统承诺的内存。硬缺页也可能来自正常的文件加载。\n同时核对可用内存、读取延迟和进程读写。出现反复介质错误时先备份，不反复压测。",
            "网络波动与掉线\n网关与外网同步变慢时，先检查本地连接。网关稳定且多个外网目标同时变慢时，再核对出口。\n单个目标无响应可能与探测限制有关。比较有线和无线，保留同一时段的结果。",
            "蓝屏与 WHEA\n按停止码、严重级别和同一设备的重复记录排查。事件 41 只说明上次关机不完整。\n本机查看小转储与驱动版本。转储可能含有私人数据，不要直接公开。",
            "睡眠唤醒与电池\n核对进入睡眠、恢复和设备启动的顺序。当前满充与设计容量之比是固件估算，不能反推当时电量。\n在外接电源与电池下分别复测。对比时保持画质与系统电源模式一致。",
            "中断、驱动与音频爆音\nDPC 和 ISR 为整机平均值。短时延迟可能被平均，单次峰值也无法定位驱动。\n复测时只改变一个外设连接条件，按时间核对驱动加载与音频异常。"
        };
        if(f==null)return items;
        string key=(f.kind??"").Replace("软件无响应","无响应");
        return new[]{"本次记录   /   "+key+"\n"+f.Next+ErrorGuide.Summary(f)}.Concat(items.OrderByDescending(s=>key.Length>=2 && s.Split('\n')[0].Contains(key))).ToArray();
    }
    internal Form Handbook(ProblemFact f){
        var view=ReviewShell("离线排查手册");
        var rows=Articles(f);
        var reader=new ReportReader(Theme,"离线排查手册    /    3.4",string.Join("\r\n\r\n",rows));
        var bar=Toolbar();
        var search=new TextBox{Width=238,Name="manualQuery",AccessibleName="搜索手册",BackColor=Theme.Surface,ForeColor=Theme.TextPrimary,Margin=new Padding(0,5,12,0)};
        var count=new Label{AutoSize=true,Margin=new Padding(6,9,0,0),ForeColor=Theme.TextMuted};
        Action refresh=()=>{
            var found=rows.Where(r=>r.IndexOf(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0).ToArray();
            reader.SetReport(found.Length==0?"没有匹配的条目\r\n试试显卡、内存、WHEA 或网络。":string.Join("\r\n\r\n",found));
            count.Text=found.Length+" 个条目   ·   本机查询";
        };
        search.TextChanged+=(s,e)=>refresh();
        bar.Controls.AddRange(new Control[]{new Label{AutoSize=true,Text="搜索",Margin=new Padding(0,8,12,0)},search,Command("全部",()=>search.Clear()),count});
        view.Controls.AddRange(new Control[]{reader,bar});refresh();FadeIn(view);
        return view;
    }
}
