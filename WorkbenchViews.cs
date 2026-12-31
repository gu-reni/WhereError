using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

// A single scrollable drawing surface avoids a window handle for every session or finding.
internal abstract class Sheet : Panel {
    protected UiTheme t;
    protected int W;
    protected int P(int n){return UiTheme.Px(this,n);}
    protected Sheet(){
        AutoScroll=true;DoubleBuffered=true;SetStyle(UiPaint.Styles,true);Dock=DockStyle.Fill;
    }
    protected abstract int ContentHeight {get;}
    protected void Arrange(){
        var size=new Size(0,P(ContentHeight));
        if(AutoScrollMinSize!=size)AutoScrollMinSize=size;
        Invalidate();
    }
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);Arrange();}
    protected override void OnPaint(PaintEventArgs e){
        t=UiPaint.Palette(this);var g=e.Graphics;UiPaint.Begin(g);g.Clear(t.CanvasBg);
        W=(int)(ClientRectangle.Width/UiTheme.Scale(this));
        if(W<400)return;
        g.TranslateTransform(0,AutoScrollPosition.Y);
        Draw(g);
    }
    protected abstract void Draw(Graphics g);
    protected Rectangle R(int x,int y,int w,int h){return new Rectangle(P(x),P(y),P(Math.Max(1,w)),P(h));}
    protected void Card(Graphics g,int x,int y,int w,int h,Color fill=default(Color),Color edge=default(Color)){
        UiPaint.Box(g,R(x,y,w,h),P(11),fill.IsEmpty?t.Surface:UiTheme.Over(fill,t.Surface),edge.IsEmpty?t.Border:edge);
    }
    protected void Line(Graphics g,string text,int x,int y,int w,Color ink,float size=12,bool bold=false,bool center=false){
        using(var f=UiTheme.Type(size,bold))UiPaint.Caption(g,text,f,R(x,y,w,(int)(size*1.55+2)),ink,!center);
    }
    protected void Pill(Graphics g,string text,int x,int y,int w,Color fg,Color bg){
        UiPaint.Box(g,R(x,y,w,22),P(11),bg);
        Line(g,text,x,y+1,w,fg,11.5f,true,true);
    }
    protected void Meter(Graphics g,int x,int y,int w,double fraction,Color color){
        UiPaint.Box(g,R(x,y,w,6),P(3),t.SurfaceHover);
        if(fraction>0)UiPaint.Box(g,R(x,y,(int)Math.Max(2,w*Math.Min(1,fraction)),6),P(3),color);
    }
}

internal sealed class HealthSheet : Sheet {
    readonly RingGauge ring=new RingGauge{Font=UiTheme.Type(14,true)};
    string[] lines=new string[0],warnings=new string[0],device=new string[0];
    bool pending;
    string check="",status="",cpu="",gpu="";
    double memory,commit,free,total;
    internal HealthSheet(Button import,Button refresh){
        Controls.AddRange(new Control[]{ring,import,refresh});
        import.AutoSize=refresh.AutoSize=false;
        Layout+=(o,e)=>{
            var pos=AutoScrollPosition;
            ring.Bounds=R(16,14,68,68);ring.Top+=pos.Y;
            import.Bounds=new Rectangle(ClientRectangle.Width-P(234),P(31)+pos.Y,P(116),P(34));
            refresh.Bounds=new Rectangle(ClientRectangle.Width-P(110),P(31)+pos.Y,P(94),P(34));
        };
    }
    string Find(string key){return lines.FirstOrDefault(s=>s.StartsWith(key))??"";}
    static double Number(string input,string pattern){
        double n;
        return double.TryParse(Regex.Match(input,pattern).Groups[1].Value,out n)?n:double.NaN;
    }
    internal void ShowData(string report){
        lines=report.Split(new[]{'\n','\r'},StringSplitOptions.RemoveEmptyEntries);
        warnings=lines.Where(x=>x.StartsWith("关注　") || x.StartsWith("异常　")).ToArray();
        check=Find("检查于");status=Find("监控自检").Replace("监控自检　","");
        pending=check=="" || status!="日志正常写入" || report.Contains("可能已过期") || lines.Any(x=>x.StartsWith("数据不足"));
        if(report.Contains("可能已过期"))check+=" · 已过期";
        string[] temps=Find("CPU　").Split(new[]{'　'},StringSplitOptions.RemoveEmptyEntries);
        cpu=temps.Length>1?temps[1]:"—";gpu=temps.Length>3?temps[3]:"—";
        memory=Number(report,@"物理内存已用 ([\d.,]+)%");commit=Number(report,@"系统提交量占上限 ([\d.,]+)%");
        free=Number(report,@"[A-Za-z]:\\ 可用 ([\d.,]+) GiB");total=double.NaN;
        if(!double.IsNaN(free))try{total=new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)).TotalSize/1073741824d;}catch(IOException){}catch(UnauthorizedAccessException){}
        device=lines.Where(x=>Regex.IsMatch(x,@"^(设备管理器|存储状态|SMART|驱动快照|数据不足|存储　|系统事件|设备与事件检查时间|.*检查失败)")).ToArray();
        ring.Text=warnings.Length>0?"关注":pending?"待查":"良好";
        ring.Fraction=pending && warnings.Length==0?0:1;
        AccessibleName=report;Arrange();
    }
    int GridY {get{return 108+warnings.Length*88;}}
    protected override int ContentHeight {get{return GridY+180+Math.Max(166,114+device.Length*21);}}
    static string Percent(double v){return double.IsNaN(v)?"—":v.ToString("0.#")+"%";}
    protected override void Draw(Graphics g){
        Card(g,0,0,W,96);
        ring.BackColor=t.Surface;ring.ForeColor=warnings.Length>0?t.Warn:t.Ok;
        Line(g,warnings.Length>0?"有 "+warnings.Length+" 项需要关注":pending?"检查数据尚不完整":"近期检查未发现异常",100,20,W-340,t.TextPrimary,16,true);
        Line(g,(check==""?"等待检查":check)+" · "+status,100,52,W-340,t.TextMuted);
        int y=108;
        foreach(string warning in warnings){
            var parts=warning.Substring(3).Split('　');
            bool evt=parts.Length>=3 && parts[0].StartsWith("近 24");
            Card(g,0,y,W,76,t.WarnSurface,t.WarnBorder);
            Line(g,evt?parts[1]+"   "+parts[2]:warning.Substring(3),16,y+11,W-175,t.Warn,14,true);
            Pill(g,evt?parts[0].Split('，')[0]:"需关注",W-148,y+12,130,t.Warn,t.WarnBg);
            string advice=warning.Contains("#4101")?"对照卡顿时间和显卡驱动版本变化":warning.Contains("内存")?"查看内存趋势和同期进程占用":
                warning.Contains("可用")?"检查系统盘剩余空间":warning.Contains("设备")?"查看设备管理器中的设备状态":"结合系统时间线核对出现时间";
            Line(g,(evt?parts[0].Split('，').Last()+"  ·  ":"")+advice,16,y+40,W-32,t.TextSecondary);
            y+=88;
        }
        int w=(W-12)/2,x=w+12;
        Card(g,0,y,w,168);Card(g,x,y,w,168);
        Line(g,"监控与核心温度",16,y+12,w-32,t.TextPrimary,14,true);
        Line(g,"CPU  "+cpu+"     GPU  "+gpu,16,y+43,w-32,t.AccentTeal,18,true);
        Line(g,status,16,y+81,w-32,t.TextSecondary);
        Line(g,Find("帧探测"),16,y+105,w-32,t.TextMuted);
        Line(g,Find("网络记录"),16,y+128,w-32,t.TextMuted);
        Rate(g,x,y,w,"物理内存已用",memory,Find("内存趋势").Replace("内存趋势　",""),t.AccentTeal);
        y+=180;
        Rate(g,0,y,w,"系统提交量占上限",commit,double.IsNaN(commit)?"":"剩余提交额度 "+Percent(100-commit),t.AccentBlue);
        Card(g,x,y,w,ContentHeight-y);
        Line(g,"系统盘与设备状态",x+16,y+12,w-32,t.TextPrimary,14,true);
        Line(g,double.IsNaN(free)?"—":free.ToString("0.#")+" GiB 可用",x+16,y+39,w-32,t.TextPrimary,23,true);
        Meter(g,x+16,y+86,w-32,free/total,t.AccentTeal);
        for(int i=0;i<device.Length;i++)Line(g,device[i],x+16,y+102+i*21,w-32,t.TextMuted);
    }
    void Rate(Graphics g,int x,int y,int w,string caption,double v,string note,Color color){
        Card(g,x,y,w,168);
        Line(g,caption,x+16,y+12,w-32,t.TextPrimary,14,true);
        Line(g,Percent(v),x+16,y+36,w-32,t.TextPrimary,28,true);
        Meter(g,x+16,y+94,w-32,v/100,v>=90?t.Warn:color);
        Line(g,note==""?"等待有效样本":note,x+16,y+116,w-32,t.TextMuted);
    }
}

internal sealed class GameSheet : Sheet {
    sealed class Stats {
        internal int bad,count;
        internal string start,phase,detail,brief;
        internal double Rate {get{return count==0?0:100d*bad/count;}}
        internal string Label {get{return count==0?"—":Rate.ToString("0.0")+"%";}}
        internal Stats(Tracking.Round[] data){count=data.Count(r=>!r.brief);bad=data.Count(r=>r.bad && !r.brief);brief=Tracking.BriefStats(data);}
    }
    Stats before,after;
    bool historical;
    Stats[] sessions=new Stats[0];
    string message="";
    internal void Set(Tracking.Round[] data,DateTime pivot,string note){
        message=note;
        historical=data.Any(r=>r.mode==Tracking.Legacy);
        before=new Stats(data.Where(r=>r.at<pivot).ToArray());
        after=new Stats(data.Where(r=>r.at>=pivot).ToArray());
        before.detail=Tracking.Details(data.Where(r=>r.at<pivot).ToArray());
        after.detail=Tracking.Details(data.Where(r=>r.at>=pivot).ToArray());
        sessions=data.GroupBy(r=>r.session).Take(30).Select(group=>{
            var a=group.ToArray();long ticks;
            DateTime start=long.TryParse(group.Key,out ticks) && ticks>0 && ticks<=DateTime.MaxValue.Ticks?new DateTime(ticks,DateTimeKind.Utc):a.Last().at;
            return new Stats(a){start=RunReports.Stamp(start),phase=a.First().at<pivot?"修复前":a.Last().at>=pivot?"修复后":"跨修复"};
        }).ToArray();
        AccessibleName=Tracking.Stats(data)+" "+Tracking.Compare(data,pivot);
        AutoScrollPosition=Point.Empty;Arrange();
    }
    protected override int ContentHeight {get{return sessions.Length==0?140:496+sessions.Length*38;}}
    Color Tone(double rate){return rate>=5?t.Danger:rate>=3?t.Badge:t.AccentTeal;}
    protected override void Draw(Graphics g){
        if(sessions.Length==0){
            Card(g,0,0,W,120);Line(g,message==""?"暂无此模式的有效游戏窗口":message,16,40,W-32,t.TextMuted,14,false,true);return;
        }
        int w=(W-150)/2;
        Summary(g,0,w,before,false);Summary(g,w+150,w,after,true);
        Card(g,w+12,0,126,124,t.AccentTeal,t.AccentTeal);
        bool enough=!historical && before.count>=10 && after.count>=10;
        double diff=after.Rate-before.Rate;
        Color ink=t.Dark?t.BrandInk:t.OnPrimary;
        Line(g,enough?diff.ToString("+0.0;-0.0;0.0")+" pp":historical?"仅供回看":"样本不足",w+12,28,126,ink,18,true,true);
        Line(g,enough?"卡顿占比"+(diff<0?"下降":diff>0?"上升":"持平"):historical?"历史模式不可比":"每侧需 10 个窗口",w+12,68,126,ink,11.5f,false,true);
        Card(g,0,136,W,164);
        Line(g,"近期会话 · 卡顿窗口占比",16,148,W-240,t.TextPrimary,13.5f,true);
        Line(g,message,W-226,148,210,t.AccentTeal,12,true);
        var bars=sessions.Take(8).Reverse().ToArray();
        double max=Math.Max(1,bars.Max(r=>r.Rate));
        int step=(W-36)/bars.Length,split=Array.FindIndex(bars,r=>r.phase!="修复前");
        for(int i=0;i<bars.Length;i++){
            var s=bars[i];int h=Math.Max(3,(int)(72*s.Rate/max)),cx=18+i*step+step/2;
            UiPaint.Box(g,R(cx-17,264-h,34,h),P(5),s.Rate==0?t.AccentTealBorder:Tone(s.Rate));
            Line(g,s.Label,cx-34,241-h,68,t.TextSecondary,11.5f,true,true);
            Line(g,s.start.Substring(5,5),cx-34,269,68,t.TextMuted,11,false,true);
        }
        if(split>=0 && (split>0 || bars[split].phase=="跨修复")){
            int mark=18+step*split+(bars[split].phase=="跨修复"?step/2:0);
            using(var pen=new Pen(t.AccentTeal,P(1)){DashStyle=DashStyle.Dash})g.DrawLine(pen,P(mark),P(170),P(mark),P(268));
            Line(g,"修复时间线",mark-35,147,82,t.AccentTeal,11,true,true);
        }
        Card(g,0,312,W,126);
        foreach(bool right in new[]{false,true}){
            int x=right?W/2+8:16;
            var info=(right?after:before).detail.Split('\n');
            Line(g,(right?"后　":"前　")+info[0].Trim(),x,318,W/2-20,t.TextPrimary,12,true);
            if(info.Length>1)Line(g,info[1],x,341,W/2-20,t.TextSecondary,12);
            Line(g,(right?after:before).brief,x,362,W/2-20,t.TextPrimary,12);
            Line(g,info.Length>2?info[2]:"暂无至少 100 个间隔的同策略窗口",x,384,W/2-20,t.TextSecondary,11);
        }
        Line(g,"按连续前台区间折算，每段至少 1 分钟。短停顿单列，变化不能证明因果。",16,410,W-32,t.TextMuted,11);
        Card(g,0,448,W,ContentHeight-448);
        int a=W*34/100,b=W*53/100,c=W*74/100;
        Line(g,"启动时间",16,459,a-16,t.TextMuted);Line(g,"阶段",a,459,84,t.TextMuted);
        Line(g,"卡顿 / 有效窗口",b,459,c-b,t.TextMuted);Line(g,"卡顿占比",c,459,W-c,t.TextMuted);
        int y=493;
        foreach(var s in sessions){
            Line(g,s.start,16,y,a-16,t.TextSecondary);
            Pill(g,s.phase,a,y,66,s.phase=="修复后"?t.AccentTeal:t.TextMuted,s.phase=="修复后"?t.AccentTealSoft:t.SurfaceHover);
            Line(g,s.bad+" / "+s.count,b,y,c-b,t.TextSecondary);
            Meter(g,c,y+8,W-c-80,s.Rate/100,Tone(s.Rate));Line(g,s.Label,W-72,y,68,t.TextPrimary,12,true);
            y+=38;
        }
    }
    void Summary(Graphics g,int x,int w,Stats data,bool right){
        Card(g,x,0,w,124,right?t.AccentTealSoft:t.Surface,right?t.AccentTealBorder:t.Border);
        Line(g,right?"修复后":"修复前",x+16,10,w-32,t.TextSecondary,13,true);
        Line(g,data.Label,x+16,30,w-32,t.TextPrimary,25,true);
        Meter(g,x+16,76,w-32,data.Rate/100,right?t.AccentTeal:t.Badge);
        Line(g,"卡顿 "+data.bad+" / "+data.count+" 个有效窗口",x+16,89,w-32,t.TextMuted);
    }
}
