using System;
using System.Drawing;
using System.Windows.Forms;

internal sealed class OverviewBanner : FlatActionButton {
    internal bool Health,Attention;
    string note="";
    internal void Set(string title,string subtitle){
        Text=title;note=subtitle;AccessibleName=title+"，"+note;Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;UiPaint.Begin(g);var t=UiPaint.Palette(this);
        g.Clear(Parent.BackColor);
        Color ink=Health?(Attention?t.Warn:t.AccentTeal):t.Info;
        Color fill=Health?(Attention?t.WarnSurface:t.AccentTealSoft):t.InfoSurface;
        Color edge=Health?(Attention?t.WarnBorder:t.AccentTealBorder):t.InfoBorder;
        UiPaint.Box(g,ClientRectangle,Px(11),fill,hovered && Enabled?ink:edge);
        var icon=new Rectangle(Px(14),(Height-Px(30))/2,Px(30),Px(30));
        UiPaint.Box(g,icon,Px(9),Health?(Attention?t.WarnBg:t.AccentTealBorder):t.InfoBg);
        UiPaint.Icon(g,Health?(Attention?UiIcon.Warning:UiIcon.Health):UiIcon.Bolt,Rectangle.Inflate(icon,-Px(7),-Px(7)),ink);
        int x=Px(55),w=Width-Px(88);
        using(var f=UiTheme.Type(13,true))UiPaint.Caption(g,Text,f,new Rectangle(x,Height/2-Px(21),w,Px(21)),t.TextPrimary,true);
        using(var f=UiTheme.Type(11.5f))UiPaint.Caption(g,note,f,new Rectangle(x,Height/2,w,Px(21)),t.TextMuted,true);
        if(Enabled)using(var f=UiTheme.Type(20,true,true))UiPaint.Caption(g,"›",f,new Rectangle(Width-Px(33),0,Px(30),Height),ink);
        if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-5,-5),ink,Parent.BackColor);
    }
}

internal sealed class OverviewMetric : UiGraphic {
    readonly SparklineBox graph=new SparklineBox();
    readonly SlimProgressBar progress=new SlimProgressBar();
    readonly PillLabel badge=new PillLabel();
    readonly int index;
    string value="—",left="",right="";
    bool alert,available;
    internal OverviewMetric(string title,int column){
        Text=title;index=column;Dock=DockStyle.Fill;Margin=Padding.Empty;
        Controls.AddRange(new Control[]{graph,progress,badge});
        graph.Bars=index==2;badge.Font=UiTheme.Type(11,true);
    }
    internal void Set(string reading,string state,bool warning,string first,string second,double[] series,double fraction){
        value=reading;left=first;right=second;alert=warning;available=reading!="—";
        badge.Text=state;progress.Fraction=fraction;graph.Samples=series;
        AccessibleName=Text+" "+reading+Unit+"，"+state+"，"+first+"，"+second;
        PerformLayout();Invalidate();
    }
    string Unit {get{return available?(index==2?"项":"°C"):"";}}
    protected override void OnLayout(LayoutEventArgs e){
        base.OnLayout(e);
        if(badge==null || Width<10)return;
        int x=Px(16),w=Math.Max(1,Math.Min(Px(108),Width-Px(126)));
        badge.Bounds=new Rectangle(Width-x-badge.PreferredSize.Width,Px(12),badge.PreferredSize.Width,Px(21));
        graph.Bounds=new Rectangle(Width-w-x,Px(41),w,Px(38));
        progress.Bounds=new Rectangle(x,Height-Px(41),Math.Max(1,Width-2*x),Px(5));
    }
    protected override void Draw(Graphics g,UiTheme t){
        g.Clear(t.CanvasBg);UiPaint.Box(g,ClientRectangle,Px(11),t.Surface,t.Border);
        graph.BackColor=progress.BackColor=badge.BackColor=t.Surface;
        graph.ForeColor=progress.ForeColor=index==1?t.AccentBlue:t.AccentTeal;
        badge.ForeColor=alert?t.Warn:!available?t.TextMuted:index==2?t.AccentTeal:t.Ok;
        badge.Fill=alert?t.WarnBg:!available?t.SurfaceHover:index==2?t.AccentTealSoft:t.OkBg;
        int x=Px(16);
        using(var f=UiTheme.Type(13,true))UiPaint.Caption(g,Text,f,new Rectangle(x,Px(11),Width-2*x,Px(23)),t.TextSecondary,true);
        using(var f=UiTheme.Type(value.Length>4?25:31,true,true))
        using(var u=UiTheme.Type(14,true)){
            int w=TextRenderer.MeasureText(g,value,f,Size.Empty,TextFormatFlags.NoPadding).Width;
            UiPaint.Caption(g,value,f,new Rectangle(x,Px(37),w+2,Px(44)),t.TextPrimary,true);
            UiPaint.Caption(g,Unit,u,new Rectangle(x+w+Px(4),Px(52),Px(24),Px(24)),t.TextMuted,true);
        }
        using(var f=UiTheme.Type(11.5f)){
            int w=TextRenderer.MeasureText(g,right,f,Size.Empty,TextFormatFlags.NoPadding).Width+2;
            int y=Height-Px(31);
            UiPaint.Caption(g,left,f,new Rectangle(x,y,Math.Max(1,Width-2*x-w-Px(4)),Px(21)),t.TextMuted,true);
            UiPaint.Caption(g,right,f,new Rectangle(Width-x-w,y,w,Px(21)),t.TextMuted,true);
        }
    }
}

internal sealed class IncidentButton : FlatActionButton {
    internal string Stamp,Kind,Note,Path;
    internal static string Classify(string title){
        return title.Contains("整机")?"整机中断":title.Contains("启动失败")?"启动失败":title.Contains("无响应")?"无响应":title.Contains("崩溃")?"软件崩溃":
            title.Contains("网络")?"网络波动":title.Contains("游戏")?"游戏卡顿":"卡顿线索";
    }
    internal static void Colors(UiTheme t,string kind,out Color ink,out Color bg){
        ink=t.AccentTeal;bg=t.AccentTealSoft;
        switch(kind){
            case "网络":case "网络波动":ink=t.Info;bg=t.InfoBg;break;
            case "设备":case "性能":ink=t.Warn;bg=t.WarnBg;break;
            case "整机中断":ink=t.Danger;bg=t.DangerBg;break;
            case "启动失败":case "无响应":case "软件崩溃":ink=t.Warn;bg=t.WarnBg;break;
        }
    }
    internal void Bind(string stamp,string title,string note,string path){
        Stamp=stamp;Path=path;Note=note;
        Kind=Classify(title);
        Text=title;AccessibleName=stamp+" "+title+" "+note;
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;UiPaint.Begin(g);var t=UiPaint.Palette(this);
        g.Clear(hovered || Focused?t.SurfaceHover:t.Surface);
        using(var pen=new Pen(t.Border))if(Top>0)g.DrawLine(pen,Px(12),0,Width-Px(12),0);
        Color ink,bg;Colors(t,Kind,out ink,out bg);
        using(var f=UiTheme.Type(12,false,true))UiPaint.Caption(g,Stamp,f,new Rectangle(Px(12),0,Px(146),Height),t.TextMuted,true);
        var pill=new Rectangle(Px(164),(Height-Px(22))/2,Px(70),Px(22));
        UiPaint.Box(g,pill,pill.Height,bg);
        using(var f=UiTheme.Type(11.5f,true))UiPaint.Caption(g,Kind,f,pill,ink);
        int x=Px(260),space=Width-x-Px(36);
        using(var f=UiTheme.Type(13,true))
        using(var small=UiTheme.Type(12)){
            if(Tag is string && space>0){
                UiPaint.Caption(g,Text,f,new Rectangle(x,0,space,Height/2),t.TextPrimary,true);
                UiPaint.Caption(g,Note,small,new Rectangle(x,Height/2,space,Height/2),t.TextMuted,true);
            }else{
            int w=Math.Min(space,TextRenderer.MeasureText(g,Text,f,Size.Empty,TextFormatFlags.NoPadding).Width+2);
            UiPaint.Caption(g,Text,f,new Rectangle(x,0,w,Height),t.TextPrimary,true);
            if(space-w>Px(48))UiPaint.Caption(g,Note,small,new Rectangle(x+w+Px(10),0,space-w-Px(10),Height),t.TextMuted,true);
            }
        }
        using(var f=UiTheme.Type(18,true,true))UiPaint.Caption(g,"›",f,new Rectangle(Width-Px(32),0,Px(24),Height),hovered?t.AccentTeal:t.TextMuted2);
        if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-3,-3),ink,t.Surface);
    }
}
