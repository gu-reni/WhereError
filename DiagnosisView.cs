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
    readonly FlatActionButton pack=new FlatActionButton{Text="导出故障包…"};
    readonly EvidenceCard evidence=new EvidenceCard(false),boundary=new EvidenceCard(true);
    internal readonly RoundedPanel Chart=new RoundedPanel();
    string file,content;
    internal DiagnosisView(){
        Dock=DockStyle.Fill;DoubleBuffered=true;
        banner.Controls.AddRange(new Control[]{category,title,summary,pack,copy});
        Controls.AddRange(new Control[]{banner,Chart,evidence,boundary});
        pack.Click+=(o,e)=>{
            try{FaultPackage.Preview(FindForm(),file,content,(FaultChart.Plot)Chart.Tag,Chart.Controls.OfType<ComboBox>().Select(c=>c.Text).FirstOrDefault());}
            catch(Exception ex){MessageBox.Show(FindForm(),ex.Message,"故障包生成失败");}
        };
        copy.Click+=(o,e)=>{
            try{Clipboard.SetText(content);copy.Text="已复制";}
            catch(System.Runtime.InteropServices.ExternalException){MessageBox.Show(FindForm(),"剪贴板正忙，请再试一次。");}
        };
    }
    int P(int n){return UiTheme.Px(this,n);}
    protected override void OnLayout(LayoutEventArgs e){
        base.OnLayout(e);
        if(banner==null || Width<250)return;
        int w=ClientRectangle.Width,h=ClientRectangle.Height,gap=P(12),top=P(116),bottom=Math.Min(P(138),Math.Max(P(92),h/4));
        int split=(int)((w-gap)*.574);
        banner.Bounds=new Rectangle(0,0,w,top);
        category.Location=new Point(P(18),P(11));
        title.Bounds=new Rectangle(P(18),P(39),w-P(280),P(27));
        summary.Bounds=new Rectangle(P(18),P(69),w-P(36),P(40));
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
        category.Text=title.Text.Contains(" ＋ ")?"多项线索":title.Text.StartsWith("软件")?"应用长帧":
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
        internal string Body {set{body.Text=value;body.Select(0,0);}}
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
