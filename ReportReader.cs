using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

// Local presentation only. Exports and copies continue to use the original text.
internal sealed class ReportReader : UserControl {
    readonly UiTheme theme;
    readonly RichTextBox text;
    readonly ReportPane pane;
    readonly Label summary;
    readonly ListBox outline;
    readonly Font titleFont=UiTheme.Type(19,true),headingFont=UiTheme.Type(15,true),bodyFont=UiTheme.Type(14);
    readonly List<int> starts=new List<int>();
    readonly Panel rail,accent;
    bool updating;
    internal ReportReader(UiTheme t,string heading,string value){
        theme=t;BackColor=t.CanvasBg;ForeColor=t.TextPrimary;Dock=DockStyle.Fill;Name="reportReader";
        var top=new Panel{Dock=DockStyle.Top,Height=64,Padding=new Padding(16,6,10,6),BackColor=t.Surface};
        var title=new Label{Text=heading,Font=titleFont,Dock=DockStyle.Top,Height=28,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,UseMnemonic=false};
        summary=new Label{ForeColor=t.TextMuted,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
        accent=new Panel{BackColor=t.AccentTeal,Width=4,Height=40,Location=new Point(0,11)};
        top.Controls.Add(summary);top.Controls.Add(title);top.Controls.Add(accent);
        rail=new Panel{Width=196,Dock=DockStyle.Left,Padding=new Padding(8,16,8,12),BackColor=t.SurfaceSub};
        outline=new ListBox{BorderStyle=BorderStyle.None,AccessibleName="段落导航",Name="outline",DrawMode=DrawMode.OwnerDrawFixed,
            Dock=DockStyle.Fill,IntegralHeight=false,BackColor=t.SurfaceSub,ForeColor=t.TextSecondary,ItemHeight=36};
        outline.DrawItem+=DrawSection;
        outline.SelectedIndexChanged+=(o,e)=>{
            int i=outline.SelectedIndex;
            if(updating || i<0 || i>=starts.Count)return;
            pane.Jump(starts[i]);text.Select(starts[i],0);text.ScrollToCaret();
        };
        rail.Controls.Add(outline);
        var page=new Panel{Dock=DockStyle.Fill,BackColor=t.Surface,Padding=new Padding(23,17,10,15)};
        text=new RichTextBox{Dock=DockStyle.Fill,Name="formattedReport",ReadOnly=true,DetectUrls=false,BorderStyle=BorderStyle.None,
            BackColor=t.Surface,ForeColor=t.TextSecondary,Font=bodyFont,AccessibleName=heading,ScrollBars=RichTextBoxScrollBars.Vertical};
        pane=new ReportPane(text);page.Controls.Add(pane);Controls.Add(page);Controls.Add(rail);Controls.Add(top);
        Resize+=(o,e)=>LayoutRail();
        SetReport(value);
    }
    void LayoutRail(){
        rail.Visible=starts.Count>1 && Width>=UiTheme.Px(this,590);
        outline.ItemHeight=UiTheme.Px(this,36);
    }
    void DrawSection(object sender,DrawItemEventArgs e){
        if(e.Index<0 || e.Index>=outline.Items.Count)return;
        bool active=(e.State&DrawItemState.Selected)!=0;
        var r=Rectangle.Inflate(e.Bounds,-2,-2);var g=e.Graphics;UiPaint.Begin(g);
        using(var brush=new SolidBrush(theme.SurfaceSub))g.FillRectangle(brush,e.Bounds);
        if(active)UiPaint.Box(g,r,6,UiTheme.Over(theme.AccentTealSoft,theme.SurfaceSub));
        UiPaint.Caption(g,(string)outline.Items[e.Index],Font,Rectangle.Inflate(r,-9,0),active?theme.AccentTeal:theme.TextSecondary,true);
        if((e.State&DrawItemState.Focus)!=0)e.DrawFocusRectangle();
    }
    static string LabelFor(string line){
        string name=line.Trim(' ','　','—','-','【','】');
        int cut=name.IndexOfAny(new[]{'　','：','\t'});
        if(cut>1 && cut<=18)name=name.Substring(0,cut);
        return name.Length>22?name.Substring(0,21)+"…":name;
    }
    internal void SetReport(string raw){
        int first=text.IsHandleCreated?text.GetCharIndexFromPosition(new Point(2,2)):0;
        updating=true;outline.BeginUpdate();
        try{
            bool limited=raw.Length>128*1024;
            string body=(limited?raw.Substring(0,128*1024):raw).Replace("\r\n","\n").Replace('\r','\n');
            string[] lines=body.Split('\n');
            starts.Clear();outline.Items.Clear();
            text.Text=body;
            text.SelectAll();text.SelectionFont=bodyFont;text.SelectionColor=theme.TextSecondary;
            int pos=0;
            for(int i=0;i<lines.Length && starts.Count<48;i++){
                var line=lines[i];string clean=line.Trim();
                if(clean.Length>0 && (starts.Count==0 || i>0 && lines[i-1].Trim().Length==0 || clean.StartsWith("——"))){
                    string label=LabelFor(clean);
                    if(label.Length>0){
                        starts.Add(pos);outline.Items.Add(label);
                        int length=line.IndexOf('　');
                        text.Select(pos,length>1 && length<24?length:Math.Min(100,line.Length));
                        text.SelectionFont=headingFont;
                        text.SelectionColor=line.StartsWith("关注　") || line.StartsWith("异常　")?theme.Warn:
                            starts.Count==1?theme.AccentTeal:theme.TextPrimary;
                    }
                }
                pos+=line.Length+1;
            }
            summary.Text=limited?"阅读预览仅显示前 128K 字符，完整内容请查看原文。":
                "本地记录    /    "+lines.Length+" 行"+(starts.Count>1 && Width>=UiTheme.Px(this,590)?"    ·    选择段落快速定位":"");
            if(starts.Count>0)outline.SelectedIndex=0;
            text.Select(Math.Min(first,text.TextLength),0);text.ScrollToCaret();
            LayoutRail();
        }finally{outline.EndUpdate();updating=false;}
    }
    protected override void Dispose(bool disposing){
        if(disposing){titleFont.Dispose();bodyFont.Dispose();headingFont.Dispose();}
        base.Dispose(disposing);
    }
}

internal sealed partial class Dashboard {
    // One short transition per dialog. Never animate dashboards hidden in the tray.
    internal static void FadeIn(Form form){
        form.Shown+=(s,e)=>{
            if(!form.Visible || form.Opacity!=1 || !SystemInformation.IsMenuAnimationEnabled ||
               SystemInformation.HighContrast || SystemInformation.TerminalServerSession)return;
            var clock=System.Diagnostics.Stopwatch.StartNew();
            var timer=new Timer{Interval=16};
            form.Opacity=.86;
            timer.Tick+=(sender,args)=>{
                if(form.IsDisposed || !form.Visible || clock.ElapsedMilliseconds>=150){
                    timer.Dispose();if(!form.IsDisposed)form.Opacity=1;return;
                }
                double rest=1-clock.ElapsedMilliseconds/150.0;
                form.Opacity=1-.14*rest*rest;
            };
            form.Disposed+=(sender,args)=>timer.Dispose();
            timer.Start();
        };
    }
    internal void StyleProblems(ListView list){
        var t=Theme;
        list.HeaderStyle=ColumnHeaderStyle.Nonclickable;
        list.OwnerDraw=true;
        var font=UiTheme.Type(12,true);
        var height=new ImageList{ImageSize=new Size(1,UiTheme.Px(this,35))};
        list.SmallImageList=height;
        list.Disposed+=(o,e)=>{height.Dispose();font.Dispose();};
        list.DrawColumnHeader+=(o,e)=>{
            using(var b=new SolidBrush(t.SurfaceSub))e.Graphics.FillRectangle(b,e.Bounds);
            UiPaint.Caption(e.Graphics,e.Header.Text,font,Rectangle.Inflate(e.Bounds,-8,0),t.TextMuted,true);
        };
        list.DrawItem+=(o,e)=>{};
        list.DrawSubItem+=(o,e)=>{
            bool chosen=e.Item.Selected;
            var bg=chosen?UiTheme.Over(t.AccentTealSoft,t.Surface):t.Surface;
            using(var b=new SolidBrush(bg))e.Graphics.FillRectangle(b,e.Bounds);
            if(chosen && e.ColumnIndex==0)using(var b=new SolidBrush(t.AccentTeal))
                e.Graphics.FillRectangle(b,e.Bounds.Left,e.Bounds.Top,3,e.Bounds.Height);
            var ink=chosen && e.ColumnIndex<=2?t.AccentTeal:e.ColumnIndex>=3?t.TextMuted:t.TextPrimary;
            UiPaint.Caption(e.Graphics,e.SubItem.Text,e.ColumnIndex==0?font:list.Font,Rectangle.Inflate(e.Bounds,-8,0),ink,true);
        };
    }
}
