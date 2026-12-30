using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

internal sealed class DiagnosisView : Panel {
    readonly RoundedPanel banner=new RoundedPanel();
    readonly PillLabel category=new PillLabel{Font=UiTheme.Type(11.5f,true)};
    readonly Label title=new Label{AutoEllipsis=true,Font=UiTheme.Type(15,true)};
    readonly Label summary=new Label{AutoEllipsis=true,Font=UiTheme.Type(12)};
    readonly FlatActionButton copy=new FlatActionButton{Variant=ActionStyle.Primary};
    readonly FlatActionButton verify=new FlatActionButton{Text="验证这个判断"};
    readonly FlatActionButton pack=new FlatActionButton{Text="导出故障包…"};
    readonly EvidenceCard evidence=new EvidenceCard(false),boundary=new EvidenceCard(true);
    internal readonly RoundedPanel Chart=new RoundedPanel();
    string file,content;
    internal DiagnosisView(){
        Dock=DockStyle.Fill;DoubleBuffered=true;
        banner.Controls.AddRange(new Control[]{category,title,summary,pack,copy,verify});
        Controls.AddRange(new Control[]{banner,Chart,evidence,boundary});
        verify.Click+=(o,e)=>Verify();
        pack.Click+=(o,e)=>{
            try{FaultPackage.Preview(FindForm(),file,content,(FaultChart.Plot)Chart.Tag,Chart.Controls.OfType<ComboBox>().Select(c=>c.Text).FirstOrDefault());}
            catch(Exception ex){MessageBox.Show(FindForm(),ex.Message,"故障包生成失败");}
        };
        copy.Click+=(o,e)=>{
            try{Clipboard.SetText(content);copy.Text="已复制";}
            catch(System.Runtime.InteropServices.ExternalException){MessageBox.Show(FindForm(),"剪贴板正忙，请再试一次。");}
        };
    }
    void Verify(){
        var line=content.Split('\n').FirstOrDefault(l=>l.StartsWith("应用帧提交波动　"));
        if(line==null)return;
        string app=line.Substring("应用帧提交波动　".Length).Split(new[]{"（PID "},StringSplitOptions.None)[0].Trim();
        if(app.Length==0 || app.IndexOfAny(new[]{'\t','\r','\n'})>=0)return;
        var options=Bottleneck.Candidates(content).Select(c=>c.Split('｜')[4]).Concat(new[]{
            "关闭高内存后台应用","暂停后台下载","降低纹理质量","改善散热后对照频率","重复进入同一地图","关闭浏览器"}).Distinct().ToArray();
        using(var form=new Form{Text="验证这个判断 · "+app,ClientSize=new Size(P(500),P(267)),StartPosition=FormStartPosition.CenterParent,
            FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,Font=Font}){
            var choice=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Bounds=new Rectangle(P(18),P(58),P(462),P(34))};
            choice.Items.AddRange(options);choice.SelectedIndex=0;
            var when=new DateTimePicker{Format=DateTimePickerFormat.Custom,CustomFormat="yyyy-MM-dd HH:mm:ss",Bounds=new Rectangle(P(18),P(100),P(230),P(32))};
            var deep=new CheckBox{Text="同时开启 5 分钟深度诊断（需管理员确认）",Bounds=new Rectangle(P(18),P(184),P(460),P(28))};
            form.Controls.Add(deep);
            var save=new FlatActionButton{Text="保存复测标记",Bounds=new Rectangle(P(326),P(220),P(154),P(38)),Variant=ActionStyle.Primary};
            form.Controls.AddRange(new Control[]{choice,when,save,
                new Label{Text="选择已完成的一项改变和实际变更时间。保存会新增此游戏的复测记录。",Bounds=new Rectangle(P(18),P(10),P(462),P(46))},
                new Label{Text="仅记录，不修改系统。回到相同场景，前后各积累 10 个有效窗口后，在「游戏与修复追踪」查看同模式对比。",Bounds=new Rectangle(P(18),P(136),P(462),P(48))}});
            save.Click+=(o,e)=>{
                if(when.Value>DateTime.Now){MessageBox.Show(form,"请选择已经发生的变更时间。");return;}
                try{Tracking.Repair(app,when.Value,choice.Text,"待验证");form.DialogResult=DialogResult.OK;}
                catch(Exception ex){MessageBox.Show(form,ex.Message,"标记未保存");}
            };
            if(form.ShowDialog(FindForm())==DialogResult.OK){
                verify.Text="已标记复测";
                if(deep.Checked){
                    var dashboard=Application.OpenForms.OfType<Dashboard>().FirstOrDefault();
                    if(dashboard!=null)dashboard.Retest();
                }
            }
        }
    }
    int P(int n){return UiTheme.Px(this,n);}
    protected override void OnLayout(LayoutEventArgs e){
        base.OnLayout(e);
        if(banner==null || Width<250)return;
        int w=ClientRectangle.Width,h=ClientRectangle.Height,gap=P(12),top=P(116),bottom=Math.Min(P(138),Math.Max(P(92),h/4));
        int split=(int)((w-gap)*.574);
        banner.Bounds=new Rectangle(0,0,w,top);
        category.Location=new Point(P(18),P(11));
        title.Bounds=new Rectangle(P(18),P(39),Math.Max(1,w-P(verify.Visible?405:280)),P(27));
        summary.Bounds=new Rectangle(P(18),P(69),w-P(36),P(40));
        verify.Bounds=new Rectangle(w-P(381),P(25),P(116),P(34));
        pack.Bounds=new Rectangle(w-P(257),P(25),P(116),P(34));
        copy.Bounds=new Rectangle(w-P(133),P(25),P(116),P(34));
        Chart.Bounds=new Rectangle(0,top+gap,w,Math.Max(1,h-top-bottom-2*gap));
        evidence.Bounds=new Rectangle(0,h-bottom,split,bottom);
        boundary.Bounds=new Rectangle(split+gap,h-bottom,w-split-gap,bottom);
    }
    internal void Apply(){
        var t=UiPaint.Palette(this);
        BackColor=t.CanvasBg;banner.BackColor=Chart.BackColor=t.Surface;
        banner.Edge=Chart.Edge=t.Border;banner.Stripe=t.Warn;
        category.BackColor=t.Surface;category.ForeColor=t.Warn;category.Fill=t.WarnBg;
        title.ForeColor=t.TextPrimary;summary.ForeColor=t.TextSecondary;
        evidence.Apply(t);boundary.Apply(t);
        foreach(Control c in Chart.Controls){
            c.BackColor=c is ComboBox?t.SurfaceSub:t.Surface;c.ForeColor=t.TextPrimary;
            var badge=c as PillLabel;
            if(badge!=null){badge.ForeColor=t.Danger;badge.Fill=t.DangerBg;}
        }
        Invalidate(true);
    }
    internal void Bind(string path,string text){
        file=path;content=text;
        copy.Text=FaultChart.Daily(path) || GameArchive.IsGame(path)?"复制本次记录":"复制完整报告";
        copy.Enabled=pack.Enabled=!string.IsNullOrEmpty(text);
        string kind;
        var lines=ReportBrief.Read(text,false,out kind).Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
        title.Text=kind.Replace("本次归因　","");
        category.Text=title.Text.Contains(" ＋ ")?"多项线索":title.Text.StartsWith("软件")?"应用长帧":title.Text.StartsWith(ProcessTraffic.Short)?"短停顿":
            title.Text.StartsWith(PagingEvidence.Pressure)?"内存压力":title.Text.StartsWith(PagingEvidence.Storage)?"存储等待":
            title.Text.StartsWith("进程")?"进程争用":title.Text.StartsWith("本机原因")?"本机接口":title.Text=="原因未定"?"证据不足":"网络波动";
        int divider=Array.IndexOf(lines,"现场证据");
        var findings=lines.Skip(1).TakeWhile(l=>l!="现场证据" && !l.StartsWith("厂商服务端")).ToArray();
        summary.Text=string.Join("  ",findings.Where(l=>!l.StartsWith("进程对照")));
        var facts=lines.Skip(divider<0?lines.Length:divider+1).Where(l=>!l.StartsWith("厂商服务端"))
            .Concat(findings.Where(l=>l.StartsWith("进程对照")));
        evidence.Body=string.Join("\r\n",facts.DefaultIfEmpty("报告中没有额外的现场证据。"));
        var limits=findings.Where(l=>!l.StartsWith("进程对照")).SelectMany(l=>l.Split('。'))
            .Where(l=>new[]{"未定","未确定","无法","尚不能","不能证实","不足","尚未","不能确认"}.Any(l.Contains)).Select(l=>l+"。");
        boundary.Body=string.Join("\r\n",limits.Concat(lines.Where(l=>l.StartsWith("厂商服务端"))));
        var candidates=Bottleneck.Candidates(text);
        verify.Visible=GameArchive.IsGame(path) && text.Contains("应用帧提交波动　") && text.Contains("（PID ");
        verify.Text="验证这个判断";
        if(candidates.Length>0){
            var items=candidates.Select(c=>c.Split('｜')).ToArray();
            category.Text="初判 · "+(Tracking.Modes.FirstOrDefault(m=>text.Contains("采样模式　"+m))??(text.Contains("采样模式　深度")?"深度":"历史"));
            title.Text=Bottleneck.Summary(text);
            summary.Text=string.Join("\r\n",items.Select(p=>p[2]+"。"+p[3]+"。复测："+p[4]));
            var later=text.Split('\n').Where(l=>l.StartsWith("后续内存对照　") || l.StartsWith("整卡通道 ") || l.StartsWith("显卡对照　"));
            evidence.Body=string.Join("\r\n",items.Select(p=>p[1]+"　"+p[2]).Concat(facts));
            boundary.Body=string.Join("\r\n",later.Concat(items.Select(p=>p[3]+"。建议"+p[4]+"。")).Concat(limits));
        }
        string storage=text.Split('\n').FirstOrDefault(l=>l.StartsWith("存储线索　"));
        if(storage!=null){
            boundary.Body=storage.Trim()+"\r\n"+boundary.Body;
            if(candidates.Length==0 && storage.Contains("#"))summary.Text=storage;
        }
        string selected=Chart.Controls.OfType<ComboBox>().Select(c=>c.Text).FirstOrDefault();
        FaultChart.Show(Chart,path,text);
        var choice=Chart.Controls.OfType<ComboBox>().FirstOrDefault();
        if(choice!=null && selected!=null && choice.Items.Contains(selected))choice.SelectedItem=selected;
        Apply();PerformLayout();
    }

    sealed class EvidenceCard : RoundedPanel {
        readonly bool secondary;
        readonly Label heading;
        readonly TextBox body;
        internal string Body {get{return body.Text;}set{body.Text=value;body.Select(0,0);}}
        internal EvidenceCard(bool note){
            secondary=note;
            heading=new Label{Text=note?"证据边界说明":"现场证据",Font=UiTheme.Type(13.5f,true),Dock=DockStyle.Top};
            body=new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,BorderStyle=BorderStyle.None,
                ScrollBars=ScrollBars.Vertical,Font=UiTheme.Type(12),TabStop=false};
            Controls.Add(body);Controls.Add(heading);
        }
        internal void Apply(UiTheme t){
            Padding=new Padding(UiTheme.Px(this,14),UiTheme.Px(this,10),UiTheme.Px(this,12),UiTheme.Px(this,8));
            heading.Height=UiTheme.Px(this,27);heading.ForeColor=t.TextPrimary;
            body.ForeColor=secondary?t.TextMuted:t.TextSecondary;
            Edge=secondary?Color.Empty:t.Border;BackColor=body.BackColor=secondary?t.SurfaceSub:t.Surface;
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            if(secondary)using(var pen=new Pen(UiPaint.Palette(this).BorderStrong){DashStyle=DashStyle.Dash})
                e.Graphics.DrawRectangle(pen,2,2,Width-5,Height-5);
        }
    }
}

internal sealed partial class Dashboard {
    internal void Retest(){Change("deep5");}
    Action refreshDiagnosis;
    Panel BuildDiagnosis(string root){
        string dir=root??Recorder.DefaultRoot;
        var page=new Panel{Dock=DockStyle.Fill,Padding=new Padding(24,18,24,18)};
        var viewer=new DiagnosisView();
        var bar=Toolbar();
        var reports=Choice();reports.Width=300;reports.DropDownWidth=500;reports.AccessibleName="卡顿报告";
        var incidentsBox=Choice();incidentsBox.Width=200;incidentsBox.DropDownWidth=460;incidentsBox.AccessibleName="本次记录";
        var empty=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter};
        string[] files=new string[0];ReportEpisodes sections=new ReportEpisodes("","");
        string active=null;
        DateTime stamp=DateTime.MinValue;
        var details=Command("打开完整报告",()=>{if(active!=null)ReadReport(active,false,incidentsBox.SelectedIndex,GameArchive.IsGame(active)?incidentsBox.Text:null);});
        bar.Controls.AddRange(new Control[]{reports,incidentsBox,details});
        page.Controls.Add(viewer);page.Controls.Add(empty);page.Controls.Add(bar);
        bool changing=false;
        incidentsBox.SelectedIndexChanged+=(o,e)=>{
            if(incidentsBox.SelectedIndex>=0)viewer.Bind(active,sections[incidentsBox.SelectedIndex]);
        };
        Action load=()=>{
            if(changing)return;
            int i=reports.SelectedIndex;
            string path=i<0?null:files[i];
            try{
                var updated=path==null?DateTime.MinValue:File.GetLastWriteTimeUtc(path);
                if(active==path && stamp==updated && sections.Count>0)return;
                string previous=active==path && (incidentsBox.SelectedIndex>0 || GameArchive.IsGame(path))?incidentsBox.Text:null;
                active=path;stamp=updated;
                string raw=path==null?"":RunReports.Read(path);
                sections=new ReportEpisodes(path??"",raw);
                viewer.Visible=details.Enabled=sections.Count>0;empty.Visible=sections.Count==0;
                empty.Text="暂无卡顿记录。检测到异常后可在这里查看诊断和曲线。";
                incidentsBox.Items.Clear();
                incidentsBox.Items.AddRange(sections.labels);
                incidentsBox.Visible=sections.Count>1;
                if(sections.Count>0)incidentsBox.SelectedIndex=previous==null?0:Math.Max(0,incidentsBox.Items.IndexOf(previous));
            }catch(Exception ex){
                if(!(ex is IOException || ex is UnauthorizedAccessException))throw;
                sections=new ReportEpisodes("","");empty.Visible=true;viewer.Visible=details.Enabled=false;empty.Text=ex.Message;
            }
        };
        reports.SelectedIndexChanged+=(o,e)=>load();
        refreshDiagnosis=()=>{
            string folder=Path.Combine(dir,"reports",StutterReports.Folder);
            var paths=ReportFiles.Reports(dir).Where(p=>string.Equals(Path.GetDirectoryName(p),folder,StringComparison.OrdinalIgnoreCase)).OrderByDescending(FaultChart.Occurred).ToArray();
            var captions=paths.Select(FaultChart.ArchiveCaption).ToArray();
            if(!paths.SequenceEqual(files) || !reports.Items.Cast<string>().SequenceEqual(captions)){
                changing=true;
                int keep=reports.SelectedIndex>0 || incidentsBox.SelectedIndex>0?Array.IndexOf(paths,active):0;
                files=paths;reports.Items.Clear();reports.Items.AddRange(captions);
                if(paths.Length>0)reports.SelectedIndex=Math.Max(0,keep);
                changing=false;
            }
            load();
        };
        var refreshPage=refreshDiagnosis;
        page.VisibleChanged+=(o,e)=>{
            if(!page.Visible)return;
            try{refreshPage();}
            catch(Exception ex){
                if(!(ex is IOException || ex is UnauthorizedAccessException))throw;
                empty.Text=ex.Message;empty.Visible=true;viewer.Visible=details.Enabled=false;
            }
        };
        page.Disposed+=(o,e)=>{if(refreshDiagnosis==refreshPage)refreshDiagnosis=null;};
        return page;
    }
}
