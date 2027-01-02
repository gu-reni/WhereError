using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Dashboard {
    sealed class ReviewGraph : Panel {
        internal ReviewGraph(){DoubleBuffered=true;SetStyle(ControlStyles.Selectable,true);}
        protected override bool IsInputKey(Keys key){
            return (key&Keys.KeyCode)==Keys.Left || (key&Keys.KeyCode)==Keys.Right || (key&Keys.KeyCode)==Keys.Enter || base.IsInputKey(key);
        }
    }
    Form ReviewShell(string title){
        return new Form{Text=title+" · WhereError",Size=new Size(990,738),MinimumSize=new Size(835,630),Font=Font,Icon=Icon,
            Padding=new Padding(22),AutoScaleMode=AutoScaleMode.Dpi,AutoScaleDimensions=new SizeF(96,96),
            StartPosition=FormStartPosition.CenterParent,ForeColor=Theme.TextPrimary,BackColor=Theme.CanvasBg};
    }
    internal Form RecapWindow(string root,ProblemFact f,bool live,Recap preview=null,ProblemFact[] earlier=null){
        var t=Theme;var view=ReviewShell("故障复盘");
        view.Size=new Size(1080,Math.Min(800,Screen.FromControl(this).WorkingArea.Height));
        var data=preview??new Recap(f);
        var title=UiTheme.Type(21,true);var label=UiTheme.Type(14,true);
        view.Disposed+=(o,e)=>{title.Dispose();label.Dispose();};
        var top=new Label{Text=f.kind+"   /   "+f.app,Font=title,UseMnemonic=false,Dock=DockStyle.Top,Height=38,AutoEllipsis=true};
        var intro=new Label{Text=f.At.ToString("yyyy-MM-dd HH:mm:ss")+"     ·     "+EvidenceGrade.For(f)+"     ·     "+EvidenceGrade.Explain(EvidenceGrade.For(f)),
            Dock=DockStyle.Top,Height=35,AutoEllipsis=true,ForeColor=t.TextMuted};
        var card=new RoundedPanel{Dock=DockStyle.Top,Height=236,BackColor=t.Surface,Edge=t.Border,Padding=new Padding(18,12,18,10)};
        var cursor=new Label{Dock=DockStyle.Bottom,Height=28,TextAlign=ContentAlignment.MiddleCenter,ForeColor=t.TextMuted,Text="正在读取现场…"};
        var graph=new ReviewGraph{TabStop=true,Dock=DockStyle.Fill,BackColor=t.Surface,AccessibleName="事发前五分钟至后一分钟。左右键移动，回车回到故障点"};
        var chartTitle=new Label{Dock=DockStyle.Top,Font=label,Height=29,Text="现场回放     /     峰值对照",ForeColor=t.TextPrimary};
        bool ready=false,zoom=false;double selected=0;
        var moments=Choice("时间轴 · 选择现场事件");moments.Name="sceneMoments";moments.DropDownWidth=485;
        moments.Width=280;moments.Dock=DockStyle.Right;
        var strip=new Panel{Dock=DockStyle.Top,Height=36};
        chartTitle.Dock=DockStyle.Fill;strip.Controls.Add(chartTitle);strip.Controls.Add(moments);
        graph.Paint+=(o,e)=>{
            if(!ready)return;
            var g=e.Graphics;int w=graph.Width,h=graph.Height;
            if(w<100 || h<60)return;
            using(var cpu=new SolidBrush(t.AccentTeal))using(var mem=new SolidBrush(t.AccentBlue))using(var muted=new SolidBrush(t.TextMuted)){
                g.DrawString("CPU    "+data.Compare(Recap.Cpu),label,cpu,0,0);
                g.DrawString("内存提交率    "+data.Compare(Recap.Memory),label,mem,w*.55f,0);
                data.Plot(g,new Rectangle(4,30,w-8,h-57),t.Border,t.AccentTeal,t.AccentBlue,t.Warn,zoom);
                using(var dot=new SolidBrush(t.Warn))foreach(var mark in moments.Items.OfType<SceneSignals.Mark>()){
                    if(zoom && mark.seconds< -60)continue;
                    float x=4+(float)((w-8)*(mark.seconds+(zoom?60:300))/(zoom?120:360));
                    g.FillEllipse(dot,x-3,h-33,6,6);
                }
                if(zoom)g.DrawString("−60 s",Font,muted,0,h-24);
                else for(int i=0;i<5;i++)g.DrawString("−"+(5-i)+" min",Font,muted,i*(w-8)/6,h-24);
                g.DrawString("故障点",Font,muted,(zoom?(w-8)/2:5*(w-8)/6)-18,h-24);
                if(selected!=0 || graph.Focused)using(var pen=new Pen(t.TextMuted)){
                    int x=4+(int)((w-8)*(selected+(zoom?60:300))/(zoom?120:360));
                    g.DrawLine(pen,x,30,x,h-27);
                }g.DrawString("+60 s",Font,muted,w-54,h-24);
            }
        };
        graph.Resize+=(o,e)=>graph.Invalidate();
        string hint="";
        Action<double> seek=position=>{
            if(!ready)return;
            if(data.points.Count==0){selected=position;graph.Invalidate();return;}
            double seconds=selected=Math.Max(zoom?-60:-300,Math.Min(60,position));graph.Invalidate();
            var s=data.points.OrderBy(x=>Math.Abs((x.utc-f.occurred)/1e7-seconds)).First();
            double offset=(s.utc-f.occurred)/1e7;
            Func<string,string> value=key=>{var n=Recap.Value(s,key);return n.HasValue?n.Value.ToString("0.##")+"%":"—";};
            var gpu=EvidenceReview.Gpu(s);cursor.Text=Math.Abs(offset-seconds)>4?"此处没有可用样本":offset.ToString("+0.0;-0.0;0")+" 秒     CPU  "+value(Recap.Cpu)+"     内存提交率  "+value(Recap.Memory)+"     GPU  "+(gpu.HasValue?gpu.Value.ToString("0.#")+"%":"—")+"     DPC  "+value(Recap.Dpc)+"     ISR  "+value(Recap.Isr);
        };
        graph.MouseMove+=(o,e)=>seek((zoom?120.0:360.0)*(e.X-4)/Math.Max(1,graph.Width-8)-(zoom?60:300));
        graph.MouseDown+=(o,e)=>graph.Focus();
        graph.KeyDown+=(o,e)=>{
            if(e.KeyCode==Keys.Left || e.KeyCode==Keys.Right || e.KeyCode==Keys.Enter){
                seek(e.KeyCode==Keys.Enter?0:selected+(e.KeyCode==Keys.Left?-1:1)*(e.Shift?10:1));e.Handled=true;
            }
        };
        graph.GotFocus+=(o,e)=>seek(selected);
        graph.MouseLeave+=(o,e)=>{if(!graph.Focused){selected=0;graph.Invalidate();cursor.Text=hint;}};
        card.Controls.AddRange(new Control[]{graph,cursor,strip});
        var sheet=Grid(2);sheet.AutoSize=false;sheet.Padding=new Padding(0,12,0,0);
        sheet.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,40));sheet.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,60));
        sheet.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var left=new RoundedPanel{Dock=DockStyle.Fill,Margin=new Padding(0,0,7,0),BackColor=t.Surface,Edge=t.Border,Padding=new Padding(16)};
        var choose=Choice();choose.BackColor=t.SurfaceSub;choose.ForeColor=t.TextPrimary;choose.FlatStyle=FlatStyle.Flat;choose.Dock=DockStyle.Top;choose.Name="clue";choose.AccessibleName="按线索强度排序";choose.DropDownWidth=420;
        var explain=OutputBox();explain.TabStop=false;explain.BackColor=t.Surface;explain.ForeColor=t.TextSecondary;
        var body=new Panel{Dock=DockStyle.Fill,Padding=new Padding(0,12,0,0)};body.Controls.Add(explain);
        left.Controls.AddRange(new Control[]{body,choose,new Label{Dock=DockStyle.Top,Text="排查顺序   /   关联不代表因果",Font=label,Height=32,ForeColor=t.AccentTeal}});
        sheet.Controls.Add(left,0,0);
        var details=OutputBox();details.BackColor=t.Surface;details.ForeColor=t.TextSecondary;details.Name="recapDetails";
        var right=new RoundedPanel{Dock=DockStyle.Fill,Margin=new Padding(7,0,0,0),BackColor=t.Surface,Edge=t.Border,Padding=new Padding(16)};
        right.Controls.Add(details);right.Controls.Add(new Label{Dock=DockStyle.Top,Text="设备稳定性   /   温度、驱动与供电",Height=32,Font=label});sheet.Controls.Add(right,1,0);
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
        var zoomButton=Command("聚焦前后 60 秒",()=>{});
        moments.SelectedIndexChanged+=(o,e)=>{
            var mark=moments.SelectedItem as SceneSignals.Mark;
            if(mark==null)return;
            if(mark.seconds< -60 && zoom){zoom=false;zoomButton.Text="聚焦前后 60 秒";}
            seek(mark.seconds);graph.Focus();
        };
        zoomButton.Name="zoomReview";
        zoomButton.Click+=(o,e)=>{zoom=!zoom;zoomButton.Text=zoom?"回到六分钟":"聚焦前后 60 秒";seek(0);graph.Invalidate();};
        bar.Controls.AddRange(new Control[]{zoomButton,export,Command("保存匿名长图",()=>save(false)),mini,
            Command("离线手册",()=>{using(var guide=Handbook(f))guide.ShowDialog(view);}),Command("记录依据",()=>MessageBox.Show(view,f.source+"\r\n"+f.gap+"\r\n"+f.Next,"记录依据"))});
        bar.Enabled=false;
        view.Controls.AddRange(new Control[]{sheet,card,intro,top,bar});
        view.Shown+=async(o,e)=>{
            try{
                if(preview==null)await Task.Run(()=>data.Load(root,live));
                if(view.IsDisposed)return;
                var clues=preview==null?await Task.Run(()=>CaseReview.Load(root,data,earlier)):CaseReview.Combine(data,new Recap[0]);
                if(view.IsDisposed)return;
                choose.SelectedIndexChanged+=(a,b)=>{if(choose.SelectedIndex>=0)explain.Text=clues[choose.SelectedIndex].Body;};
                foreach(var clue in clues)choose.Items.Add(clue.Caption);
                choose.SelectedIndex=0;choose.TabIndex=0;graph.TabIndex=0;
                foreach(var item in SceneSignals.Timeline(data))moments.Items.Add(item);
                ready=true;details.Text=EvidenceReview.Devices(data);mini.Visible=data.dump!=null;
                hint=data.points.Count==0?"未保留该时段的采样，横线表示缺失。":data.points.Count+" 个采样点    ·    移动鼠标或用左右键查看读数    ·    峰值按故障前 → 故障后排列";
                cursor.Text=hint;graph.Invalidate();bar.Enabled=true;
                view.ActiveControl=choose;
                if(live && preview==null){
                    var power=await Task.Run(()=>EvidenceReview.Power());
                    if(!view.IsDisposed)details.Text+="\r\n\r\n当前设备   /   非历史状态\r\n"+power;
                }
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
