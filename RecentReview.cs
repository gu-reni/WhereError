using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

// A one-shot, read-only view. Never rebuild the index or start extra monitoring.
internal static class RecentReview {
    internal const string Title="刚才怎么了？";
    const long Second=TimeSpan.TicksPerSecond;
    static string Clock(long ticks){return new DateTime(ticks,DateTimeKind.Utc).ToLocalTime().ToString("HH:mm:ss");}
    static string Brief(string value){
        value=(value??"").Split('\r','\n')[0];
        return value.Length>128?value.Substring(0,127)+"…":value;
    }
    static void Reports(RecentProblems data,string root,DateTime from,DateTime to){
        int count=0;
        long remaining=16*1024*1024;
        // Daily and game files can contain many incidents. Filter by write time first,
        // then always use the event's own time to decide if it belongs in this view.
        var recent=ReportFiles.Reports(root).Select(path=>new FileInfo(path))
            .Where(file=>file.Exists && file.LastWriteTimeUtc>=from.AddSeconds(-2))
            .OrderByDescending(file=>file.LastWriteTimeUtc);
        foreach(var file in recent)try{
            if(ReportFiles.Deleted(root,file.FullName))continue;
            if(++count>32 || data.facts.Count>=512){data.skipped++;break;}
            if(file.Length>remaining){data.skipped++;continue;}
            remaining-=file.Length;
            var rows=RecentProblems.Read(file.FullName,file.LastWriteTimeUtc.Ticks);
            if(!File.Exists(file.FullName) || ReportFiles.Deleted(root,file.FullName))continue;
            foreach(var f in rows){
                if(f.occurred<from.Ticks || f.occurred>to.Ticks)continue;
                if(data.facts.Count>=512){data.skipped++;return;}
                if(f.kind=="游戏卡顿" && AutoMonitor.Desktop(f.app))f.kind="桌面帧间隔";
                data.facts.Add(f);
            }
        }catch(IOException){data.skipped++;}catch(UnauthorizedAccessException){data.skipped++;}
    }
    static void Peak(StringBuilder b,List<Sample> samples,string key,string label,string unit,bool low=false){
        var item=samples.Where(s=>s.metrics.ContainsKey(key) && s.metrics[key]>=0 && !double.IsInfinity(s.metrics[key]))
            .OrderBy(s=>low?s.metrics[key]:-s.metrics[key]).FirstOrDefault();
        if(item!=null)b.AppendLine(Clock(item.utc)+"　"+label+" "+item.metrics[key].ToString("0.##")+unit);
    }
    static void Network(StringBuilder b,string root,DateTime from,DateTime to){
        string path=Path.Combine(root,NetworkMonitor.ReportName);
        if(File.Exists(path) && new FileInfo(path).Length>1024*1024){b.AppendLine("网络报告过大，本次未读取。");return;}
        var rows=Health.Load(root,NetworkMonitor.ReportName).Split('\n').SkipWhile(s=>!s.StartsWith("近期时间线"))
            .Where(s=>s.Contains("  网关 ")).Select(s=>new{at=SymptomReport.Time(s),line=s.TrimEnd()})
            .Where(r=>r.at!=DateTime.MinValue && !TimeZoneInfo.Local.IsAmbiguousTime(r.at) &&
                r.at.ToUniversalTime()>=from && r.at.ToUniversalTime()<=to).OrderByDescending(r=>r.at).ToArray();
        if(rows.Length==0){b.AppendLine("没有可确认的同期网络探测。");return;}
        var chosen=rows.FirstOrDefault(r=>r.line.Contains("双目标波动") || r.line.Contains("接口重置线索") ||
            r.line.Contains("接口错误或丢弃增量") || r.line.Contains("单一公网目标未应答") || r.line.Contains("对照中断"));
        var row=chosen??rows[0];
        b.AppendLine("已记录 "+rows.Length+" 轮探测，"+(chosen==null?"最近一次":"最近一条波动或缺口"));
        b.AppendLine(Brief(row.line.Split(new[]{"  接口 "},StringSplitOptions.None)[0]));
        b.AppendLine(NetworkScene.Explain(row.line));
    }
    static string Samples(string root,DateTime boot,DateTime from,DateTime to){
        var b=new StringBuilder();
        var samples=new List<Sample>();
        var scenes=new List<FrameScene>();
        if(from<boot)b.AppendLine("这段时间跨越开机，系统和帧采样只核对本次开机。");
        var start=from<boot?boot:from;
        string session=Path.Combine(root,"sessions",Recorder.BootKey(boot));
        StutterReports.ReadWindow(start,to,session,samples,scenes);
        samples.RemoveAll(s=>s.metrics==null || s.metrics.Count==0);
        samples.Sort((a,z)=>a.utc.CompareTo(z.utc));
        if(samples.Count==0)b.AppendLine("缺少有效系统采样，无法判断当时的负载。");
        else{
            long cursor=start.Ticks;
            var gaps=new List<string>();
            foreach(long tick in samples.Select(s=>s.utc).Concat(new[]{to.Ticks})){
                if(tick-cursor>8*Second)gaps.Add(Clock(cursor)+" 至 "+Clock(tick));
                cursor=tick;
            }
            b.AppendLine("系统采样 "+samples.Count+" 次"+(gaps.Count==0?"":"，超过 8 秒的缺口 "+gaps.Count+" 段"));
            foreach(var gap in gaps.Take(3))b.AppendLine("采样缺口　"+gap);
            Peak(b,samples,"CPU load %","CPU 最高使用率","%");
            Peak(b,samples,"Memory available GiB","最低可用内存"," GiB",true);
            Peak(b,samples,"Memory commit %","内存提交率峰值","%");
        }
        b.AppendLine().AppendLine("网络");
        try{Network(b,root,from,to);}
        catch(IOException){b.AppendLine("网络报告暂时无法读取。");}
        catch(UnauthorizedAccessException){b.AppendLine("网络报告权限不足。");}
        // A scene may be attached to several system samples or overlap only by its planned pause.
        var windows=scenes.Where(s=>s.from>=boot.Ticks && s.from<s.to && s.to>start.Ticks && s.to<=to.Ticks)
            .GroupBy(s=>s.from).Select(g=>g.First()).OrderByDescending(s=>s.to).ToArray();
        b.AppendLine().AppendLine("帧探测　计划内未采样和无覆盖记录的时段都不能判断是否流畅。");
        if(windows.Length==0)b.AppendLine("没有可核对的同期帧窗口。");
        foreach(var g in windows.GroupBy(s=>s.state)){
            var last=g.First();
            b.AppendLine((g.Key??"状态未知")+"　"+g.Count()+" 个窗口，最近结束于 "+Clock(last.to)+
                (last.gameStart>0 && last.peakMs>0?"　"+last.app+" 最长提交间隔 "+last.peakMs.ToString("0.#")+" ms":""));
        }
        return b.ToString();
    }
    internal static string Read(string root,string folder,DateTime boot,DateTime to,int minutes,bool system){
        if(minutes!=2 && minutes!=5 && minutes!=10)throw new ArgumentOutOfRangeException("minutes");
        var from=to.AddMinutes(-minutes);
        var data=new RecentProblems(folder);
        try{Reports(data,root,from,to);}
        catch(IOException){data.skipped++;}catch(UnauthorizedAccessException){data.skipped++;}
        if(system)data.HealthEvents(to,from);
        try{new DesktopHistory(root,boot).Include(data);}
        catch(IOException){data.skipped++;}catch(UnauthorizedAccessException){data.skipped++;}
        var rows=data.Groups(false).SelectMany(g=>g).Where(f=>f.occurred>=from.Ticks && f.occurred<=to.Ticks)
            .OrderByDescending(f=>f.occurred).ToArray();
        var issues=rows.Where(f=>f.kind!="桌面帧间隔" && f.timeBasis!="仅发现时间").ToArray();
        var b=new StringBuilder("近 "+minutes+" 分钟　"+RunReports.Stamp(from)+" 至 "+RunReports.Stamp(to)).AppendLine();
        if(issues.Length==0){
            b.AppendLine("已读记录中没有明确匹配的问题。短暂异常可能未被采到，近期记录也可能尚未写入。");
            b.AppendLine("先试　稍后刷新，或扩大回看范围。若能复现，可从健康检查打开短时深度诊断。");
        }else{
            var f=issues.First();
            b.AppendLine("已记录 "+issues.Length+" 次问题，最近一次为 "+f.app+" · "+f.kind+
                (string.IsNullOrEmpty(f.timeBasis)?"":"（"+f.timeBasis+"）")+"。");
            b.AppendLine("先试　"+f.Next);
        }
        if(data.skipped!=0)b.AppendLine("部分报告未能读取或超过本次回看上限，请从历史报告核对。");
        if(data.warning!="")b.AppendLine(data.warning);
        if(rows.Length!=0){
            b.AppendLine().AppendLine("现场记录　"+(rows.Length>12?"仅列最近 12 条。":"")+"时间接近不能证明因果。");
            foreach(var f in rows.Take(12)){
                string basis=f.kind=="桌面帧间隔"?"可能是按需重绘，不能据此判定卡顿":f.timeBasis;
                b.AppendLine(Clock(f.occurred)+"　"+f.app+" · "+f.kind+(string.IsNullOrEmpty(basis)?"":"（"+basis+"）"));
                if(!string.IsNullOrEmpty(f.source))b.AppendLine("　　 "+Brief(f.source));
            }
        }
        b.AppendLine().AppendLine("系统负载　单次极值仅供对照。");
        try{b.Append(Samples(root,boot,from,to));}
        catch(IOException){b.AppendLine("采样文件暂时无法读取。");}
        catch(UnauthorizedAccessException){b.AppendLine("采样文件权限不足。");}
        return b.ToString();
    }
}

internal sealed partial class Dashboard {
    void ReviewRecent(){
        if(!Enabled)return;
        using(var dialog=ReviewWindow(minutes=>RecentReview.Read(Recorder.DefaultRoot,Tracking.Folder,Recorder.Boot(),DateTime.UtcNow,minutes,true))){
            if(dialog.ShowDialog(this)==DialogResult.OK){Reveal();OpenHomeProblem(null);}
        }
    }
    internal Form ReviewWindow(Func<int,string> read){
        var dialog=new Form{Text=RecentReview.Title+" · WhereError",Name="reviewWindow",Font=Font,Icon=Icon,
            AutoScaleDimensions=new SizeF(96,96),AutoScaleMode=AutoScaleMode.Dpi,StartPosition=Visible?FormStartPosition.CenterParent:FormStartPosition.CenterScreen,
            MinimumSize=new Size(540,380),Size=new Size(800,560),Padding=new Padding(18),BackColor=Theme.Surface,ForeColor=Theme.TextPrimary};
        var box=OutputBox();box.Name="reviewResult";box.ForeColor=Theme.TextPrimary;box.BackColor=Theme.Surface;
        var bar=Toolbar();
        var span=Choice("近 2 分钟","近 5 分钟","近 10 分钟");span.Name="reviewSpan";span.AccessibleName="回看范围";
        var minutes=new[]{2,5,10};
        Action load=null;
        var reload=Command("刷新",()=>load(),true);
        load=async ()=>{
            int n=minutes[span.SelectedIndex];
            span.Enabled=reload.Enabled=false;box.Text="正在读取最近的本机记录…";
            try{
                string text=await Task.Run(()=>read(n));
                if(!dialog.IsDisposed){box.Text=text;box.Select(0,0);}
            }catch(Exception){if(!dialog.IsDisposed)box.Text="本次回看未完成，请刷新重试或查看历史报告。";}
            finally{if(!dialog.IsDisposed)span.Enabled=reload.Enabled=true;}
        };
        span.SelectedIndexChanged+=(o,e)=>load();
        var close=Command("关闭",()=>dialog.Close());dialog.CancelButton=close;
        bar.Controls.AddRange(new Control[]{span,reload,Command("最近问题",()=>dialog.DialogResult=DialogResult.OK),close});
        dialog.Controls.Add(box);dialog.Controls.Add(bar);
        dialog.Shown+=(o,e)=>load();
        return dialog;
    }
}
