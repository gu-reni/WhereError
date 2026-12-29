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
            if(name.Contains("_整机诊断报告_")){
                try{
                    using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                    using(var reader=new StreamReader(f)){
                        for(int i=0;i<60;i++){
                            string line=reader.ReadLine();if(line==null || line.StartsWith("故障时间线"))break;
                            DateTime at;
                            if(ReadTime(line,"最后有效采样 ",out at)){time=at;label=at.ToString(Format)+"　整机异常中断（末次采样）";}
                            if(ReadTime(line,"Windows 6008 估计中断于 ",out at)){time=at;label=at.ToString(Format)+"　整机异常中断（估计）";break;}
                        }
                    }
                }catch(FileNotFoundException){continue;}
            }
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
            if(Daily(path) && !model.stutter && ReadTime(line,"",out stamp) && (line.Contains("  软件崩溃  ") || line.Contains("  软件无响应  ")))model.marker=stamp;
            if(line.StartsWith("近期异常重启对比"))break;
            if(model.machine && ReadTime(line,"最后有效采样 ",out stamp)){model.marker=stamp;model.label="末次采样（中断时刻未知）";}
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
            if(body.StartsWith("CPU ")){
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
        host.Padding=new Padding(12);host.BackColor=Color.White;
        if(model.marker==default(DateTime) || model.series.Count+model.timeouts.Count==0){
            host.Controls.Add(new Label{Text=(model.marker==default(DateTime)?"":model.label+"　"+model.marker.ToString(Format)+"\r\n")+"报告中缺少可绘制的时序采样。可在「报告原文」查看事件证据。",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter});return;
        }
        var chart=new Canvas(model){Dock=DockStyle.Fill};
        var selector=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Top,AccessibleName="曲线指标"};
        selector.Items.AddRange(model.series.Keys.Union(model.timeouts.Keys).OrderBy(k=>k.StartsWith("帧")?0:model.stutter && k.StartsWith("公网")?1:k.StartsWith("CPU")?2:3).ToArray());
        selector.SelectedIndexChanged+=(o,e)=>{chart.key=selector.Text;chart.Invalidate();};
        selector.SelectedIndex=0;
        host.Controls.Add(chart);host.Controls.Add(selector);
        if(model.stutter && text.Contains("帧采集覆盖")){
            string[] states={"计划内未采样","采集丢失","已采样，未发现帧异常","有效帧不足或前台未确认","采集失败","无覆盖记录，状态未知","已采样，发现帧异常"};
            host.Controls.Add(new Label{Dock=DockStyle.Bottom,AutoSize=false,Height=42,Text="帧探测记录："+string.Join(" / ",states.Where(state=>text.Contains("　"+state)))+"。各时段见详细报告。"});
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
    sealed class Canvas:Control{
        readonly Plot plot;
        internal string key;
        internal Canvas(Plot p){plot=p;DoubleBuffered=true;BackColor=Color.White;}
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            if(key==null || Width<250 || Height<120)return;
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            SortedDictionary<DateTime,double> points;if(!plot.series.TryGetValue(key,out points))points=new SortedDictionary<DateTime,double>();
            bool frame=key.StartsWith("帧");
            double before=frame?5:plot.machine?300:120, after=frame?4:plot.machine?30:120;
            var visible=points.Where(p=>(p.Key-plot.marker).TotalSeconds>=-before && (p.Key-plot.marker).TotalSeconds<=after).ToArray();
            float left=52,top=70,w=Width-left-25,h=Height-top-42;
            if(h<=0)return;
            double max=visible.Length==0?1:Math.Max(1,Math.Ceiling(visible.Max(p=>p.Value)*1.08));
            Func<double,float> x=t=>left+(float)((t+before)/(before+after))*w;
            using(var grid=new Pen(Color.Gainsboro))
            using(var signal=new Pen(Color.FromArgb(24,112,108),2))
            using(var marker=new Pen(Color.Firebrick,1.5f)){
                foreach(var gap in Gaps(visible.Select(p=>(p.Key-plot.marker).TotalSeconds),-before,after,GapLimit(key)))
                    g.FillRectangle(Brushes.Gainsboro,x(gap.Item1),top,x(gap.Item2)-x(gap.Item1),h);
                if(frame && plot.spanEnd>plot.marker){
                    float spanRight=x(Math.Min(after,(plot.spanEnd-plot.marker).TotalSeconds));
                    g.FillRectangle(Brushes.MistyRose,x(0),top,spanRight-x(0),h);
                }
                var previous=visible.LastOrDefault(p=>p.Key<=plot.marker);
                string lastValue=previous.Key==default(DateTime)?"标线前无有效读数":
                    "标线前最近读数 "+previous.Value.ToString("0.##")+"，距标线 "+(plot.marker-previous.Key).TotalSeconds.ToString("0.###")+" 秒";
                g.DrawString(key+"　"+lastValue+"　灰：无有效读数　"+(key.Contains("延迟")?"×：探测未应答":frame?"粉：已观测长帧":""),Font,Brushes.DimGray,left,37);
                for(int i=0;i<=4;i++){
                    float y=top+h*(4-i)/4;g.DrawLine(grid,left,y,left+w,y);
                    g.DrawString((max*i/4).ToString("0.#"),Font,Brushes.DimGray,0,y-8);
                }
                List<DateTime> misses;
                if(plot.timeouts.TryGetValue(key,out misses))foreach(var miss in misses){
                    double offset=(miss-plot.marker).TotalSeconds;if(offset< -before || offset>after)continue;
                    float px=x(offset);g.DrawLine(Pens.DarkOrange,px-3,top+h-6,px+3,top+h);g.DrawLine(Pens.DarkOrange,px+3,top+h-6,px-3,top+h);
                }
                float mid=x(0);marker.DashStyle=DashStyle.Dash;
                g.DrawLine(marker,mid,top,mid,top+h);
                g.DrawString(plot.label+"　"+plot.marker.ToString("HH:mm:ss.fff")+(frame && plot.spanEnd>plot.marker?" 至 "+plot.spanEnd.ToString("HH:mm:ss.fff"):""),Font,Brushes.Firebrick,left,10);
                PointF prior=PointF.Empty;DateTime last=DateTime.MinValue;
                foreach(var point in visible){
                    var pos=new PointF(x((point.Key-plot.marker).TotalSeconds),top+h-(float)(point.Value/max)*h);
                    double gap=(point.Key-last).TotalSeconds;
                    if(last!=DateTime.MinValue && gap<=GapLimit(key))g.DrawLine(signal,prior,pos);
                    g.FillEllipse(Brushes.Teal,pos.X-2,pos.Y-2,4,4);prior=pos;last=point.Key;
                }
                g.DrawString("−"+before+" 秒",Font,Brushes.DimGray,left,top+h+8);
                g.DrawString("0",Font,Brushes.Firebrick,mid-4,top+h+8);
                string end="+"+after+" 秒";g.DrawString(end,Font,Brushes.DimGray,left+w-g.MeasureString(end,Font).Width,top+h+8);
                if(visible.Length==0)g.DrawString("此时间范围没有有效样本",Font,Brushes.DimGray,left+12,top+12);
            }
        }
    }
}
