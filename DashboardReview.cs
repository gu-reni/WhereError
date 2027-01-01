using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Dashboard {
    Form ReviewShell(string title){
        return new Form{Text=title+" · WhereError",Size=new Size(990,738),MinimumSize=new Size(835,630),Font=Font,Icon=Icon,
            Padding=new Padding(22),AutoScaleMode=AutoScaleMode.Dpi,AutoScaleDimensions=new SizeF(96,96),
            StartPosition=FormStartPosition.CenterParent,ForeColor=Theme.TextPrimary,BackColor=Theme.CanvasBg};
    }
    internal Form RecapWindow(string root,ProblemFact f,bool live,Recap preview=null){
        var t=Theme;var view=ReviewShell("故障复盘");
        var data=preview??new Recap(f);
        var title=UiTheme.Type(21,true);var label=UiTheme.Type(14,true);
        view.Disposed+=(o,e)=>{title.Dispose();label.Dispose();};
        var top=new Label{Text=f.kind+"   /   "+f.app,Font=title,UseMnemonic=false,Dock=DockStyle.Top,Height=38,AutoEllipsis=true};
        var intro=new Label{Text=f.At.ToString("yyyy-MM-dd HH:mm:ss")+"     ·     "+EvidenceGrade.For(f)+"     ·     "+EvidenceGrade.Explain(EvidenceGrade.For(f)),
            Dock=DockStyle.Top,Height=35,AutoEllipsis=true,ForeColor=t.TextMuted};
        var card=new RoundedPanel{Dock=DockStyle.Top,Height=236,BackColor=t.Surface,Edge=t.Border,Padding=new Padding(18,12,18,10)};
        var cursor=new Label{Dock=DockStyle.Bottom,Height=28,TextAlign=ContentAlignment.MiddleCenter,ForeColor=t.TextMuted,Text="正在读取现场…"};
        var graph=new Panel{Dock=DockStyle.Fill,BackColor=t.Surface,AccessibleName="前后 60 秒负载曲线"};
        var chartTitle=new Label{Dock=DockStyle.Top,Font=label,Height=29,Text="故障前后   /   资源峰值",ForeColor=t.TextPrimary};
        bool ready=false;
        graph.Paint+=(o,e)=>{
            if(!ready)return;
            var g=e.Graphics;int w=graph.Width,h=graph.Height;
            if(w<100 || h<60)return;
            using(var cpu=new SolidBrush(t.AccentTeal))using(var mem=new SolidBrush(t.AccentBlue))using(var muted=new SolidBrush(t.TextMuted)){
                g.DrawString("CPU    "+data.Compare(Recap.Cpu),label,cpu,0,0);
                g.DrawString("内存提交率    "+data.Compare(Recap.Memory),label,mem,w*.55f,0);
                data.Plot(g,new Rectangle(4,30,w-8,h-57),t.Border,t.AccentTeal,t.AccentBlue,t.Warn);
                g.DrawString("−60 s",Font,muted,0,h-24);g.DrawString("故障点",Font,muted,w/2-22,h-24);g.DrawString("+60 s",Font,muted,w-54,h-24);
            }
        };
        graph.Resize+=(o,e)=>graph.Invalidate();
        string hint="";
        graph.MouseMove+=(o,e)=>{
            if(!ready || data.points.Count==0)return;
            double seconds=120.0*(e.X-4)/Math.Max(1,graph.Width-8)-60;
            var s=data.points.OrderBy(x=>Math.Abs((x.utc-f.occurred)/1e7-seconds)).First();
            double offset=(s.utc-f.occurred)/1e7;
            Func<string,string> value=key=>{var n=Recap.Value(s,key);return n.HasValue?n.Value.ToString("0.##")+"%":"—";};
            cursor.Text=Math.Abs(offset-seconds)>4?"此处没有可用样本":offset.ToString("+0.0;-0.0;0")+" 秒     CPU  "+value(Recap.Cpu)+"     内存提交率  "+value(Recap.Memory)+"     DPC  "+value(Recap.Dpc)+"     ISR  "+value(Recap.Isr);
        };
        graph.MouseLeave+=(o,e)=>cursor.Text=hint;
        card.Controls.AddRange(new Control[]{graph,cursor,chartTitle});
        var sheet=Grid(2);sheet.AutoSize=false;sheet.Padding=new Padding(0,12,0,0);
        sheet.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,40));sheet.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,60));
        sheet.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var next=new ReportReader(t,"建议先做",f.Next+"\r\n\r\n记录依据\r\n"+f.source+"\r\n"+f.gap);
        next.Dock=DockStyle.Fill;next.Margin=new Padding(0,0,7,0);sheet.Controls.Add(next,0,0);
        var details=OutputBox();details.BackColor=t.Surface;details.ForeColor=t.TextSecondary;details.Name="recapDetails";
        var right=new RoundedPanel{Dock=DockStyle.Fill,Margin=new Padding(7,0,0,0),BackColor=t.Surface,Edge=t.Border,Padding=new Padding(16)};
        right.Controls.Add(details);right.Controls.Add(new Label{Dock=DockStyle.Top,Text="驱动、硬件与电源事件",Height=32,Font=label});sheet.Controls.Add(right,1,0);
        var bar=Toolbar();bar.Dock=DockStyle.Bottom;bar.Padding=new Padding(0,12,0,0);
        Action<bool> save=html=>{
            using(var dialog=new SaveFileDialog{FileName="WhereError-匿名复盘",DefaultExt=html?"html":"png",Filter=html?"离线页面|*.html":"PNG 图片|*.png"}){
                if(dialog.ShowDialog(view)!=DialogResult.OK)return;
                if(html)File.WriteAllText(dialog.FileName,data.Html(),Recorder.Utf8);
                else using(var image=data.Image())image.Save(dialog.FileName,System.Drawing.Imaging.ImageFormat.Png);
            }
        };
        var export=Command("导出匿名 HTML",()=>save(true),true);export.Name="exportRecap";
        var mini=Command("本地解析转储",()=>{});mini.Visible=false;
        mini.Click+=async(o,e)=>{
            if(data.dump==null)return;
            mini.Enabled=false;
            try{
                var report=await Task.Run(()=>DumpReader.Analyze(data.dump));
                if(!view.IsDisposed){details.Text=report+"\r\n\r\n"+details.Text;details.Select(0,0);}
            }catch(Exception){if(!view.IsDisposed){details.Text="未能读取小转储，请检查访问权限和调试组件。\r\n"+details.Text;mini.Enabled=true;}}
        };
        bar.Controls.AddRange(new Control[]{export,Command("保存匿名长图",()=>save(false)),mini,
            new Label{AutoSize=true,Margin=new Padding(6,9,0,0),ForeColor=t.TextMuted,Text="仅导出类别、相对时间、指标与通用建议"}});
        bar.Enabled=false;
        view.Controls.AddRange(new Control[]{sheet,card,intro,top,bar});
        view.Shown+=async(o,e)=>{
            try{
                if(preview==null)await Task.Run(()=>data.Load(root,live));
                if(view.IsDisposed)return;
                ready=true;details.Text=data.Summary();mini.Visible=data.dump!=null;
                hint=data.points.Count==0?"未保留该时段的采样，横线表示缺失。":data.points.Count+" 个采样点    ·    移动鼠标查看读数    ·    峰值按故障前 → 故障后排列";
                cursor.Text=hint;graph.Invalidate();bar.Enabled=true;
            }catch(Exception){if(!view.IsDisposed)cursor.Text="现场读取不完整，无法生成复盘。";}
        };
        FadeIn(view);return view;
    }
    string[] riskLines=new string[0],trendLines=new string[0];
    Button riskButton;
    void RiskCaption(){
        bool quiet=RiskReview.Muted(Tracking.Folder);
        int n=trendLines.Length+riskLines.Count(RiskReview.Alert);
        riskButton.Text=quiet?"趋势 · 静默":n==0?"风险趋势":"风险趋势 · "+n;
        ((FlatActionButton)riskButton).Variant=n>0 && !quiet?ActionStyle.Primary:ActionStyle.Secondary;
    }
    internal Form RiskWindow(string folder,string[] trends,string[] storage){
        var t=Theme;var view=ReviewShell("风险趋势");
        var font=UiTheme.Type(22,true);view.Disposed+=(o,e)=>font.Dispose();
        var header=new Label{Text="风险趋势",Font=font,Dock=DockStyle.Top,Height=42};
        var note=new Label{Text="根据现有记录统计，使用时长、日志覆盖和清理都会影响次数。静默期间仍保留检查结果。",
            Dock=DockStyle.Top,Height=38,ForeColor=t.TextMuted,AutoEllipsis=true};
        var grid=Grid(2);grid.AutoSize=false;grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,43));grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,57));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var left=new ReportReader(t,"近 6 天   /   重复问题",trends.Length==0?"暂无达到提示条件的重复问题。\r\n\r\n近三天至少出现 3 次，比前三天至少多 3 次且达到两倍时提示。":string.Join("\r\n\r\n",trends));
        var right=new ReportReader(t,"磁盘与设备   /   最近检查",storage.Length==0?"尚未取得可用检查结果。":string.Join("\r\n\r\n",storage.OrderByDescending(RiskReview.Alert)));
        left.Dock=right.Dock=DockStyle.Fill;left.Margin=new Padding(0,0,7,0);right.Margin=new Padding(7,0,0,0);
        grid.Controls.Add(left,0,0);grid.Controls.Add(right,1,0);
        var bar=Toolbar();bar.Dock=DockStyle.Bottom;bar.Padding=new Padding(0,12,0,0);
        Button mute=null;
        Func<string> caption=()=>RiskReview.Muted(folder)?"恢复首页提醒":"静默提醒 7 天";
        mute=Command(caption(),()=>{RiskReview.Toggle(folder);mute.Text=caption();});mute.Name="muteRisk";
        bar.Controls.Add(mute);bar.Controls.Add(Command("查看最近问题",()=>{view.DialogResult=DialogResult.OK;view.Close();},true));
        view.Controls.AddRange(new Control[]{grid,note,header,bar});FadeIn(view);return view;
    }
}
