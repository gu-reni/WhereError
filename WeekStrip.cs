using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

// Counts from the same local problem inventory as the rest of the overview.
internal sealed class WeekStrip : FlatActionButton {
    readonly string heading;
    int[] days;
    internal WeekStrip(string title){heading=title;Dock=DockStyle.Fill;Margin=Padding.Empty;Text=title;}
    internal void Set(int[] values){
        days=values;
        AccessibleName=heading+"，近七天记录 "+days.Sum()+" 条，打开详情";Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;UiPaint.Begin(g);var t=UiPaint.Palette(this);
        g.Clear(Parent.BackColor);
        var ink=t.Dark?t.BrandLime:t.AccentTeal;
        UiPaint.Box(g,ClientRectangle,Px(10),hovered?t.SurfaceHover:t.Surface,hovered?ink:t.Border);
        int x=Px(13),h=Height/2;
        using(var f=UiTheme.Type(13,true))UiPaint.Caption(g,heading+"   ›",f,new Rectangle(x,h-Px(21),Width-x,Px(22)),t.TextPrimary,true);
        using(var f=UiTheme.Type(11.5f))UiPaint.Caption(g,days==null?"读取中…":"7 天内记录 "+days.Sum()+" 条",f,new Rectangle(x,h,Width-x,Px(21)),t.TextMuted,true);
        if(days!=null && Width>Px(176)){
            int step=Math.Min(Px(13),(Width-Px(117))/7),max=Math.Max(2,days.Max());
            using(var baseInk=new SolidBrush(UiTheme.Over(t.BorderStrong,t.Surface)))
            using(var color=new SolidBrush(ink)){
                for(int i=0;i<7;i++){
                    int height=Px(3)+days[i]*Px(27)/max;
                    g.FillRectangle(days[i]==0?baseInk:color,Width-Px(10)-(7-i)*step,h+Px(15)-height,Math.Max(2,step-Px(3)),height);
                }
            }
        }
        if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-5,-5),ink,t.Surface);
    }
    internal static int[][] Counts(ProblemFact[] facts,DateTime today){
        int[][] result={new int[7],new int[7],new int[7]};
        foreach(var f in facts){
            if(f.timeBasis=="仅发现时间" || f.occurred<=0 || f.kind=="桌面帧间隔")continue;
            var d=(today.Date-f.At.Date).Days;
            if(d<0 || d>=7)continue;
            result[0][6-d]++;
            int category=ProblemCard.Category(f);
            if(category==6)result[1][6-d]++;
            if(category==4)result[2][6-d]++;
        }
        return result;
    }
}
