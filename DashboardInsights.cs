using System;
using System.Linq;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Dashboard {
    void OpenInsights(int startPage=0){
        using(var view=InsightsWindow(Recorder.DefaultRoot,Tracking.Folder,null,DateTime.Today,startPage)){
            view.ShowDialog(this);
        }
    }
    internal Form InsightsWindow(string root,string folder,HistoryInsights preview,DateTime today,int startPage=0){
        var t=Theme;var win=ReviewShell("稳定性日历");
        win.Name="insights";win.Size=new Size(1050,752);win.MinimumSize=new Size(920,660);
        var title=UiTheme.Type(23,true);var medium=UiTheme.Type(15,true);
        win.Disposed+=(o,e)=>{title.Dispose();medium.Dispose();};
        var header=new Label{Dock=DockStyle.Top,Height=40,Font=title,Text="稳定性日历"};
        var subtitle=new Label{Dock=DockStyle.Top,Height=36,ForeColor=t.TextMuted,Text="正在核对本机记录…",AutoEllipsis=true};
        var bar=Toolbar();bar.Enabled=false;
        var grid=Grid(2);grid.AutoSize=false;
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,54));grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,46));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var left=new RoundedPanel{BackColor=t.Surface,Edge=t.Border,Dock=DockStyle.Fill,Padding=new Padding(18),Margin=new Padding(0,0,7,0)};
        var right=new RoundedPanel{BackColor=t.Surface,Edge=t.Border,Dock=DockStyle.Fill,Padding=new Padding(18),Margin=new Padding(7,0,0,0)};
        var heading=new Label{Font=medium,Dock=DockStyle.Top,Height=36,ForeColor=t.AccentTeal,Text="当天记录"};
        var text=new RichTextBox{Dock=DockStyle.Fill,ReadOnly=true,BorderStyle=BorderStyle.None,DetectUrls=false,Font=UiTheme.Type(14),ScrollBars=RichTextBoxScrollBars.Vertical};text.Name="insightDetails";text.BackColor=t.Surface;text.ForeColor=t.TextSecondary;
        var scores=Grid(3);scores.Dock=DockStyle.Top;scores.Height=86;scores.AutoSize=false;scores.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var figures=new Label[3];
        var num=UiTheme.Type(21,true,true);win.Disposed+=(o,e)=>num.Dispose();
        for(int k=0;k<3;k++){
            scores.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
            var tile=new RoundedPanel{Dock=DockStyle.Fill,BackColor=t.SurfaceSub,Edge=t.Border,Margin=new Padding(0,0,k==2?0:5,10),Padding=new Padding(7)};
            figures[k]=new Label{Dock=DockStyle.Fill,Font=num,TextAlign=ContentAlignment.MiddleCenter,ForeColor=k==0?t.AccentTeal:t.TextPrimary};
            tile.Controls.Add(figures[k]);tile.Controls.Add(new Label{Dock=DockStyle.Top,Height=20,TextAlign=ContentAlignment.MiddleCenter,ForeColor=t.TextMuted});
            scores.Controls.Add(tile,k,0);
        }
        Action<string[],string[]> stats=(labels,numbers)=>{
            for(int k=0;k<3;k++){figures[k].Text=numbers[k];figures[k].Parent.Controls[1].Text=labels[k];}
        };
        right.Controls.Add(new ReportPane(text));right.Controls.Add(scores);right.Controls.Add(heading);
        grid.Controls.Add(left,0,0);grid.Controls.Add(right,1,0);
        var calendar=new Panel{Dock=DockStyle.Fill,BackColor=t.Surface};
        var switcher=Grid(3);switcher.Dock=DockStyle.Top;switcher.AutoSize=false;switcher.Height=48;
        switcher.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));switcher.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));switcher.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var month=new Label{Dock=DockStyle.Fill,Font=medium,TextAlign=ContentAlignment.MiddleCenter};
        var legend=new Label{Dock=DockStyle.Bottom,Height=42,TextAlign=ContentAlignment.MiddleLeft,ForeColor=t.TextMuted,Text="数字为问题条数    ·    绿色标记为有记录    ·    浅色为缺少记录"};
        var dates=Grid(7);dates.AutoSize=false;dates.RowCount=7;
        for(int i=0;i<7;i++){
            dates.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/7));
            dates.RowStyles.Add(i==0?new RowStyle(SizeType.Absolute,32):new RowStyle(SizeType.Percent,100f/6));
            dates.Controls.Add(new Label{Dock=DockStyle.Fill,Text="一二三四五六日"[i].ToString(),TextAlign=ContentAlignment.MiddleCenter,ForeColor=t.TextMuted},i,0);
        }
        var days=new Button[42];
        var selected=today.Date;
        var model=preview;
        int page=0,serial=0;
        var list=new ListBox{Dock=DockStyle.Fill,BorderStyle=BorderStyle.None,IntegralHeight=false,BackColor=t.Surface,ForeColor=t.TextPrimary,
            Name="insightList",HorizontalScrollbar=true,Font=UiTheme.Type(14),ItemHeight=35,DrawMode=DrawMode.OwnerDrawFixed};
        list.DrawItem+=(o,e)=>{
            if(e.Index<0 || e.Index>=list.Items.Count)return;
            bool active=(e.State&DrawItemState.Selected)!=0;
            using(var br=new SolidBrush(t.Surface))e.Graphics.FillRectangle(br,e.Bounds);
            if(active)UiPaint.Box(e.Graphics,Rectangle.Inflate(e.Bounds,-2,-2),7,UiTheme.Over(t.AccentTealSoft,t.Surface));
            UiPaint.Caption(e.Graphics,list.Items[e.Index].ToString(),list.Font,Rectangle.Inflate(e.Bounds,-10,0),active?t.AccentTeal:t.TextSecondary,true);
        };
        int chosen=-1;
        string gameText="";
        var plot=new ReviewGraph{Dock=DockStyle.Bottom,Height=248,BackColor=t.Surface,TabStop=true,Cursor=Cursors.Hand,Name="frameWindows",AccessibleName="采样窗口，点击或左右键查看详情"};
        var sceneButton=Command("核对所选窗口的硬件读数",()=>{});
        Action<int> inspect=index=>{
            var g=list.SelectedItem as GamePerformance;
            if(g==null || page!=1)return;
            chosen=Math.Max(Math.Max(0,g.rounds.Length-48),Math.Min(index,g.rounds.Length-1));
            text.Text=GamePulse.Selected(g.rounds[chosen],chosen)+"\r\n\r\n"+gameText;
            text.Select(0,0);sceneButton.Enabled=true;plot.Invalidate();
        };
        sceneButton.Name="gameScene";sceneButton.Dock=DockStyle.Bottom;
        sceneButton.Click+=async(o,e)=>{
            var g=list.SelectedItem as GamePerformance;
            if(g==null || chosen<0)return;
            int k=chosen,ticket=serial;
            sceneButton.Enabled=false;
            try{
                var value=preview!=null?"示例窗口   /   CPU 52%    GPU 84%    内存提交率 61%":await Task.Run(()=>GamePulse.Context(root,g.rounds[k]));
                if(!win.IsDisposed && serial==ticket && k==chosen)text.Text=GamePulse.Selected(g.rounds[k],k)+"\r\n\r\n"+value+"\r\n\r\n"+gameText;
            }catch(Exception){if(!win.IsDisposed && serial==ticket && k==chosen)text.Text="现场暂不可读。\r\n"+gameText;}
            finally{if(!win.IsDisposed)sceneButton.Enabled=chosen>=0;}
        };
        sceneButton.Enabled=false;
        plot.MouseDown+=(o,e)=>{
            var g=list.SelectedItem as GamePerformance;
            if(g==null)return;
            plot.Focus();
            int n=Math.Min(48,g.rounds.Length);
            inspect(g.rounds.Length-n+n*e.X/Math.Max(1,plot.Width));
        };
        plot.KeyDown+=(o,e)=>{
            if(e.KeyCode==Keys.Left || e.KeyCode==Keys.Right){inspect(chosen+(e.KeyCode==Keys.Right?1:-1));e.Handled=true;}
        };
        plot.Paint+=(o,e)=>{
            var g=list.SelectedItem as GamePerformance;
            if(g==null || !plot.Visible)return;
            int w=plot.Width,h=plot.Height-56;
            if(w<=0 || h<=0)return;
            var values=g.rounds.Reverse().Take(48).Reverse().ToArray();
            double max=Math.Max(1,values.Max(x=>x.p99Us));
            UiPaint.Caption(e.Graphics,"窗口帧间隔   /   P50 与 P99",medium,new Rectangle(2,0,w,28),t.TextPrimary,true);
            float step=(float)w/values.Length;
            using(var a=new SolidBrush(t.AccentBlue))using(var b=new SolidBrush(t.AccentTeal)){
                for(int j=0;j<values.Length;j++){
                    float x=step*(j+.5f),width=Math.Min(20,step*.65f);
                    float y=(float)(h*values[j].p99Us/max),m=(float)(h*values[j].medianUs/max);
                    if(j+g.rounds.Length-values.Length==chosen)using(var hi=new SolidBrush(t.Warn))e.Graphics.FillRectangle(hi,x-width/2,30+h-y,width,y);
                    else e.Graphics.FillRectangle(a,x-width/2,30+h-y,width,y);
                    e.Graphics.FillRectangle(b,x-width/2,30+h-m,width,m);
                }
            }
            UiPaint.Caption(e.Graphics,"点击查看   ·   最近 "+values.Length+" 窗口   ·   最高 "+(max/1000).ToString("0.00")+" ms",Font,new Rectangle(0,h+32,w,23),t.TextMuted,true);
        };
        plot.Resize+=(o,e)=>plot.Invalidate();
        var help=OutputBox();help.BackColor=t.Surface;help.ForeColor=t.TextSecondary;
        var signal=Command("读取当前 Wi-Fi 信号",()=>{});
        signal.Dock=DockStyle.Bottom;signal.Name="readSignal";
        signal.Click+=async(o,e)=>{
            signal.Enabled=false;
            string info=await Task.Run(()=>LinkReview.Signal());
            if(win.IsDisposed)return;
            signal.Enabled=true;if(page==4)text.Text=info+"\r\n\r\n"+model.network;
        };
        left.Controls.AddRange(new Control[]{calendar,list,plot,help,signal,sceneButton});
        Action refresh=null;
        var prev=Command("上月",()=>{selected=new DateTime(selected.Year,selected.Month,1).AddMonths(-1);refresh();});
        var next=Command("下月",()=>{selected=new DateTime(selected.Year,selected.Month,1).AddMonths(1);refresh();});
        switcher.Controls.Add(prev,0,0);switcher.Controls.Add(month,1,0);switcher.Controls.Add(next,2,0);
        calendar.Controls.AddRange(new Control[]{dates,switcher,legend});
        refresh=()=>{
            var first=new DateTime(selected.Year,selected.Month,1);
            var start=first.AddDays(-(((int)first.DayOfWeek+6)%7));
            month.Text=selected.ToString("yyyy 年  M 月");
            prev.Enabled=first.Year>2000;next.Enabled=first.AddMonths(1)<=today;
            for(int i=0;i<42;i++){
                var day=start.AddDays(i);int count=model.Count(day);
                var button=days[i];button.Tag=day;button.Visible=day.Month==first.Month;
                button.Enabled=day<=today;button.Text=day.Day+(count==0?"":"\n"+count+" 条");
                button.AccessibleName=day.ToShortDateString()+" "+count+" 条";
                button.BackColor=day==selected?t.AccentTeal:count>0?UiTheme.Over(t.WarnBg,t.Surface):model.Known(day)?UiTheme.Over(t.AccentTealSoft,t.Surface):t.SurfaceSub;
                button.ForeColor=day==selected?Color.White:count>0?t.Warn:model.Known(day)?t.AccentTeal:t.TextMuted;
            }
            heading.Text=selected.ToString("M 月 d 日")+"    /    当天记录";
            stats(new[]{"问题记录","图形窗口","变更记录"},new[]{model.Count(selected).ToString(),
                model.rounds.Count(x=>x.at.ToLocalTime().Date==selected).ToString(),model.changes.Count(x=>x.at.ToLocalTime().Date==selected).ToString()});
            text.Text=model.Day(selected);
        };
        for(int i=0;i<42;i++){
            var day=new Button{FlatStyle=FlatStyle.Flat,Font=medium,Dock=DockStyle.Fill,Margin=new Padding(3),Name="day"+i};
            day.FlatAppearance.BorderSize=0;day.Click+=(o,e)=>{selected=(DateTime)day.Tag;refresh();};
            dates.Controls.Add(day,i%7,1+i/7);days[i]=day;
        }
        list.SelectedIndexChanged+=async(o,e)=>{
            int id=++serial;
            if(list.SelectedIndex<0)return;
            if(page==1){
                var item=(GamePerformance)list.SelectedItem;
                stats(new[]{"平均 FPS","1% Low","0.1% Low"},new[]{GamePerformance.Rate(item.Mean),GamePerformance.Rate(item.Low(100)),GamePerformance.Rate(item.Low(1000))});
                chosen=-1;sceneButton.Enabled=false;
                gameText=GamePulse.Report(item,model.rounds)+"\r\n\r\n"+item.Describe(model.games.Skip(list.SelectedIndex+1).FirstOrDefault(x=>x.name==item.name));
                text.Text=gameText;
                plot.Invalidate();
            }
            if(page==2){
                var change=(HistoryInsights.Change)list.SelectedItem;
                text.Text="正在对照前台活动和故障…";
                try{
                    string result=await Task.Run(()=>model.Compare(change));
                    if(!win.IsDisposed && serial==id && page==2)win.BeginInvoke(new Action(()=>{if(!win.IsDisposed && serial==id && page==2)text.Text=result;}));
                }catch(Exception){if(!win.IsDisposed && serial==id && page==2)win.BeginInvoke(new Action(()=>{if(!win.IsDisposed && serial==id && page==2)text.Text="变更对照读取不完整。";}));}
            }
        };
        var names=new[]{"稳定性日历","游戏性能","更新影响","资源增长","网络分段","硬件趋势"};
        var buttons=new FlatActionButton[names.Length];
        Action<int> show=i=>{
            page=i;serial++;header.Text=names[i];
            for(int j=0;j<buttons.Length;j++){buttons[j].Variant=i==j?ActionStyle.Primary:ActionStyle.Secondary;buttons[j].Invalidate();}
            subtitle.Text=new[]{"按日期查看故障、采样、变更与处理记录。未发现问题不代表全天正常。","仅统计确认前台的采样窗口，无法代表整场帧率。","点击左侧变更，对照相邻时间段的故障和游戏表现。","持续增长是排查线索，不能单独证明资源泄漏。","复用现有探测和系统事件。无线信号仅读取当前质量，不保存网络名称。","按设备与负载区间比较，读数缺失时保留空白。"}[i];
            scores.Visible=i==0 || (i==1 && model.games.Length>0);calendar.Visible=i==0;list.Visible=i==1 || i==2;plot.Visible=i==1;help.Visible=i>=3;signal.Visible=i==4;sceneButton.Visible=i==1;
            list.Items.Clear();heading.Text=new[]{"当天记录","采样表现","变更前后","近期观察","分段诊断","两周对照"}[i];
            if(i==0)refresh();
            if(i==1 || i==2){
                list.Items.AddRange(i==1?(object[])model.games:model.changes.ToArray());
                list.HorizontalExtent=list.Items.Cast<object>().Select(x=>TextRenderer.MeasureText(x.ToString(),list.Font).Width+36).DefaultIfEmpty(0).Max();
                if(list.Items.Count>0)list.SelectedIndex=0;
                else text.Text=i==1?"尚无可用帧窗口。保持游戏在前台运行，稍后重新打开本页。":"没有可用的更新或版本记录。"+model.warning;
            }
            if(i==3){
                help.Text="识别持续增长\r\n\r\n01    按进程和启动时间分开观察。\r\n\r\n02    核对私有内存、句柄、线程是否持续增加，是否在负载结束后回落。\r\n\r\n03    观察前台图形对象。GDI 用于绘图，USER 包括窗口、菜单等对象。\r\n\r\n建议在相同操作下复测，保留出现增长时的任务与时间。";
                text.Text=model.resources;
            }
            if(i==5){
                help.Text="如何判断变化\r\n\r\n01    比较相似负载\r\nCPU 与 GPU 按负载分组。不同显卡和传感器各自对照。\r\n\r\n02    看变化是否持续\r\n两边都至少有两个采样日和六次读数才提示变化。\r\n\r\n03    逐一排查\r\n温度上升时，先核对环境、风扇、电源与频率。\r\n\r\n存储健康见本页下方，驱动更新与网络事件可切换上方页面核实。";
                text.Text=model.devices;
            }
            if(i==4){
                help.Text="排查顺序\r\n\r\n01    本机和无线链路\r\n检查网卡重置、Wi-Fi 断开与信号质量。\r\n\r\n02    网关和公网\r\n检查延迟是否同步升高，核对后台带宽占用。\r\n\r\n03    DNS 和目标服务\r\n域名解析失败与公网探测无响应需要分别判断。";
                text.Text=model.network;
            }
        };
        for(int i=0;i<names.Length;i++){
            int index=i;buttons[i]=(FlatActionButton)Command(names[i],()=>show(index));
            buttons[i].Name="insightTab"+i;bar.Controls.Add(buttons[i]);
        }
        win.Controls.AddRange(new Control[]{grid,bar,subtitle,header});
        grid.Visible=false;
        win.Shown+=async(o,e)=>{
            try{
                if(model==null){
                    var loaded=new HistoryInsights();await Task.Run(()=>loaded.Load(root,folder,true));model=loaded;
                }
                if(win.IsDisposed)return;
                grid.Visible=true;bar.Enabled=true;show(startPage);
            }catch(Exception ex){if(!win.IsDisposed)subtitle.Text="本机记录加载不完整。"+ex.GetType().Name;}
        };
        FadeIn(win);return win;
    }
}
