using System;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Dashboard {
    void OpenClinic(){using(var win=ClinicWindow()){FadeIn(win);win.ShowDialog(this);}}
    sealed class HistoryChart : Panel {
        double?[] series=new double?[0];
        string caption,unit;
        DateTime day;
        int focus=-1;bool windows;
        internal HistoryChart(){
            Height=168;Dock=DockStyle.Top;DoubleBuffered=true;ResizeRedraw=true;Name="dailyChart";
            MouseMove+=(o,e)=>{int i=(e.X-15)*series.Length/Math.Max(1,Width-30);if(i!=focus){focus=i;Invalidate();}};
            MouseLeave+=(o,e)=>{focus=-1;Invalidate();};
        }
        internal void Bind(string label,string units,DateTime end,double?[] values,bool byWindow=false){
            windows=byWindow;
            series=values;day=end.Date;caption=label;unit=units;focus=-1;Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e){
            var t=UiPaint.Palette(this);var g=e.Graphics;UiPaint.Begin(g);g.Clear(t.Surface);
            if(series.Length==0 || Width<100)return;
            double max=Math.Max(1,series.Max()??0);float step=(Width-30f)/series.Length;
            string hint=series.Any(x=>x.HasValue)?"区间峰值  "+series.Max().Value.ToString("0.##")+unit+"    ·    悬停查看":"没有样本";
            if(focus>=0 && focus<series.Length)hint=(windows?"窗口 "+(focus+1):day.AddDays(focus+1-series.Length).ToString("MM-dd"))+"    "+
                (series[focus].HasValue?series[focus].Value.ToString("0.##")+unit:"没有样本");
            UiPaint.Caption(g,caption,Font,new Rectangle(16,5,Width/2,30),t.TextPrimary,true);
            UiPaint.Caption(g,hint,Font,new Rectangle(Width/2,5,Width/2-12,30),t.AccentTeal);
            using(var grid=new Pen(t.Border))using(var pen=new Pen(t.AccentTeal,2)){
                for(int y=0;y<3;y++)g.DrawLine(grid,15,40+(Height-74)*y/2,Width-15,40+(Height-74)*y/2);
                PointF? prev=null;
                for(int i=0;i<series.Length;i++){
                    float x=15+step*(i+.5f);
                    if(i==0 || i==series.Length-1 || i==series.Length/2)
                        UiPaint.Caption(g,windows?"#"+(i+1):day.AddDays(i+1-series.Length).ToString("MM-dd"),Font,
                            new Rectangle(Math.Min(Width-62,Math.Max(0,(int)x-31)),Height-30,62,24),t.TextMuted);
                    if(!series[i].HasValue){prev=null;continue;}
                    float y=Height-34-(float)(series[i].Value/max)*(Height-74);
                    var p=new PointF(x,y);
                    if(prev.HasValue)g.DrawLine(pen,prev.Value,p);
                    int radius=i==focus?5:3;
                    using(var dot=new SolidBrush(i==focus?t.AccentBlue:t.AccentTeal))g.FillEllipse(dot,x-radius,y-radius,radius*2,radius*2);
                    prev=p;
                }
            }
        }
    }
    internal Form ClinicWindow(AppClinic demo=null,int initial=0){
        var win=ReviewShell("应用档案与复测");var t=Theme;
        win.Size=new Size(1060,760);
        var head=new Label{Dock=DockStyle.Top,Height=48,Text="应用档案与复测",Font=UiTheme.Type(22,true)};
        var title=head.Font;win.Disposed+=(s,e)=>title.Dispose();
        var bar=Toolbar();var tools=Toolbar();tools.Dock=DockStyle.Bottom;
        var list=new ListBox{Dock=DockStyle.Fill,Name="clinicList",BorderStyle=BorderStyle.None,BackColor=t.Surface,ForeColor=t.TextPrimary,
            DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=40,IntegralHeight=false,AccessibleName="选择应用、变更或时间"};
        list.DrawItem+=(o,e)=>{
            if(e.Index<0 || e.Index>=list.Items.Count)return;
            var g=e.Graphics;UiPaint.Begin(g);bool active=(e.State&DrawItemState.Selected)!=0;
            using(var brush=new SolidBrush(t.Surface))g.FillRectangle(brush,e.Bounds);
            if(active)UiPaint.Box(g,Rectangle.Inflate(e.Bounds,-4,-3),8,UiTheme.Over(t.AccentTealSoft,t.Surface));
            UiPaint.Caption(g,list.Items[e.Index].ToString(),list.Font,Rectangle.Inflate(e.Bounds,-14,0),active?t.AccentTeal:t.TextPrimary,true);
        };
        var left=new Panel{Dock=DockStyle.Left,Width=305,Padding=new Padding(0,0,14,0)};
        var search=new TextBox{Dock=DockStyle.Top,AccessibleName="筛选列表",Name="clinicFilter",BorderStyle=BorderStyle.None,
            Font=UiTheme.Type(14),BackColor=t.SurfaceSub,ForeColor=t.TextPrimary};
        var sf=search.Font;win.Disposed+=(s,e)=>sf.Dispose();
        var find=new RoundedPanel{Dock=DockStyle.Top,Height=42,Padding=new Padding(12,10,12,6),BackColor=t.SurfaceSub,Edge=t.Border};
        find.Controls.Add(search);
        find.Controls.Add(new Label{Text="筛选",ForeColor=t.TextMuted,Dock=DockStyle.Left,Width=48,TextAlign=ContentAlignment.MiddleLeft});
        left.Controls.Add(list);left.Controls.Add(find);
        var plot=new HistoryChart();var output=OutputBox();output.Name="clinicResult";
        var body=new Panel{Dock=DockStyle.Fill};body.Controls.Add(output);body.Controls.Add(plot);
        var actions=new[]{"应用健康","更新影响","硬件曲线","游戏低帧","复现验收"};
        var tabs=new Button[actions.Length];int page=initial,ticket=0;
        AppClinic data=demo;
        var rows=new List<Tuple<string,Func<Task<string>>>>();
        var channels=new Dictionary<string,string>{{"CPU","CPU 温度"},{"GPU","GPU 温度"},{"Commit","内存提交率"},{"Battery","电池损耗"},{"Clock","显卡频率"},{"Fan","风扇转速"}};
        var refresh=new Timer();win.Disposed+=(s,e)=>refresh.Dispose();
        Action render=null,load=null;
        var start=Command("开始五分钟复现",()=>{
            if(demo!=null || busy)return;
            if(!running || !App.HasSensors())throw new InvalidOperationException("请先启动两个记录服务。");
            if(Tracking.DeepUntil()>DateTime.UtcNow)throw new InvalidOperationException("已在深度诊断中，请等待本次采集结束。");
            Change("deep5",()=>{
                DateTime until=Tracking.DeepUntil();
                if(until<=DateTime.UtcNow)return;
                try{AppClinic.Mark(Tracking.Folder,until.AddMinutes(-5));if(!win.IsDisposed){page=4;search.Clear();load();}}
                catch(Exception ex){if(!win.IsDisposed)output.Text="复现时间未能保存　"+ex.Message;}
            });
        },true);
        start.Name="startTrial";
        var inspect=Command("查看相关问题",()=>{
            if(demo!=null || data==null)return;
            var item=data.apps.FirstOrDefault(x=>x.ToString()==(string)list.SelectedItem);
            var f=item==null?null:item.faults.FirstOrDefault();
            using(var view=ProblemWindow(Recorder.DefaultRoot,Tracking.Folder,true,f==null?null:f.key))view.ShowDialog(win);
        });
        var filtered=new List<Tuple<string,Func<Task<string>>>>();
        Action filter=()=>{
            ticket++;list.BeginUpdate();list.Items.Clear();filtered.Clear();plot.Visible=false;
            foreach(var item in rows.Where(x=>x.Item1.IndexOf(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0)){
                filtered.Add(item);list.Items.Add(item.Item1);
            }
            list.EndUpdate();
            if(list.Items.Count>0)list.SelectedIndex=0;
            else output.Text=page==4?"复现验收　点击下方按钮后，切回目标程序，按原操作复现。五分钟后自动对比前台活动、同期故障和游戏采样。每次只调整一个条件。":"暂无匹配的有效记录。";
        };
        search.TextChanged+=(s,e)=>filter();
        list.SelectedIndexChanged+=async(s,e)=>{
            int i=list.SelectedIndex;if(i<0 || i>=filtered.Count)return;
            int current=++ticket;plot.Visible=false;output.Text="正在对照记录…";
            try{
                string text=await filtered[i].Item2();
                if(!win.IsDisposed && ticket==current){output.Text=text;output.Select(0,0);}
            }catch(Exception ex){if(!win.IsDisposed && ticket==current)output.Text="记录不可用　"+ex.Message;}
        };
        render=()=>{
            if(data==null)return;
            var snapshot=data;var now=DateTime.UtcNow;var day=now.ToLocalTime().Date;
            head.Text=actions[page]+"    /    "+new[]{"最近 30 天","变更前后各 7 天","最近 14 天","采样窗口","每轮 5 分钟"}[page];
            for(int i=0;i<tabs.Length;i++){((FlatActionButton)tabs[i]).Variant=page==i?ActionStyle.Primary:ActionStyle.Secondary;tabs[i].Invalidate();}
            inspect.Visible=page==0;start.Visible=page==4;
            rows.Clear();
            Action<string,Func<string>> add=(label,read)=>rows.Add(Tuple.Create(label,new Func<Task<string>>(()=>Task.FromResult(read()))));
            if(page==0)foreach(var a in snapshot.apps)add(a.ToString(),()=>{
                var samples=a.use.ToLookup(x=>new DateTime(x.to,DateTimeKind.Utc).ToLocalTime().Date);
                plot.Bind("前台观察时长 · 分钟"," 分钟",day,Enumerable.Range(-29,30).Select(i=>{
                    var d=day.AddDays(i);return samples.Contains(d)?(double?)(samples[d].Sum(x=>x.to-x.from)/6e8):null;
                }).ToArray());plot.Visible=true;
                return a.Report(now);
            });
            if(page==1)foreach(var c in snapshot.history.changes.Take(180))
                rows.Add(Tuple.Create(c.ToString(),new Func<Task<string>>(()=>Task.Run(()=>snapshot.history.Compare(c)))));
            if(page==2){
                int id=0;
                foreach(var channel in snapshot.sensors.Where(x=>channels.ContainsKey(x.kind)).GroupBy(x=>new{x.device,x.kind}).Take(40)){
                    string kind=channel.Key.kind,name=channels[kind],unit=kind=="Fan"?" RPM":kind=="Clock"?" MHz":kind=="CPU" || kind=="GPU"?" °C":"%";
                    add((++id).ToString("00")+"    "+name,()=>{
                        var daily=channel.ToLookup(x=>new DateTime(x.at,DateTimeKind.Utc).ToLocalTime().Date);
                        plot.Bind("每日中位数 · "+name,unit,day,Enumerable.Range(-13,14).Select(i=>{
                            var sorted=daily[day.AddDays(i)].OrderBy(x=>x.value).ToArray();
                            return sorted.Length>0?(double?)sorted[sorted.Length/2].value:null;
                        }).ToArray());plot.Visible=true;
                        return "每日曲线　包含所有负载区间，空白表示没有读数。以下按可比负载单独计算。\r\n"+DeviceTrend.Report(channel,now);
                    });
                }
            }
            if(page==3)foreach(var g in snapshot.history.games.OrderByDescending(x=>x.Last).Take(90))
                add(g.name+"   "+AppClinic.Local(g.Last.Ticks),()=>{
                    plot.Bind("各采样窗口 · 1% Low"," FPS",day,g.rounds.Select(x=>GamePulse.Group(new[]{x}).Low(100)).ToArray(),true);
                    plot.Visible=true;
                    return "全场已采样部分　平均 "+GamePerformance.Rate(g.Mean)+" FPS    ·    1% Low "+GamePerformance.Rate(g.Low(100))+" FPS\r\n"+
                        GamePulse.Report(g,snapshot.history.rounds);
                });
            if(page==4)foreach(var run in snapshot.runs)add(AppClinic.Local(run.Ticks)+"    复现",()=>snapshot.Trial(run,DateTime.UtcNow));
            filter();
        };
        for(int i=0;i<actions.Length;i++){
            int n=i;tabs[i]=Command(actions[i],()=>{page=n;search.Clear();render();});tabs[i].Name="clinic"+i;bar.Controls.Add(tabs[i]);
        }
        load=async()=>{
            if(!bar.Enabled)return;
            bar.Enabled=tools.Enabled=left.Enabled=false;ticket++;refresh.Stop();output.Text="正在读取本机记录…";
            try{
                if(demo==null)data=await Task.Run(()=>{var x=new AppClinic();x.Load();return x;});
                if(win.IsDisposed)return;
                render();
                if(data.runs.Length>0 && demo==null){
                    double ms=(data.runs[0].AddSeconds(312)-DateTime.UtcNow).TotalMilliseconds;
                    if(ms>0 && ms<=312000){refresh.Interval=(int)Math.Max(100,ms);refresh.Start();}
                }
            }catch(Exception ex){if(!win.IsDisposed)output.Text="读取失败　"+ex.Message;}
            finally{if(!win.IsDisposed)bar.Enabled=tools.Enabled=left.Enabled=true;}
        };
        refresh.Tick+=(s,e)=>{refresh.Stop();load();};
        tools.Controls.AddRange(new Control[]{start,inspect,Command("刷新记录",load),new Label{Text="输入文字筛选左侧列表    ·    仅使用本机数据",AutoSize=true,ForeColor=t.TextMuted,Margin=new Padding(12,9,0,0)}});
        win.Controls.AddRange(new Control[]{body,left,tools,bar,head});win.Shown+=(s,e)=>load();return win;
    }
}
