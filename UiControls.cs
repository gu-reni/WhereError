using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

internal static class UiPaint {
    internal const ControlStyles Styles=ControlStyles.AllPaintingInWmPaint|ControlStyles.UserPaint|
        ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw;
    internal static UiTheme Palette(Control c){
        var form=c.FindForm();
        var host=form as Dashboard ?? (form==null?null:form.Owner as Dashboard);
        return host==null?UiTheme.LightMode:host.Theme;
    }
    internal static void Begin(Graphics g){
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TextRenderingHint=TextRenderingHint.ClearTypeGridFit;
    }
    internal static void Box(Graphics g,Rectangle rect,int radius,Color fill,Color edge=default(Color)){
        if(rect.Width<2 || rect.Height<2)return;
        var r=new RectangleF(rect.X+.5f,rect.Y+.5f,rect.Width-1,rect.Height-1);
        float d=Math.Max(1,Math.Min(2*radius,Math.Min(r.Width,r.Height)));
        using(var path=new GraphicsPath()){
            path.AddArc(r.X,r.Y,d,d,180,90);path.AddArc(r.Right-d,r.Y,d,d,270,90);
            path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.X,r.Bottom-d,d,d,90,90);
            path.CloseFigure();
            using(var b=new SolidBrush(fill))g.FillPath(b,path);
            if(edge.A>0)using(var p=new Pen(edge))g.DrawPath(p,path);
        }
    }
    internal static void Caption(Graphics g,string text,Font font,Rectangle rect,Color ink,bool left=false){
        TextRenderer.DrawText(g,text,font,rect,ink,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|
            TextFormatFlags.PreserveGraphicsTranslateTransform|TextFormatFlags.PreserveGraphicsClipping|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|
            (left?TextFormatFlags.Left:TextFormatFlags.HorizontalCenter));
    }
    internal static void Icon(Graphics g,UiIcon kind,Rectangle r,Color ink){
        var state=g.Save();
        g.TranslateTransform(r.X,r.Y);g.ScaleTransform(r.Width/16f,r.Height/16f);
        using(var p=new Pen(ink,1.45f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round}){
            switch(kind){
                case UiIcon.Warning:
                    g.DrawPolygon(p,new[]{new Point(8,1),new Point(15,14),new Point(1,14)});
                    g.DrawLine(p,8,6,8,9);g.DrawLine(p,8,11,8,11.5f);break;
                case UiIcon.Bolt:
                    g.DrawPolygon(p,new[]{new Point(10,1),new Point(2,9),new Point(7,9),new Point(6,15),new Point(14,6),new Point(9,6)});break;
                case UiIcon.Home:
                    foreach(int x in new[]{1,9})foreach(int y in new[]{1,9})g.DrawRectangle(p,x,y,5,5);
                    break;
                case UiIcon.Health:
                    g.DrawPolygon(p,new[]{new Point(8,1),new Point(14,3),new Point(13,10),new Point(8,15),new Point(3,10),new Point(2,3)});
                    g.DrawLines(p,new[]{new Point(5,7),new Point(7,9),new Point(11,5)});break;
                case UiIcon.Sensors:
                    g.DrawRectangle(p,3,3,10,10);g.DrawRectangle(p,6,6,4,4);
                    for(int i=5;i<=11;i+=3){g.DrawLine(p,i,1,i,3);g.DrawLine(p,i,13,i,15);g.DrawLine(p,1,i,3,i);g.DrawLine(p,13,i,15,i);}break;
                case UiIcon.Stutter:
                    g.DrawLines(p,new[]{new Point(1,8),new Point(4,8),new Point(6,2),new Point(10,14),new Point(12,8),new Point(15,8)});break;
                case UiIcon.Games:
                    g.DrawPolygon(p,new[]{new Point(1,12),new Point(3,4),new Point(13,4),new Point(15,12),new Point(13,13),new Point(10,10),new Point(6,10),new Point(3,13)});
                    g.DrawLine(p,4,7,6,7);g.DrawLine(p,5,6,5,8);g.DrawEllipse(p,10,7,1,1);g.DrawEllipse(p,12,6,1,1);break;
                case UiIcon.History:
                    g.DrawRectangle(p,1,2,14,3);g.DrawRectangle(p,2,5,12,9);g.DrawLine(p,6,8,10,8);break;
                case UiIcon.Moon:
                    g.DrawArc(p,1,1,13,13,12,246);g.DrawArc(p,5,-1,12,11,34,116);break;
                case UiIcon.Sun:
                    g.DrawEllipse(p,5,5,6,6);
                    for(int i=0;i<8;i++){g.DrawLine(p,8,1,8,2);g.TranslateTransform(8,8);g.RotateTransform(45);g.TranslateTransform(-8,-8);}break;
                case UiIcon.Search:g.DrawEllipse(p,1,1,10,10);g.DrawLine(p,10,10,15,15);break;
                case UiIcon.Pause:g.DrawLine(p,5,3,5,13);g.DrawLine(p,11,3,11,13);break;
                case UiIcon.Play:g.DrawPolygon(p,new[]{new Point(4,2),new Point(13,8),new Point(4,14)});break;
            }
        }
        g.Restore(state);
    }
}

internal enum UiIcon { None,Warning,Bolt,Home,Health,Sensors,Stutter,Games,History,Moon,Sun,Search,Pause,Play }
internal enum ActionStyle { Primary,Secondary,Danger,Ghost }

internal class FlatActionButton : Button {
    internal ActionStyle Variant=ActionStyle.Secondary;
    internal UiIcon Glyph;
    protected bool hovered;
    internal FlatActionButton(){
        FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;Cursor=Cursors.Hand;
        SetStyle(UiPaint.Styles,true);DoubleBuffered=true;
    }
    protected int Px(int n){return UiTheme.Px(this,n);}
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hovered=true;Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hovered=false;Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        var t=UiPaint.Palette(this);var g=e.Graphics;UiPaint.Begin(g);
        g.Clear(Parent.BackColor);
        bool primary=Variant==ActionStyle.Primary,danger=Variant==ActionStyle.Danger;
        Color bg=primary?(hovered?t.AccentTealHover:t.AccentTeal):hovered?(danger?t.DangerBg:t.SurfaceHover):Variant==ActionStyle.Ghost?Parent.BackColor:t.Surface;
        Color fg=primary?(t.Dark?t.BrandInk:t.OnPrimary):danger?t.Danger:t.TextSecondary;
        Color border=danger?t.DangerBorder:Variant==ActionStyle.Secondary?t.BorderStrong:Color.Empty;
        if(Variant==ActionStyle.Ghost && Parent.BackColor==t.SidebarBg){
            fg=hovered?t.SidebarTextActive:t.SidebarText;
            bg=UiTheme.Over(t.SidebarHover,t.SidebarBg);
            if(hovered)bg=UiTheme.Over(t.SidebarHover,bg);
        }
        if(!Enabled){fg=t.TextMuted;bg=t.SurfaceSub;border=t.Border;}
        UiPaint.Box(g,ClientRectangle,Px(8),bg,border);
        var area=ClientRectangle;
        if(Glyph!=UiIcon.None){
            int w=Px(15);
            UiPaint.Icon(g,Glyph,new Rectangle(Px(11),(Height-w)/2,w,w),fg);
            area.X+=Px(21);area.Width-=Px(21);
        }
        UiPaint.Caption(g,Text,Font,area,fg);
        if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-4,-4),fg,bg);
    }
}

internal sealed class NavButton : FlatActionButton {
    internal bool Active;
    internal int Count;
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;var t=UiPaint.Palette(this);UiPaint.Begin(g);g.Clear(t.SidebarBg);
        var r=Rectangle.Inflate(ClientRectangle,-Px(12),0);
        if(Active || hovered)UiPaint.Box(g,r,Px(9),Active?t.SidebarActive:t.SidebarHover);
        if(Active)UiPaint.Box(g,new Rectangle(0,Px(9),Px(3),Height-Px(18)),Px(2),t.BrandLime);
        var ink=Active||hovered?t.SidebarTextActive:t.SidebarText;
        UiPaint.Icon(g,Glyph,new Rectangle(Px(24),(Height-Px(16))/2,Px(16),Px(16)),Active?t.BrandLime:ink);
        using(var f=UiTheme.Type(13,Active))UiPaint.Caption(g,Text,f,new Rectangle(Px(50),0,Width-Px(105),Height),ink,true);
        if(Count>0){
            int w=Px(Count>9?29:18);
            var badge=new Rectangle(Width-Px(24)-w,(Height-Px(18))/2,w,Px(18));
            UiPaint.Box(g,badge,w,t.Badge);
            using(var f=UiTheme.Type(11,true,true))UiPaint.Caption(g,Count>99?"99+":Count.ToString(),f,badge,t.BadgeInk);
        }
        if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(r,-4,-4),ink,t.SidebarBg);
    }
}

internal class RoundedPanel : Panel {
    internal Color Stripe {get;set;}
    internal Color Edge {get;set;}
    internal int Radius=11;
    internal RoundedPanel(){SetStyle(UiPaint.Styles,true);DoubleBuffered=true;}
    protected override void OnPaintBackground(PaintEventArgs e){
        var g=e.Graphics;UiPaint.Begin(g);g.Clear(Parent==null?BackColor:Parent.BackColor);
        UiPaint.Box(g,ClientRectangle,UiTheme.Px(this,Radius),BackColor,Edge);
        if(Stripe.A>0)UiPaint.Box(g,new Rectangle(0,UiTheme.Px(this,9),UiTheme.Px(this,4),Height-UiTheme.Px(this,18)),2,Stripe);
    }
}

internal abstract class UiGraphic : Control {
    protected UiGraphic(){SetStyle(UiPaint.Styles,true);DoubleBuffered=true;TabStop=false;}
    protected int Px(int n){return UiTheme.Px(this,n);}
    protected override void OnPaint(PaintEventArgs e){
        UiPaint.Begin(e.Graphics);Draw(e.Graphics,UiPaint.Palette(this));
    }
    protected abstract void Draw(Graphics g,UiTheme t);
}

internal sealed class BrandMark : UiGraphic {
    protected override void Draw(Graphics g,UiTheme t){
        UiPaint.Box(g,ClientRectangle,Px(9),t.BrandLime);
        using(var f=UiTheme.Type(19,true,true))UiPaint.Caption(g,"W",f,ClientRectangle,t.BrandInk);
    }
}

internal sealed class PillLabel : UiGraphic {
    internal Color Fill {get;set;}
    internal PillLabel(){AutoSize=true;}
    public override Size GetPreferredSize(Size proposedSize){
        return new Size(TextRenderer.MeasureText(Text,Font).Width+Px(14),Math.Max(Font.Height+Px(4),Px(20)));
    }
    protected override void OnTextChanged(EventArgs e){base.OnTextChanged(e);if(AutoSize)Size=PreferredSize;Invalidate();}
    protected override void OnFontChanged(EventArgs e){base.OnFontChanged(e);if(AutoSize)Size=PreferredSize;}
    protected override void Draw(Graphics g,UiTheme t){
        UiPaint.Box(g,ClientRectangle,Height,Fill.IsEmpty?t.SurfaceHover:Fill);
        UiPaint.Caption(g,Text,Font,ClientRectangle,ForeColor);
    }
}

internal class SlimProgressBar : UiGraphic {
    double fraction;
    internal double Fraction {
        get{return fraction;}
        set{fraction=double.IsNaN(value)?0:Math.Max(0,Math.Min(1,value));Invalidate();}
    }
    protected override void Draw(Graphics g,UiTheme t){
        UiPaint.Box(g,ClientRectangle,Height,t.SurfaceHover);
        UiPaint.Box(g,new Rectangle(0,0,(int)(Width*Fraction),Height),Height,ForeColor);
    }
}

internal sealed class RingGauge : SlimProgressBar {
    protected override void Draw(Graphics g,UiTheme t){
        int size=Math.Min(Width,Height)-Px(8);
        if(size<=0)return;
        var rect=new Rectangle((Width-size)/2,(Height-size)/2,size,size);
        using(var p=new Pen(t.SurfaceHover,Px(6))){
            g.DrawEllipse(p,rect);p.Color=ForeColor;p.StartCap=p.EndCap=LineCap.Round;
            if(Fraction>0)g.DrawArc(p,rect,-90,(float)(360*Fraction));
        }
        UiPaint.Caption(g,Text,Font,ClientRectangle,t.TextPrimary);
    }
}

internal sealed class SparklineBox : UiGraphic {
    double[] samples=new double[0];
    internal bool Bars {get;set;}
    internal double[] Samples {set{samples=value??new double[0];Invalidate();}}
    protected override void Draw(Graphics g,UiTheme t){
        int n=samples.Length;
        if(n==0 || Width<2 || Height<=Px(4))return;
        double max=1;
        foreach(double v in samples)if(!double.IsInfinity(v) && v>max)max=v;
        var points=new PointF[n];float step=Width/(float)n;
        int first=0;
        for(int i=0;i<=n;i++){
            if(i==n || double.IsNaN(samples[i]) || double.IsInfinity(samples[i])){
                if(!Bars && i-first==1){
                    using(var dot=new SolidBrush(ForeColor))g.FillEllipse(dot,points[first].X-Px(2),points[first].Y-Px(2),Px(4),Px(4));
                }
                if(!Bars && i-first>=2){
                    using(var path=new GraphicsPath())
                    using(var pen=new Pen(ForeColor,Px(2)))
                    using(var fill=new LinearGradientBrush(ClientRectangle,Color.FromArgb(62,ForeColor),Color.FromArgb(3,ForeColor),90f)){
                        path.AddCurve(points,first,i-first-1,.35f);
                        g.DrawPath(pen,path);
                        path.AddLine(points[i-1].X,Height,points[first].X,Height);path.CloseFigure();g.FillPath(fill,path);
                    }
                }
                first=i+1;continue;
            }
            float h=(float)(Math.Max(0,samples[i])/max*(Height-Px(4)));
            points[i]=new PointF(i*(Width-1f)/Math.Max(1,n-1),Height-Px(2)-h);
            if(Bars)UiPaint.Box(g,new Rectangle((int)(i*step),Height-(int)h,Math.Max(2,(int)step-Px(4)),(int)h),Px(3),Color.FromArgb(75+180*(i+1)/n,ForeColor));
        }
    }
}
