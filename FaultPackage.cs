using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

internal static class FaultPackage {
    const string Summary="诊断报告.txt", Samples="曲线采样.csv", ImageFile="故障曲线.png";
    static readonly Encoding Utf8=new UTF8Encoding(true);
    static readonly string[] PublicMetrics={"CPU 温度 (°C)","GPU 温度 (°C)","帧提交间隔峰值 (ms)","网关 延迟 (ms)","公网 A 延迟 (ms)","公网 B 延迟 (ms)"};

    // Construct the shareable report from numeric samples and known evidence types.
    // Raw event fields, hardware labels and archive names may contain arbitrary user text.
    internal static Dictionary<string,byte[]> Build(string path,string raw,FaultChart.Plot source,string selected,bool hide){
        var model=new FaultChart.Plot{machine=source.machine,stutter=source.stutter,spanEnd=source.spanEnd,marker=source.marker,label=source.label};
        var csv=new StringBuilder("本地采样时间,指标,读数\r\n");
        var report=new StringBuilder("WhereError · 故障诊断报告\r\n");
        string kind=model.machine?"整机异常中断":model.stutter?"自动卡顿":Path.GetFileName(path).Contains("无响应")?"软件无响应":"软件崩溃";
        report.AppendLine(kind).AppendLine(model.marker==default(DateTime)?"故障时间未知":model.label+"　"+model.marker.ToString(StutterReports.Clock));
        string original=raw;
        if(model.machine)raw=raw.Split(new[]{"近期异常重启对比","—— 上次运行报告快照"},StringSplitOptions.None)[0];
        if(model.stutter){string category;ReportBrief.Read(raw,false,out category);report.AppendLine(category);report.AppendLine("厂商服务端　未验证。");}
        foreach(Match m in Regex.Matches(raw,@"(?m)^(?:异常代码\s+|[^\r\n]{0,48}停止码\s+)(?:0x)?([a-fA-F0-9]{1,8})\b").Cast<Match>().GroupBy(m=>m.Groups[1].Value).Select(g=>g.First()))
            report.AppendLine((model.machine?"停止码":"异常代码")+"　0x"+m.Groups[1].Value);
        if(raw.Contains("应用帧提交波动"))report.AppendLine("触发线索　应用帧提交间隔波动。");
        if(raw.Contains("网络探测波动"))report.AppendLine("触发线索　两个公网目标连续出现波动。");
        if(raw.Contains("已观察到该 GPU 的热限制标志"))report.AppendLine("已观察到 GPU 热限制。");
        if(raw.Contains("Kernel-Power 报告了临界温度关机事件"))report.AppendLine("Windows 记录到临界温度关机事件。");
        if(raw.Contains("WER 1001 #"))report.AppendLine("Windows 错误报告登记了蓝屏转储。");
        if(raw.Contains("显示驱动曾超时并恢复"))report.AppendLine("显示驱动曾超时并恢复。");
        if(raw.Contains("WHEA"))report.AppendLine("报告中含有 WHEA 硬件事件线索。");
        if(model.spanEnd>model.marker)report.AppendLine("帧提交恢复　"+model.spanEnd.ToString(StutterReports.Clock));
        int sessions=Regex.Matches(raw,@"(?m)^卡顿记录　\d{4}-").Count;
        if(sessions>0)report.AppendLine("会话异常窗口数 "+sessions);
        const string number=@"\d+(?:[.,]\d+)?";
        foreach(Match value in Regex.Matches(raw,@"(?m)^(?:最长帧间隔 "+number+" ms|进程上行 "+number+" Mbps，进程下行 "+number+" Mbps|网卡上行 "+number+" Mbps，网卡下行 "+number+@" Mbps|最近五分钟样本数 \d+，采样间隔超过 8 秒的缺口 \d+)\r?$"))
            report.AppendLine(value.Value.TrimEnd());
        const string delay=@"(?:\d+ ms|未应答|不可测)";
        foreach(Match value in Regex.Matches(raw,@"(?m)^异常轮次　网关 "+delay+"，公网 A "+delay+"，公网 B "+delay+@"\r?$"))
            report.AppendLine(value.Value.TrimEnd());
        foreach(Match value in Regex.Matches(raw,@"错误计数增加 (\d+)，丢弃计数增加 (\d+)"))
            report.AppendLine("网卡错误增量 "+value.Groups[1].Value+"，丢弃增量 "+value.Groups[2].Value);
        foreach(Match value in Regex.Matches(raw,@"帧提交间隔中位数 ("+number+@") ms，出现 (\d+) 次长帧，最长 ("+number+@") ms。").Cast<Match>().GroupBy(m=>m.Value).Select(g=>g.First()))
            report.AppendLine(value.Value);
        if(raw.Contains("异常探测时刻在进程采样窗口之外"))report.AppendLine("进程采样未覆盖异常探测。");
        string chartKey=null;int power=0;
        foreach(var item in source.series){
            string key=item.Key;
            if(!PublicMetrics.Contains(key))key="功耗通道 "+(++power)+" (W)";
            model.series.Add(key,item.Value);
            if(item.Key==selected)chartKey=key;
            foreach(var p in item.Value)
                csv.Append(p.Key.ToString("yyyy-MM-dd HH:mm:ss.fff",CultureInfo.InvariantCulture)).Append(',').Append(key).Append(',').AppendLine(p.Value.ToString("R",CultureInfo.InvariantCulture));
            var prior=item.Value.LastOrDefault(p=>p.Key<=model.marker);
            if(prior.Key!=default(DateTime))report.AppendLine(key+"　标线前最近读数 "+prior.Value.ToString("0.##")+"，距标线 "+(model.marker-prior.Key).TotalSeconds.ToString("0.###")+" 秒");
        }
        var files=new Dictionary<string,byte[]>();
        foreach(var item in source.timeouts.Where(p=>PublicMetrics.Contains(p.Key))){
            model.timeouts[item.Key]=item.Value;
            foreach(var at in item.Value.Distinct())csv.AppendLine(at.ToString(StutterReports.Clock)+","+item.Key+",未应答");
            report.AppendLine(item.Key+"　未应答 "+item.Value.Distinct().Count()+" 轮");
            if(item.Key==selected)chartKey=selected;
        }
        if(chartKey==null)chartKey=model.series.Keys.Concat(model.timeouts.Keys).FirstOrDefault();
        if(chartKey!=null && model.marker!=default(DateTime)){
            files[ImageFile]=FaultChart.Picture(model,chartKey);
            report.AppendLine("附图指标　"+chartKey+"。灰色范围缺少有效读数。");
        }else report.AppendLine("缺少绘图所需的时间或采样，本包没有曲线图片。");
        report.AppendLine("采样文件包含该次报告可绘制的各指标及其时间。");
        files[Summary]=Utf8.GetBytes(hide?report.ToString():original);
        files[Samples]=Utf8.GetPreamble().Concat(Utf8.GetBytes(csv.ToString())).ToArray();
        return files;
    }
    internal static void Save(string destination,Dictionary<string,byte[]> files){
        if(ReportFiles.Inside(destination,Recorder.DefaultRoot) || !Path.GetExtension(destination).Equals(".zip",StringComparison.OrdinalIgnoreCase))
            throw new IOException("请选择数据目录之外的 ZIP 文件。");
        string temp=destination+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                using(var archive=new ZipArchive(stream,ZipArchiveMode.Create,true,Encoding.UTF8))
                    foreach(var f in files)using(var entry=archive.CreateEntry(f.Key,CompressionLevel.Optimal).Open())entry.Write(f.Value,0,f.Value.Length);
                stream.Flush(true);
            }
            if(File.Exists(destination))File.Replace(temp,destination,null);else File.Move(temp,destination);
        }finally{File.Delete(temp);}
    }
    internal static void Preview(Form owner,string path,string raw,FaultChart.Plot plot,string selected){
        using(var dialog=new Form{Text="预览故障包",Size=new Size(900,620),StartPosition=FormStartPosition.CenterParent,Font=owner.Font,Icon=owner.Icon,Padding=new Padding(12)}){
            var hide=new CheckBox{Text="隐藏用户名和本机路径（使用诊断摘要）",Checked=true,Dock=DockStyle.Top,AutoSize=true};
            var tabs=new TabControl{Dock=DockStyle.Fill};
            var save=new Button{Text="保存 ZIP…",AutoSize=true,Dock=DockStyle.Bottom};
            Dictionary<string,byte[]> files=null;
            Action refresh=()=>{
                files=Build(path,raw,plot,selected,hide.Checked);
                while(tabs.TabPages.Count>0)tabs.TabPages[0].Dispose();
                foreach(string name in new[]{Summary,ImageFile,Samples}.Where(files.ContainsKey)){
                    var page=new TabPage(name);tabs.TabPages.Add(page);
                    if(name==ImageFile){
                        Bitmap bitmap;
                        using(var stream=new MemoryStream(files[name]))
                        using(var loaded=Image.FromStream(stream))bitmap=new Bitmap(loaded);
                        var picture=new PictureBox{Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,Image=bitmap};
                        picture.Disposed+=(s,e)=>bitmap.Dispose();page.Controls.Add(picture);
                    }else page.Controls.Add(new TextBox{Multiline=true,ReadOnly=true,Dock=DockStyle.Fill,WordWrap=false,ScrollBars=ScrollBars.Both,Text=Utf8.GetString(files[name]).TrimStart('\ufeff')});
                }
            };
            hide.CheckedChanged+=(s,e)=>refresh();
            save.Click+=(s,e)=>{
                using(var picker=new SaveFileDialog{Filter="故障包 (*.zip)|*.zip",DefaultExt="zip",AddExtension=true,OverwritePrompt=true,FileName="WhereError_"+(plot.marker==default(DateTime)?"故障":plot.marker.ToString("yyyyMMdd_HHmmss"))+".zip"}){
                    if(picker.ShowDialog(dialog)!=DialogResult.OK)return;
                    try{Save(picker.FileName,files);dialog.DialogResult=DialogResult.OK;}
                    catch(IOException ex){MessageBox.Show(dialog,ex.Message,"保存失败");}
                    catch(UnauthorizedAccessException ex){MessageBox.Show(dialog,ex.Message,"保存失败");}
                }
            };
            dialog.Controls.Add(tabs);dialog.Controls.Add(hide);dialog.Controls.Add(save);
            refresh();dialog.ShowDialog(owner);
        }
    }
}
