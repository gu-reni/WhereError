using System;
using System.Drawing;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Windows.Forms;

internal sealed partial class Dashboard {
    static void ExampleShot(Form view,string output,string file,Func<bool> ready){
        using(view){
            view.ShowInTaskbar=false;view.Location=new Point(-8000,0);view.StartPosition=FormStartPosition.Manual;
            var owner=view.Owner;view.Owner=null;view.Show(owner);
            var clock=Stopwatch.StartNew();
            do{Application.DoEvents();System.Threading.Thread.Sleep(10);}while((clock.ElapsedMilliseconds<300 || !ready()) && clock.ElapsedMilliseconds<5000);
            if(!ready())throw new Exception("Preview not ready "+file+" "+view.Visible+" "+string.Join(" - ",view.Controls.Cast<Control>().Select(c=>c.Text)));
            CaptureRelease(view,Path.Combine(output,file+".png"));
        }
    }
    internal static void Preview30(string output){
        Application.EnableVisualStyles();Directory.CreateDirectory(output);
        string root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE-Screens-"+Guid.NewGuid())).FullName;
        try{
            var start=new DateTime(2026,12,12,9,0,0,DateTimeKind.Local).ToUniversalTime();
            var store=new RunReports(root,start);store.Initialize();
            for(int i=0;i<6;i++){
                string app=new[]{"Notes.exe","Studio.exe","Canvas.exe","DeskEdit.exe","DeskEdit.exe","DeskEdit.exe"}[i];
                store.Add(new Fact{provider="Application Error",id=1000,record=22+i,time=start.AddMinutes(12+i*32),
                    fields=new Dictionary<string,string>{{"AppName",app},{"AppVersion","2.4.1"},{"ModuleName","editor.dll"},{"ExceptionCode","c0000005"},{"AppPath",@"C:\Demo\"+app}}},new List<Fact>());
            }
            foreach(string path in ReportFiles.Reports(root)){
                string content=System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(path),@"发现 UTC  \d+","发现 UTC  "+start.AddMinutes(172).AddSeconds(12).Ticks);
                File.WriteAllText(path,content,Recorder.Utf8);
                File.SetLastWriteTimeUtc(path,start.AddMinutes(172).AddSeconds(12));
            }
            var index=new RecentProblems(root);index.Load(root,64,false);
            var f=index.Groups(false).First()[0];
            using(var page=new Dashboard(false,true)){
                if(Path.GetFileName(output)=="v3.7"){
                    var clinic=Review37Replay.Demo();
                    foreach(int i in new[]{0,2}){
                        page.Theme=i==0?UiTheme.LightMode:UiTheme.DarkMode;
                        var window=page.ClinicWindow(clinic,i);window.Owner=page;
                        ExampleShot(window,output,i==0?"profile":"hardware",()=>window.Controls.Find("dailyChart",true).Single().Visible);
                    }
                    return;
                }
                if(Path.GetFileName(output)=="v3.5" || Path.GetFileName(output)=="v3.6"){
                    var day=start.ToLocalTime().Date;
                    var sample=InsightsReplay.Demo(day);
                    page.Theme=UiTheme.DarkMode;
                    for(int i=0;i<sample.rounds.Length;i++)for(int n=0;n<sample.rounds[i].slowUs.Length;n++)
                        sample.rounds[i].slowUs[n]-=i*10+n;
                    var games=page.InsightsWindow(root,root,sample,day,1);games.Owner=page;
                    ExampleShot(games,output,"game",()=>games.Controls.Find("insightDetails",true).Single().Text.Contains("采样概览"));
                    page.Theme=UiTheme.LightMode;
                    if(Path.GetFileName(output)=="v3.6"){
                        sample.devices="硬件趋势   /   前七天 → 最近七天\r\n\r\n01   CPU 温度    负载 40–59%\r\n中位读数   58 °C → 62 °C    样本 37 / 44\r\n\r\n02   GPU 温度    负载 60–79%\r\n中位读数   65 °C → 74 °C    样本 24 / 28\r\n同负载区间温度升高，复测时核对环境、通风和频率。";
                        var trends=page.InsightsWindow(root,root,sample,day,5);trends.Owner=page;
                        ExampleShot(trends,output,"trend",()=>trends.Controls.Find("insightDetails",true).Single().Text.Contains("趋势"));
                    }
                    page.startHidden=false;page.EnsureSurface();page.homeDue=DateTime.MaxValue;page.ClientSize=new Size(1210,830);
                    page.ShowInTaskbar=false;page.Location=new Point(-8000,0);page.StartPosition=FormStartPosition.Manual;
                    page.Show();page.refresh.Stop();Application.DoEvents();
                    page.week[0].Set(new[]{0,1,2,1,1,3,2});page.week[1].Set(new[]{0,0,1,0,0,2,1});page.week[2].Set(new[]{0,1,0,0,0,0,0});
                    page.healthSummary.Set("设备状态   ·   有一项待核对","显卡驱动曾恢复一次");
                    page.latestIncident.Set("最近异常   ·   游戏卡顿","Skyline Demo    15:12");
                    page.cpuCard.Set("57","正常",false,"5 分钟峰值 64 °C","负载 32%",new double[]{42,46,44,51,56,55,64,59,57},.57);
                    page.gpuCard.Set("49","正常",false,"5 分钟峰值 58 °C","无热限制",new double[]{32,39,37,43,41,48,58,47,49},.49);
                    page.countCard.Set("128","活跃",false,"帧探测已采样","网络已更新",new double[]{70,84,100,91,120,112,128},.94);
                    page.detail.Visible=false;page.action.Text="暂停记录";page.action.Glyph=UiIcon.Pause;
                    page.SetAttention(1);
                    var cards=ProblemCard.Build(index,root,0);
                    cards[0].note="已确认    ·    近 7 天 3 次    ·    保存工作后，停用最近添加的扩展并复测。";
                    page.BindHome(cards);
                    page.incidents.Items.Clear();page.incidents.Text="";
                    page.sampleState.Text="常规采样 5 秒 · 15:15:30";page.stageSub.Text="演示数据    /    采样正常";
                    CaptureRelease(page,Path.Combine(output,"home.png"));
                    return;
                }
                if(Path.GetFileName(output)=="v3.4"){
                    var r=Review34Replay.Demo();
                    var v=page.RecapWindow(root,r.target,false,r);
                    ExampleShot(v,output,"review",()=>v.Controls.Find("clue",true).Single().Text.Length>0);
                    page.Theme=UiTheme.DarkMode;
                    var book=page.Handbook(null);
                    ExampleShot(book,output,"guide",()=>book.Controls.Find("manualQuery",true).Single().Visible);
                    return;
                }
                if(Path.GetFileName(output)=="v3.3"){
                    var day=start.ToLocalTime().Date;
                    var sample=InsightsReplay.Demo(day);
                    var calendar=page.InsightsWindow(root,root,sample,day);calendar.Owner=page;
                    ExampleShot(calendar,output,"calendar",()=>calendar.Controls.Find("insightTab0",true).Single().Enabled);
                    page.Theme=UiTheme.DarkMode;
                    var games=page.InsightsWindow(root,root,sample,day);games.Owner=page;
                    games.Shown+=(o,e)=>((Button)games.Controls.Find("insightTab1",true).Single()).PerformClick();
                    ExampleShot(games,output,"game",()=>games.Controls.Find("insightDetails",true).Single().Text.Contains("采样概览"));
                    return;
                }
                if(Path.GetFileName(output)=="v3.2"){
                    var recap=new Recap(f);
                    for(int i=-60;i<=60;i+=2){
                        double peak=Math.Exp(-Math.Pow(i/13.0,2));
                        recap.points.Add(new Sample{utc=f.occurred+i*TimeSpan.TicksPerSecond,metrics=new Dictionary<string,double>{
                            {Recap.Cpu,24+Math.Sin(i*.64)*8+Math.Cos(i)*3+59*peak},{Recap.Memory,54+Math.Sin(i*.13)*5+37*peak},
                            {Recap.Dpc,.35+peak},{Recap.Isr,.1+peak*.28}}});
                    }
                    recap.notes.Add("11:51:56   Display / 4101\r\n显示驱动超时后恢复。对照版本变更并在相同负载下复测。");
                    var summary=page.RecapWindow(root,f,false,recap);summary.Owner=page;
                    ExampleShot(summary,output,"recap",()=>summary.Controls.Find("exportRecap",true).Single().Enabled);
                    page.Theme=UiTheme.DarkMode;
                    var risk=page.RiskWindow(root,new[]{"关注　DeskEdit.exe · 软件闪退　前 3 天 1 次 → 近 3 天 5 次。先核对近期变更。","关注　Canvas.exe · 软件无响应　前 3 天 0 次 → 近 3 天 3 次。核对等待链。"},
                        new[]{"关注　存储请求重试 · 7 天 5 次，近 24 小时 3 次。请备份并核对磁盘和连接。","系统盘　可用 75.2 GiB","存储状态　磁盘 0 · Windows 报告健康","介质计数　磁盘 0 · 报告磨损 12%，累计不可纠正读取 0","数据不足　当前硬件未提供 SMART 预测接口。"});
                    risk.Owner=page;ExampleShot(risk,output,"risk",()=>true);
                    return;
                }
                if(Path.GetFileName(output)=="v3.1"){
                    var at=new DateTime(f.occurred,DateTimeKind.Utc);
                    index.facts.Add(IncidentScene.Event(new Fact{provider="Display",id=4101,record=74,time=at.AddSeconds(-4)},at,false));
                    foreach(int delta in new[]{-32,-12,16}){
                        long tick=at.AddSeconds(delta).Ticks;
                        index.facts.Add(new ProblemFact{app=delta==16?"Canvas.exe":"Windows",key="sample"+delta,incident="sample"+delta,
                            occurred=tick,found=tick,kind=delta==16?"软件无响应":delta==-32?DesktopPressure.Tight:DesktopPressure.Paging,
                            source="示例记录",timeBasis="发生时间"});
                    }
                    var scene=page.SceneWindow(root,index,f,false);scene.Owner=page;
                    ExampleShot(scene,output,"timeline",()=>((ListBox)scene.Controls.Find("sceneRows",true).Single()).Items.Count>=2);
                    var result=new SelfMonitor.Result{stamp="11:52:00",health="示例数据 · 记录和传感器服务均在运行"};
                    for(int i=0;i<3;i++){
                        var c=new ProcessComparison.Counter{name="WhereError.exe",born=start.ToFileTimeUtc(),privateBytes=(53-i*8)*1048576,handles=391-i*57,threads=12-i};
                        result.items[i]=new SelfMonitor.Item(i+1,c,"",at.Ticks,8){cpu=.04+i*.01,write=3+i,from=at.AddMinutes(-1).Ticks,to=at.Ticks};
                    }
                    var monitor=page.CreateMonitorWindow(()=>result);monitor.Owner=page;
                    ExampleShot(monitor,output,"monitor",()=>monitor.Controls.Find("monitorTotal0",true).Single().Text.Contains("135"));
                    return;
                }
                var problems=page.ProblemWindow(root,root,false);
                problems.Owner=page;
                ExampleShot(problems,output,"problems",()=>problems.Controls.Find("openGuide",true).Single().Enabled);
                var guide=page.GuideWindow(root,root,index,f,false);guide.Owner=page;
                ExampleShot(guide,output,"guide",()=>guide.Controls.Find("guideRecord",true).Single().Enabled);
                page.Theme=UiTheme.DarkMode;
                var codes=page.ErrorWindow(f);codes.Owner=page;
                ExampleShot(codes,output,"errors",()=>true);
                var view=new Form{ClientSize=new Size(920,530),Padding=new Padding(14),Font=page.Font,BackColor=page.Theme.CanvasBg};
                view.Controls.Add(new ReportReader(page.Theme,"软件故障报告","DeskEdit.exe   ·   软件闪退\r\n2026-12-12 11:52:00    /    Windows 应用程序日志\r\n\r\n故障摘要\r\n同一版本在本次开机后记录了 3 次同类闪退。异常出现在 editor.dll。\r\n\r\n错误代码　0xC0000005\r\n程序访问了无效的内存地址。仅凭异常位置无法确定是哪个组件引起的。\r\n\r\n时间线\r\n10:48:00    首次记录\r\n11:20:00    再次发生\r\n11:52:00    最近发生\r\n\r\n建议\r\n"+f.Next));
                ExampleShot(view,output,"reader",()=>true);
            }
        }finally{Directory.Delete(root,true);}
    }
}
