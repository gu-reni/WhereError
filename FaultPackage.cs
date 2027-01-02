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
    static readonly string[] PublicMetrics={"延迟过程调用占用 (%)","硬件中断占用 (%)","系统内存提交率 (%)","CPU 温度 (°C)","GPU 温度 (°C)","帧提交间隔峰值 (ms)","网关 延迟 (ms)","公网 A 延迟 (ms)","公网 B 延迟 (ms)"};

    // Construct the shareable report from numeric samples and known evidence types.
    // Raw event fields, hardware labels and archive names may contain arbitrary user text.
    internal static Dictionary<string,byte[]> Build(string path,string raw,FaultChart.Plot source,string selected,bool hide,string historyRoot=null){
        var model=new FaultChart.Plot{machine=source.machine,stutter=source.stutter,spanEnd=source.spanEnd,marker=source.marker,label=source.label};
        var csv=new StringBuilder("本地采样时间,指标,读数\r\n");
        var report=new StringBuilder("WhereError · 故障诊断报告\r\n");
        string kind=model.machine?"整机异常中断":model.stutter?"自动卡顿":Path.GetFileName(path).Contains("_软件启动失败_")?"软件启动失败":Path.GetFileName(path).Contains("无响应")?"软件无响应":"软件崩溃";
        report.AppendLine(kind).AppendLine(model.marker==default(DateTime)?"故障时间未知":model.label+"　"+model.marker.ToString(StutterReports.Clock));
        string original=raw;
        if(model.stutter){
            if(model.marker!=default(DateTime))report.AppendLine("选中事件　标线为 0 秒"+(model.spanEnd>model.marker?"，恢复于 +"+(model.spanEnd-model.marker).TotalSeconds.ToString("0.###")+" 秒":""));
            foreach(Match row in Regex.Matches(raw,@"(?m)^整卡通道 \d+　(?:显存 # / # MiB，共享 # MiB，负载 #%|热限制 #，温度 # °C，频率 # MHz，负载 #%)。\r?$".Replace("#",@"(?:\d+(?:\.\d+)?|未知)")))
                report.AppendLine(row.Value.TrimEnd());
            foreach(Match mode in Regex.Matches(raw,@"(?m)^采样模式　(?:日常|深度|常规|游戏增强|异常增强|手动深度|历史混合)\r?$"))report.AppendLine(mode.Value.Trim());
            int missing=Regex.Matches(raw,@"(?m)^.{23} 至 .{23}　(?:无覆盖记录，状态未知|采集丢失|采集失败)\r?$").Count;
            int planned=Regex.Matches(raw,@"(?m)^.{23} 至 .{23}　计划内未采样\r?$").Count;
            int valid=Regex.Matches(raw,@"(?m)^.{23} 至 .{23}　已采样，(?:发现帧异常|未发现帧异常)\r?$").Count;
            if(valid+planned+missing>0)report.AppendLine("现场帧覆盖区段　有效 "+valid+"，计划暂停 "+planned+"，缺失或未知 "+missing+"。");
            foreach(var candidate in Bottleneck.Safe(raw))report.AppendLine(candidate);
            foreach(Match gap in Regex.Matches(raw,@"(?m)^系统采样缺口　(.{23}) 至 (.{23})\r?$")){
                DateTime a,b;
                if(model.marker!=default(DateTime) && DateTime.TryParseExact(gap.Groups[1].Value,StutterReports.Clock,CultureInfo.InvariantCulture,DateTimeStyles.None,out a)
                    && DateTime.TryParseExact(gap.Groups[2].Value,StutterReports.Clock,CultureInfo.InvariantCulture,DateTimeStyles.None,out b))
                    report.AppendLine("系统采样缺口　相对标线 "+(a-model.marker).TotalSeconds.ToString("0.###")+" 至 "+(b-model.marker).TotalSeconds.ToString("0.###")+" 秒");
            }
        }else if(!model.machine && hide){
            var incident=ApplicationIncident.Parse(path,raw);
            if(incident!=null){
                var same=incident.Related(ApplicationIncident.Read(historyRoot??Recorder.DefaultRoot,incident.at.AddDays(-30),incident.at));
                report.AppendLine("此前 30 天（含本次）　"+(incident.Signature==null?"版本或签名不可比":
                    "同版本同签名 "+same.Count(e=>e.Signature==incident.Signature)+" 次")+
                    "，闪退 "+same.Count(e=>!e.hang)+" 次，无响应 "+same.Count(e=>e.hang)+" 次。");
            }
        }
        if(model.machine)raw=raw.Split(new[]{"近期异常重启对比","—— 上次运行报告快照"},StringSplitOptions.None)[0];
        if(model.stutter){string category;ReportBrief.Read(raw,false,out category);report.AppendLine(category);report.AppendLine("厂商服务端　未验证。");}
        foreach(Match m in Regex.Matches(raw,@"(?m)^(?:异常代码\s+|[^\r\n]{0,48}停止码\s+)(?:0x)?([a-fA-F0-9]{1,8})\b").Cast<Match>().GroupBy(m=>m.Groups[1].Value).Select(g=>g.First()))
            report.AppendLine((model.machine?"停止码":"异常代码")+"　0x"+m.Groups[1].Value);
        if(raw.Contains(GameArchive.Legacy))report.AppendLine("本次只保留摘要，缺少独立现场。");
        foreach(Match disk in Regex.Matches(raw,@"(?m)^存储线索　(?:存储请求超时或重置|磁盘 I/O 重试|磁盘意外移除|设备报告坏块|磁盘 I/O 异常) #\d+，前 30 秒 \d+ 次，最近距标线 \d+(?:\.\d+)? 秒。"))
            report.AppendLine(disk.Value+"不能单独证明存储导致卡顿。");
        foreach(Match total in Regex.Matches(raw,@"(?m)^本场单次短停顿　\d+ 次。\r?$"))report.AppendLine(total.Value.Trim());
        if(raw.Contains(ProcessTraffic.Short))report.AppendLine("单次明显停顿，未确认根因。");
        if(raw.Contains("应用帧提交波动"))report.AppendLine("触发线索　应用帧提交间隔波动。");
        if(raw.Contains("网络探测波动"))report.AppendLine("触发线索　两个公网目标连续出现波动。");
        if(raw.Contains("已观察到该 GPU 的热限制标志"))report.AppendLine("已观察到 GPU 热限制。");
        if(raw.Contains("Kernel-Power 报告了临界温度关机事件"))report.AppendLine("Windows 记录到临界温度关机事件。");
        if(raw.Contains("WER 1001 #"))report.AppendLine("Windows 错误报告登记了蓝屏转储。");
        if(raw.Contains("显示驱动曾超时并恢复"))report.AppendLine("显示驱动曾超时并恢复。");
        if(raw.Contains("硬件线索：存在 WHEA"))report.AppendLine("报告中含有 WHEA 硬件事件线索。");
        if(raw.Contains("有迹象：估计中断前"))report.AppendLine("估计中断前记录到显示驱动超时恢复。");
        foreach(Match hit in Regex.Matches(raw,@"(?m)^进程流量覆盖　覆盖 \d+/\d+ 轮。"))
            report.AppendLine(hit.Value+"流量重叠不能确认线路满载。");
        foreach(Match hit in Regex.Matches(raw,@"(?m)^(CPU|GPU) 最后可用温度：[^。\r\n]*?距估计中断 (\d+(?:[.,]\d+)?) 秒"))
            report.AppendLine(hit.Groups[1].Value+" 温度距估计中断 "+hit.Groups[2].Value+" 秒。");
        if(model.spanEnd>model.marker)report.AppendLine("帧提交恢复　"+model.spanEnd.ToString(StutterReports.Clock));
        int sessions=Regex.Matches(raw,@"(?m)^卡顿记录　\d{4}-").Count;
        if(sessions>0)report.AppendLine("会话异常窗口数 "+sessions);
        const string number=@"\d+(?:[.,]\d+)?";
        foreach(Match value in Regex.Matches(raw,@"(?m)^(?:最长帧间隔 "+number+" ms|进程上行 "+number+" Mbps，进程下行 "+number+" Mbps|网卡上行 "+number+" Mbps，网卡下行 "+number+@" Mbps|最近五分钟样本数 \d+，采样间隔超过 8 秒的缺口 \d+)\r?$"))
            report.AppendLine(value.Value.TrimEnd());
        foreach(string label in PagingEvidence.Labels)
            if(raw.Contains(PagingEvidence.Prefix+label+"｜"))report.AppendLine(PagingEvidence.Prefix+label+"。硬缺页不能证明访问了分页文件。");
        const string n=@"(?:\d+(?:\.\d+)?|未知)";
        foreach(string template in new[]{
            "内存现场　窗口 # 秒，两端最低可用 # / # MiB，最高提交率 #%，游戏硬缺页 # 次，游戏读取 # MiB/s。",
            "分页现场　读入 # 页/s，写出 # 页/s，硬缺页读取 # 次/s，全机平均读取延迟 # ms，平均磁盘队列 #。",
            @"内存对照　低内存伴集中读页，卡顿 \d+/\d+，流畅 \d+/\d+。(?:流畅窗口不足 3 个，暂无基线。|流畅中位数，游戏硬缺页 # 次/s，系统硬缺页读取 # 次/s。)",
            "后台单进程最高读写　# MiB/s。",
            @"后续内存对照　(?:疑似内存压力与分页|疑似存储读取等待|可用内存偏低|未见明显分页压力|游戏读取活动较多)　低内存伴集中读页，卡顿 \d+/\d+，流畅 \d+/\d+。流畅中位数，游戏硬缺页 # 次/s，系统硬缺页读取 # 次/s。",
            "游戏内存　私有提交量增加 # MiB。"})
            foreach(Match value in Regex.Matches(raw,@"(?m)^"+template.Replace("#",n)+@"\r?$"))report.AppendLine(value.Value.TrimEnd());
        foreach(Match value in Regex.Matches(raw,@"(?m)^后台内存　[^\r\n]+ 私有提交量增加 ("+n+") MiB，达到 ("+n+@") MiB，不能据此认定内存泄漏。\r?$"))
            report.AppendLine("匿名后台进程私有提交量增加 "+value.Groups[1].Value+" MiB，达到 "+value.Groups[2].Value+" MiB。");
        const string delay=@"(?:\d+ ms|未应答|不可测)";
        foreach(Match value in Regex.Matches(raw,@"(?m)^网络对照　(?:短时波动|持续异常)，两个公网目标连续 \d+ 轮恶化。公网 A / B 从 \d+ / \d+ ms 变为 "+delay+" / "+delay+"，网关从 (?:无基线|"+delay+") 变为 "+delay+@"。\r?$"))
            report.AppendLine(value.Value.TrimEnd());
        foreach(Match value in Regex.Matches(raw,@"(?m)^异常轮次　网关 "+delay+"，公网 A "+delay+"，公网 B "+delay+@"\r?$"))
            report.AppendLine(value.Value.TrimEnd());
        foreach(Match m in Regex.Matches(raw,@"(?m)^进程对照　同一游戏进程近期可比窗口：卡顿 (\d+)，平稳 (\d+)。([^\r\n]*)")){
            report.AppendLine("可比进程窗口：卡顿 "+m.Groups[1].Value+"，平稳 "+m.Groups[2].Value+"。");
            foreach(Match hit in Regex.Matches(m.Groups[3].Value,@"(磁盘读写|CPU)升高，卡顿 \d+/\d+，平稳 \d+/\d+；平稳中位 "+number+@"(?: MiB/s|%)，卡顿峰值 "+number+@"(?: MiB/s|%)。"))
                report.AppendLine("匿名进程 "+hit.Value);
        }
        foreach(Match gap in Regex.Matches(raw,@"(?m)^距估计中断 ("+number+@") 秒；此后的硬件状态未知。\r?$"))
            report.AppendLine("末次系统采样距估计中断 "+gap.Groups[1].Value+" 秒。");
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
                    foreach(var f in files){
                        var part=archive.CreateEntry(f.Key,CompressionLevel.Optimal);
                        if(f.Key==IssuePackage.FileName)part.LastWriteTime=new DateTimeOffset(2000,1,1,0,0,0,TimeSpan.Zero);
                        using(var entry=part.Open())entry.Write(f.Value,0,f.Value.Length);
                    }
                stream.Flush(true);
            }
            if(File.Exists(destination))File.Replace(temp,destination,null);else File.Move(temp,destination);
        }finally{File.Delete(temp);}
    }
    internal static Dictionary<string,byte[]> Import(string source){
        var files=new Dictionary<string,byte[]>();
        using(var input=File.OpenRead(source)){
            if(input.Length>32*1024*1024)throw new InvalidDataException("故障包超过 32 MiB。");
            var checks=PackageChecks.Directory(input);
            using(var zip=new ZipArchive(input,ZipArchiveMode.Read,false,Encoding.UTF8)){
                if(zip.Entries.Count>3)throw new InvalidDataException("故障包文件数量异常。");
                foreach(var entry in zip.Entries){
                    string name=entry.FullName;
                    bool issue=name==IssuePackage.FileName;
                    if((issue?zip.Entries.Count!=1 || entry.Length>IssuePackage.Limit:name!=Summary && name!=Samples && name!=ImageFile) ||
                        !checks.ContainsKey(name) || files.ContainsKey(name) || entry.Length>12*1024*1024)
                        throw new InvalidDataException("故障包格式或大小不受支持。");
                    using(var stream=entry.Open())using(var reader=new BinaryReader(stream)){
                        var bytes=reader.ReadBytes((int)entry.Length);
                        if(bytes.Length!=entry.Length || stream.ReadByte()!=-1)throw new InvalidDataException("故障包数据不完整。");
                        PackageChecks.Verify(bytes,checks[name]);
                        if(issue)IssuePackage.Read(bytes);
                        if(name==ImageFile){
                            if(bytes.Length<24 || !bytes.Take(8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))throw new InvalidDataException("曲线图片格式错误。");
                            for(int offset=16;offset<=20;offset+=4){
                                int size=System.Net.IPAddress.NetworkToHostOrder(BitConverter.ToInt32(bytes,offset));
                                if(size<1 || size>4096)throw new InvalidDataException("图片尺寸异常。");
                            }
                        }
                        files.Add(name,bytes);
                    }
                }
            }
        }
        if(!files.ContainsKey(IssuePackage.FileName) && (!files.ContainsKey(Summary) || !files.ContainsKey(Samples)))throw new InvalidDataException("缺少诊断报告或采样表。");
        return files;
    }
    internal static void Preview(Form owner,string path,string raw,FaultChart.Plot plot,string selected,Dictionary<string,byte[]> imported=null){
        using(var dialog=new Form{Text="预览故障包",Size=new Size(900,620),StartPosition=FormStartPosition.CenterParent,Font=owner.Font,Icon=owner.Icon,Padding=new Padding(12)}){
            var hide=new CheckBox{Text="隐藏用户名和本机路径（使用诊断摘要）",Checked=true,Dock=DockStyle.Top,AutoSize=true};
            var tabs=new TabControl{Dock=DockStyle.Fill};
            var save=new Button{Text="保存 ZIP…",AutoSize=true,Dock=DockStyle.Bottom};
            Dictionary<string,byte[]> files=null;
            Action refresh=()=>{
                files=imported??Build(path,raw,plot,selected,hide.Checked);
                while(tabs.TabPages.Count>0)tabs.TabPages[0].Dispose();
                foreach(string name in new[]{Summary,ImageFile,Samples}.Where(files.ContainsKey)){
                    var page=new TabPage(name);tabs.TabPages.Add(page);
                    if(name==ImageFile){
                        Bitmap bitmap;
                        using(var stream=new MemoryStream(files[name]))
                        using(var loaded=Image.FromStream(stream))bitmap=new Bitmap(loaded);
                        var picture=new PictureBox{Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,Image=bitmap};
                        picture.Disposed+=(s,e)=>bitmap.Dispose();page.Controls.Add(picture);
                    }else page.Controls.Add(new ReportPane(new TextBox{Multiline=true,ReadOnly=true,Dock=DockStyle.Fill,WordWrap=false,ScrollBars=ScrollBars.Both,Text=Utf8.GetString(files[name]).TrimStart('\ufeff')}));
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
            if(imported!=null){dialog.Text="查看故障包 · 只读";hide.Visible=false;save.Visible=false;}
            refresh();dialog.ShowDialog(owner);
        }
    }
}
