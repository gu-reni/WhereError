using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

internal static class FaultChart {
    static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
    const string Format="yyyy-MM-dd HH:mm:ss";
    static readonly Regex Row=new Regex(@"^(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d(?:\.\d{3})?)\s+(.+)$");
    static readonly Regex Temperature=new Regex(@"(?:^|\s)(CPU|GPU) ([\d.,-]+) °C");
    static readonly Regex Power=new Regex(@"　([^　]+?)\s+([\d.,]+) W(?=　|$)");
    static readonly Regex Ping=new Regex(@"(网关|公网 A|/ B) ([\d]+) ms");
    static readonly Regex Frame=new Regex(@"^帧提交间隔峰值 ([\d.]+) ms");
    internal sealed class Plot {
        internal DateTime marker,spanEnd;
        internal string label;
        internal bool machine,stutter;
        internal readonly Dictionary<string,List<DateTime>> timeouts=new Dictionary<string,List<DateTime>>();
        internal readonly Dictionary<string,SortedDictionary<DateTime,double>> series=new Dictionary<string,SortedDictionary<DateTime,double>>();
        internal void Add(string key,DateTime t,string raw){
            double value;
            if(!double.TryParse(raw.Replace(',','.'),NumberStyles.Float,Invariant,out value))return;
            SortedDictionary<DateTime,double> points;
            if(!series.TryGetValue(key,out points))series[key]=points=new SortedDictionary<DateTime,double>();
            points[t]=value;
        }
    }
    internal static bool Daily(string path){return Path.GetFileName(path).Contains("_当日汇总");}
    internal static DateTime Occurred(string path){
        DateTime t;string title=ArchiveCaption(path);
        if(title.Length>=19 && DateTime.TryParseExact(title.Substring(0,19),Format,Invariant,DateTimeStyles.None,out t))return t;
        return File.GetLastWriteTime(path);
    }
    internal static string ArchiveCaption(string path){
        if(Path.GetFileName(path).Contains("_整机诊断报告_")){
            string fallback=Caption(path).Split('　')[0]+"　整机异常中断（启动时发现）";
            try{
                using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var reader=new StreamReader(stream)){
                    for(int i=0;i<60;i++){
                        string line=reader.ReadLine();
                        if(line==null || line.StartsWith("故障时间线") || line.StartsWith("近期异常重启对比") || line.StartsWith("—— 上次运行报告快照"))break;
                        DateTime at;
                        if(ReadTime(line,"Windows 6008 估计中断于 ",out at))return at.ToString(Format)+"　整机异常中断（估计）";
                        if(ReadTime(line,"最后有效采样 ",out at))fallback=at.ToString(Format)+"　整机异常中断（末次采样）";
                    }
                }
            }catch(FileNotFoundException){}
            return fallback;
        }
        if(Daily(path)){
            string summary=ReportFiles.Summary(path)??"";
            DateTime at;
            if(ReadTime(summary,"WhereError · 自动卡顿线索　",out at))return at.ToString(Format)+"　网络波动 · 当日汇总";
            if(ReadTime(summary,"",out at))return at.ToString(Format)+"　"+summary.Substring(19).Trim()+" · 当日汇总";
        }
        if(Path.GetFileName(path).Contains("_游戏会话_")){
            DateTime t;
            var line=ReportFiles.Summary(path)??"";
            if(ReadTime(line,"WhereError · 游戏会话　最近卡顿 ",out t))return t.ToString(Format)+"　游戏会话卡顿 · "+line.Split('　').Last();
        }
        return Caption(path);
    }
    internal static string Caption(string path){
        string name=Path.GetFileNameWithoutExtension(path);
        if(name.Length<=20)return name;
        var title=name.Substring(20).Split(new[]{"_事件"},StringSplitOptions.None)[0].Replace('_',' ');
        if(title.Contains("整机诊断报告"))title="启动时发现整机异常中断";
        return name.Substring(0,10)+" "+name.Substring(11,8).Replace('-',':')+"　"+title;
    }
    internal static string Latest(IEnumerable<string> paths,out string caption){
        string selected=null;DateTime best=DateTime.MinValue;caption=null;
        foreach(string path in paths){
            string name=Path.GetFileName(path);DateTime time;
            if(name.Length<19 || !DateTime.TryParseExact(name.Substring(0,19),"yyyy-MM-dd_HH-mm-ss",Invariant,DateTimeStyles.None,out time))continue;
            // The filename marks discovery at boot, an upper bound on interruption time.
            if(name.Contains("_游戏会话_")){
                if(File.GetLastWriteTime(path)<best)continue;
                var summary=ReportFiles.Summary(path)??"";
                DateTime last;if(ReadTime(summary,"WhereError · 游戏会话　最近卡顿 ",out last))time=last;
            }
            if(Daily(path))time=Occurred(path);
            if(time<best)continue;
            string label=name.Contains("_游戏会话_")?time.ToString(Format)+"　游戏会话卡顿":ArchiveCaption(path);
            if(name.Contains("_整机诊断报告_") && !ReadTime(label,"",out time))continue;
            if(time>=best){best=time;selected=path;caption=label;}
        }
        return selected;
    }
    static bool ReadTime(string line,string prefix,out DateTime time){
        time=default(DateTime);
        return line.StartsWith(prefix,StringComparison.Ordinal) && line.Length>=prefix.Length+19 &&
            DateTime.TryParseExact(line.Substring(prefix.Length,19),Format,Invariant,DateTimeStyles.None,out time);
    }
    static bool Exact(string s,out DateTime t){return DateTime.TryParseExact(s,StutterReports.Clock,Invariant,DateTimeStyles.None,out t);}
    internal static Plot Parse(string path,string text){
        var model=new Plot();
        string file=Path.GetFileName(path);
        model.machine=file.Contains("_整机诊断报告_");model.stutter=file.EndsWith("_自动卡顿线索.txt");
        DateTime stamp;
        if(!model.machine && file.Length>=19 && DateTime.TryParseExact(file.Substring(0,19),"yyyy-MM-dd_HH-mm-ss",Invariant,DateTimeStyles.None,out stamp))model.marker=stamp;
        model.label=model.machine?"中断时间未知":model.stutter?"卡顿记录时间（旧版估计）":"软件事件";
        foreach(string line in text.Split('\n').Select(s=>s.TrimEnd('\r'))){
            if(line.StartsWith("—— 上次运行报告快照") || line.StartsWith("—— 早前记录"))break;
            if(Daily(path) && !model.stutter && ReadTime(line,"",out stamp) && (line.Contains("  软件启动失败  ") || line.Contains("  软件崩溃  ") || line.Contains("  软件无响应  ")))model.marker=stamp;
            if(line.StartsWith("近期异常重启对比"))break;
            if(model.machine && model.marker==default(DateTime) && ReadTime(line,"最后有效采样 ",out stamp)){model.marker=stamp;model.label="末次采样（中断时刻未知）";}
            if(model.machine && ReadTime(line,"Windows 6008 估计中断于 ",out stamp)){model.marker=stamp;model.label="估计中断";}
            if(model.stutter && line.StartsWith(StutterReports.Span)){
                var pair=line.Substring(StutterReports.Span.Length).Split(new[]{" 至 "},StringSplitOptions.None);
                DateTime end;
                if(pair.Length==2 && Exact(pair[0],out stamp) && Exact(pair[1],out end) && end>stamp){
                    model.marker=stamp;model.spanEnd=end;model.label="最长帧间隔开始";
                }
            }
            if(model.stutter && model.spanEnd==default(DateTime) && line.StartsWith("网络异常首轮　") && Exact(line.Substring("网络异常首轮　".Length),out stamp)){
                model.marker=stamp;model.label="首轮异常网络探测";
            }
            var row=Row.Match(line);
            if(!row.Success || !DateTime.TryParseExact(row.Groups[1].Value,new[]{Format,Format+".fff"},Invariant,DateTimeStyles.None,out stamp))continue;
            string body=row.Groups[2].Value;
            if(body.StartsWith("CPU ") || body.StartsWith("传感器采样 ")){
                foreach(Match m in Regex.Matches(body,@"(延迟过程调用占用|硬件中断占用|系统内存提交率) ([\d.,]+) %"))model.Add(m.Groups[1].Value+" (%)",stamp,m.Groups[2].Value);
                foreach(Match m in Temperature.Matches(body))model.Add(m.Groups[1].Value+" 温度 (°C)",stamp,m.Groups[2].Value);
                foreach(Match m in Power.Matches(body))model.Add(m.Groups[1].Value+" (W)",stamp,m.Groups[2].Value);
            }
            if(body.StartsWith("网关 ") && body.Contains("/ 公网 A "))
                foreach(Match m in Ping.Matches(body))model.Add(m.Groups[1].Value.Replace("/ B","公网 B")+" 延迟 (ms)",stamp,m.Groups[2].Value);
            if(body.StartsWith("网关 ") && body.Contains("/ 公网 A ")){
                foreach(Match miss in Regex.Matches(body,@"(网关|公网 A|/ B) 未应答")){
                    string key=miss.Groups[1].Value.Replace("/ B","公网 B")+" 延迟 (ms)";
                    List<DateTime> list;if(!model.timeouts.TryGetValue(key,out list))model.timeouts[key]=list=new List<DateTime>();
                    list.Add(stamp);
                }
            }
            var frame=Frame.Match(body);
            if(frame.Success)model.Add("帧提交间隔峰值 (ms)",stamp,frame.Groups[1].Value);
        }
        return model;
    }
    internal static void Show(Control host,string path,string text){
        var model=Parse(path,text);
        if(!model.stutter && !model.machine && model.marker!=default(DateTime)){
            var session=Path.Combine(Recorder.DefaultRoot,"sessions",new FileInfo(path).Directory.Name);
            if(Directory.Exists(session)){
                var time=model.marker.ToUniversalTime();
                string context=StutterReports.MarkWindow(time.AddMinutes(-2),time.AddMinutes(2),session,Path.Combine(Recorder.DefaultRoot,NetworkMonitor.ReportName));
                model=Parse(path,text+"\n"+context);
            }
        }
        host.Tag=model;
        while(host.Controls.Count>0)host.Controls[0].Dispose();
        var theme=UiPaint.Palette(host);host.Padding=new Padding(UiTheme.Px(host,12));host.BackColor=theme.Surface;host.ForeColor=theme.TextPrimary;
        if(model.marker==default(DateTime) || model.series.Count+model.timeouts.Count==0){
            host.Controls.Add(new Label{Text=(model.marker==default(DateTime)?"":model.label+"　"+model.marker.ToString(Format)+"\r\n")+(text.Contains("短停顿摘要　")?"单次短停顿 · "+(model.spanEnd-model.marker).TotalMilliseconds.ToString("0.#")+" ms。未保存完整曲线，可在详细报告中查看已采到的证据。":"报告中缺少可绘制的时序采样。可在「报告原文」查看事件证据。"),Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter});return;
        }
        var chart=new Canvas(model){Dock=DockStyle.Fill};
        int padding=UiTheme.Px(host,12);
        var selector=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,AccessibleName="曲线指标",
            BackColor=theme.SurfaceSub,ForeColor=theme.TextPrimary,DropDownWidth=UiTheme.Px(host,270)};
        var heading=new Label{Text="故障曲线",Font=UiTheme.Type(14,true),AutoSize=true,ForeColor=theme.TextPrimary};
        var badge=new PillLabel{Text=model.label+" · "+model.marker.ToString("HH:mm:ss.fff"),Font=UiTheme.Type(11.5f,true),
            ForeColor=theme.Danger,Fill=theme.DangerBg,BackColor=theme.Surface};
        Action layout=()=>{
            int inset=UiTheme.Px(host,12),x=inset+UiTheme.Px(host,80);
            heading.Location=new Point(inset,inset+UiTheme.Px(host,3));
            badge.Location=new Point(host.ClientRectangle.Width-inset-badge.Width,inset);
            selector.Bounds=new Rectangle(x,inset,Math.Max(60,Math.Min(UiTheme.Px(host,240),badge.Left-x-inset)),selector.Height);
        };
        EventHandler resize=(o,e)=>layout();
        host.SizeChanged+=resize;selector.Disposed+=(o,e)=>host.SizeChanged-=resize;
        host.Padding=new Padding(padding,UiTheme.Px(host,47),padding,padding);
        host.Controls.Add(heading);host.Controls.Add(badge);
        selector.Items.AddRange(model.series.Keys.Union(model.timeouts.Keys).OrderBy(k=>k.StartsWith("帧")?0:model.stutter && k.StartsWith("公网")?1:k.StartsWith("CPU")?2:3).ToArray());
        selector.SelectedIndexChanged+=(o,e)=>{chart.key=selector.Text;chart.ResetPointer();};
        selector.SelectedIndex=0;
        host.Controls.Add(chart);host.Controls.Add(selector);layout();
        if(model.stutter && text.Contains("帧采集覆盖")){
            string[] states={ProcessTraffic.Short,ProcessTraffic.Edge,"前台未确认","前台已切换","有效帧不足","计划内未采样","采集丢失","已采样，未发现帧异常","有效帧不足或前台未确认","采集失败","无覆盖记录，状态未知","已采样，发现帧异常"};
            host.Controls.Add(new Label{Dock=DockStyle.Bottom,AutoSize=false,Height=UiTheme.Px(host,39),Text="帧探测记录："+string.Join(" / ",states.Where(state=>text.Contains("　"+state)))+"。各时段见详细报告。"});
        }
    }
    internal static double GapLimit(string key){return key.StartsWith("帧")?0.35:key.Contains("延迟")?8:12;}
    internal static IEnumerable<Tuple<double,double>> Gaps(IEnumerable<double> offsets,double from,double to,double limit){
        double previous=from;
        foreach(double t in offsets){
            if(t<from || t>to)continue;
            if(t-previous>limit)yield return Tuple.Create(previous,t);
            previous=t;
        }
        if(to-previous>limit)yield return Tuple.Create(previous,to);
    }
    internal static byte[] Picture(Plot plot,string key){
        using(var chart=new Canvas(plot){key=key,Size=new Size(1000,500)})
        using(var bitmap=new Bitmap(chart.Width,chart.Height))
        using(var output=new MemoryStream()){
            chart.DrawToBitmap(bitmap,new Rectangle(Point.Empty,chart.Size));
            bitmap.Save(output,System.Drawing.Imaging.ImageFormat.Png);return output.ToArray();
        }
    }
    internal static double NiceCeiling(double max){
        double raw=Math.Max(1,max/4),basis=Math.Pow(10,Math.Floor(Math.Log10(raw)));
        foreach(double factor in new[]{1d,2,2.5,5,10})
            if(factor*basis>=raw)return 4*Math.Ceiling(factor*basis);
        return 4*Math.Ceiling(raw);
    }
    sealed class Canvas:UiGraphic {
        readonly Plot plot;
        internal string key;
        Point cursor=new Point(-1,-1);
        RectangleF area;
        internal Canvas(Plot p){plot=p;BackColor=UiTheme.LightMode.Surface;}
        internal void ResetPointer(){cursor=new Point(-1,-1);Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);ResetPointer();}
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);
            if(!area.Contains(e.Location)){if(cursor.X>=0)ResetPointer();return;}
            if(cursor.X!=e.X){cursor=e.Location;Invalidate(Rectangle.Ceiling(RectangleF.Inflate(area,5,5)));}
        }
        static void TextAt(Graphics g,string text,Font font,Color ink,float x,float y){
            using(var brush=new SolidBrush(ink))g.DrawString(text,font,brush,x,y);
        }
        protected override void Draw(Graphics g,UiTheme t){
            g.Clear(t.Surface);
            if(key==null || Width<Px(245) || Height<Px(110))return;
            SortedDictionary<DateTime,double> points;
            if(!plot.series.TryGetValue(key,out points))points=new SortedDictionary<DateTime,double>();
            bool frame=key.StartsWith("帧");
            double before=frame?5:plot.machine?300:120,after=frame?4:plot.machine?30:120;
            var values=points.Where(p=>(p.Key-plot.marker).TotalSeconds>=-before && (p.Key-plot.marker).TotalSeconds<=after).ToArray();
            double max=NiceCeiling(values.Length==0?1:values.Max(v=>v.Value));
            var times=values.Select(v=>(v.Key-plot.marker).TotalSeconds).ToArray();
            var previous=values.LastOrDefault(v=>v.Key<=plot.marker);
            string unit=key.Contains("(")?key.Split('(').Last().TrimEnd(')'):"";
            string note=previous.Key==default(DateTime)?"标线前无有效读数":"标线前最近 "+previous.Value.ToString("0.###")+" "+unit+" · 相距 "+(plot.marker-previous.Key).TotalSeconds.ToString("0.###")+" 秒";
            string legend="灰色为缺测"+(key.Contains("延迟")?"   × 未应答":frame?"   粉色为长帧":"");
            float left=Px(48),top=Px(34),w=Width-left-Px(30),h=Height-top-Px(30);
            area=new RectangleF(left,top,w,h);
            Func<double,float> x=v=>left+(float)((v+before)/(before+after))*w;
            var positions=values.Select((v,i)=>new PointF(x(times[i]),top+h-(float)(v.Value/max)*h)).ToArray();
            var ink=key.StartsWith("GPU")?t.AccentBlue:t.AccentTeal;
            using(var f=UiTheme.Type(11.5f))
            using(var grid=new Pen(t.Border))
            using(var signal=new Pen(ink,Px(2)))
            using(var marker=new Pen(t.Danger,Math.Max(1,Px(2))))
            using(var shade=new SolidBrush(Color.FromArgb(52,t.TextMuted2)))
            using(var fill=new LinearGradientBrush(area,Color.FromArgb(61,ink),Color.FromArgb(3,ink),90f)){
                string caption=FindForm()==null?key+"   "+plot.label+" "+plot.marker.ToString("HH:mm:ss.fff")+"   ":"";
                TextAt(g,caption+note+"     "+legend,f,t.TextMuted,0,0);
                foreach(var gap in Gaps(times,-before,after,GapLimit(key)))
                    g.FillRectangle(shade,x(gap.Item1),top,x(gap.Item2)-x(gap.Item1),h);
                if(frame && plot.spanEnd>plot.marker){
                    using(var b=new SolidBrush(Color.FromArgb(46,t.Danger)))
                        g.FillRectangle(b,x(0),top,x(Math.Min(after,(plot.spanEnd-plot.marker).TotalSeconds))-x(0),h);
                }
                for(int i=0;i<=4;i++){
                    float y=top+h*(4-i)/4;g.DrawLine(grid,left,y,left+w,y);
                    TextAt(g,(max*i/4).ToString("0"),f,t.TextMuted,0,y-f.Height/2);
                }
                List<DateTime> misses;
                if(plot.timeouts.TryGetValue(key,out misses))foreach(var miss in misses){
                    double seconds=(miss-plot.marker).TotalSeconds;
                    if(seconds>=-before && seconds<=after)TextAt(g,"×",f,t.Warn,x(seconds)-Px(5),top+h-f.Height);
                }
                float mid=x(0);float? crossing=null;
                // Horizontal tangents keep each segment within its actual readings.
                for(int i=0;i<positions.Length;i++){
                    var b=positions[i];
                    if(times[i]==0)crossing=b.Y;
                    if(i==0 || times[i]-times[i-1]>GapLimit(key)){
                        using(var dot=new SolidBrush(ink))g.FillEllipse(dot,b.X-Px(2),b.Y-Px(2),Px(4),Px(4));
                        continue;
                    }
                    var a=positions[i-1];float dx=(b.X-a.X)/3;
                    using(var path=new GraphicsPath()){
                        path.AddBezier(a.X,a.Y,a.X+dx,a.Y,b.X-dx,b.Y,b.X,b.Y);
                        g.DrawPath(signal,path);path.AddLine(b.X,top+h,a.X,top+h);path.CloseFigure();g.FillPath(fill,path);
                    }
                    if(times[i-1]<0 && times[i]>0){
                        float q=(float)(-times[i-1]/(times[i]-times[i-1]));
                        crossing=a.Y+(b.Y-a.Y)*q*q*(3-2*q);
                    }
                }
                marker.DashStyle=DashStyle.Dash;g.DrawLine(marker,mid,top,mid,top+h);
                if(crossing.HasValue){
                    marker.DashStyle=DashStyle.Solid;int d=Px(5);
                    using(var b=new SolidBrush(t.Surface))g.FillEllipse(b,mid-d,crossing.Value-d,2*d,2*d);
                    g.DrawEllipse(marker,mid-d,crossing.Value-d,2*d,2*d);
                }
                TextAt(g,"−"+before+" 秒",f,t.TextMuted,left,top+h+Px(6));
                TextAt(g,"0",f,t.Danger,mid-Px(4),top+h+Px(6));
                string end="+"+after+" 秒";TextAt(g,end,f,t.TextMuted,left+w-g.MeasureString(end,f).Width,top+h+Px(6));
                if(values.Length==0){TextAt(g,"此时间范围没有有效样本",f,t.TextMuted,left+10,top+10);return;}
                if(!area.Contains(cursor))return;
                int k=0;
                for(int i=1;i<positions.Length;i++)if(Math.Abs(positions[i].X-cursor.X)<Math.Abs(positions[k].X-cursor.X))k=i;
                var point=positions[k];
                bool gapHover=Math.Abs(cursor.X-point.X)>Math.Max(Px(4),w*GapLimit(key)/(before+after)/2);
                string tip=gapHover?"此处缺少有效样本":(times[k]==0?"标线时刻":times[k].ToString("+0.###;-0.###;0")+"s")+"   "+values[k].Value.ToString("0.######")+" "+unit;
                if(gapHover)point=cursor;
                using(var cross=new Pen(t.TextMuted){DashStyle=DashStyle.Dot}){
                    g.DrawLine(cross,point.X,top,point.X,top+h);
                    if(!gapHover){
                        g.DrawLine(cross,left,point.Y,left+w,point.Y);
                        using(var dot=new SolidBrush(ink))g.FillEllipse(dot,point.X-Px(4),point.Y-Px(4),Px(8),Px(8));
                    }
                }
                int width=(int)g.MeasureString(tip,f).Width+Px(20);
                var box=new Rectangle((int)Math.Max(left,Math.Min(left+w-width,point.X+Px(10))),(int)Math.Max(top,point.Y-Px(36)),width,Px(28));
                UiPaint.Box(g,box,Px(7),t.TextPrimary);
                UiPaint.Caption(g,tip,f,box,t.Surface);
            }
        }
    }
}
