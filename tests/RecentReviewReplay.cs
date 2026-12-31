using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;

internal static class RecentReviewReplay {
    static void Check(bool ok,string title){
        if(!ok)throw new Exception(title);
        Console.WriteLine("PASS "+title);
    }
    static void Ready(Control c){
        var watch=Stopwatch.StartNew();
        do{Application.DoEvents();System.Threading.Thread.Sleep(10);}while(!c.Enabled && watch.ElapsedMilliseconds<5000);
        if(!c.Enabled)throw new Exception("recent review timed out");
    }
    internal static void Run(bool ui){
        string root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE-review-"+Guid.NewGuid())).FullName;
        try{
            DateTime now=new DateTime(2026,1,2,0,1,0,DateTimeKind.Local).ToUniversalTime(),boot=now.AddHours(-2);
            Func<int,string> read=n=>RecentReview.Read(root,root,boot,now,n,false);
            string empty=read(2);
            Check(empty.Contains("缺少有效系统采样") && empty.Contains("没有可确认的同期网络探测") && empty.Contains("没有可核对的同期帧窗口"),"review distinguishes missing sampling from good performance");
            var reports=new RunReports(root,boot);reports.Initialize();
            Action<int,string> crash=(sec,name)=>reports.Add(new Fact{
                provider="Application Error",id=1000,time=now.AddSeconds(sec),record=1000+sec,
                fields=new Dictionary<string,string>{{"AppName",name},{"AppVersion","1.2"},{"ModuleName","edit.dll"},{"ExceptionCode","c0000005"},{"AppPath",@"C:\Test\"+name}}
            },new List<Fact>());
            crash(-600,"Old.exe");crash(-210,"Before.exe");crash(-120,"First.exe");crash(-5,"Recent.exe");crash(3,"Future.exe");
            string session=Path.Combine(root,"sessions",Recorder.BootKey(boot));
            var sample=new Sample{utc=now.AddSeconds(-50).Ticks,metrics=new Dictionary<string,double>{{"CPU load %",89},{"Memory available GiB",2}},
                scene=new FrameScene{from=now.AddSeconds(-55).Ticks,to=now.AddSeconds(-51).Ticks,state="有效帧不足",pauseFrom=now.AddSeconds(-51).Ticks,pauseUntil=now.AddSeconds(-36).Ticks}};
            string log=Path.Combine(session,sample.utc.ToString("D19")+"-1234.log");
            File.WriteAllText(log,Recorder.Encode(sample)+"\n"+"corrupt\n");
            File.WriteAllText(Path.Combine(root,NetworkMonitor.ReportName),
                "近期时间线\r\n"+RunReports.Stamp(now.AddSeconds(-4))+"  网关 2 ms / 公网 A 8 ms / B 13 ms\r\n"+
                RunReports.Stamp(now.AddMinutes(-4))+"  网关 303 ms / 公网 A 301 ms / B 311 ms　双目标波动\r\n");
            string result=read(2);
            Check(result.Contains("已记录 2 次问题") && result.Contains("First.exe") && result.Contains("Recent.exe") &&
                !result.Contains("Future.exe") && !result.Contains("Before.exe"),"recent review across midnight respects UTC limits and ignores future reports");
            Check(result.Contains("先试") && result.Contains("89%") && result.Contains("2 GiB") && result.Contains("采样缺口") &&
                result.Contains("有效帧不足") && result.Contains("计划内未采样") && result.Contains("网关 2 ms") && !result.Contains("303 ms"),"review measurements, probe scope, gaps and pauses");
            Check(read(5).Contains("已记录 3 次问题") && read(10).Contains("已记录 4 次问题") && read(5).Contains("网关 303 ms"),"wider review windows include earlier evidence");
            Check(!Directory.Exists(Path.Combine(root,"problem-index")),"review never writes an index");
            var data=new RecentProblems(root);data.Load(root,16,false);
            data.Set(data.facts.First(f=>f.app=="First.exe"),"hide");
            Check(!read(2).Contains("First.exe"),"review respects excluded evidence");
            ReportFiles.Delete(root,ReportFiles.Id(root,data.facts.First(f=>f.app=="Recent.exe").path));
            Check(!read(2).Contains("Recent.exe") && read(2).Contains("没有明确匹配的问题"),"review respects deleted reports");
            var games=Directory.CreateDirectory(Path.Combine(root,"reports",StutterReports.Folder)).FullName;
            string game=Path.Combine(games,"2026-01-02_00-00-00_游戏会话_演示_自动卡顿线索.txt");
            string report="WhereError · 游戏会话　最近卡顿 2026-01-02 00:00:16.320　chrome\r\n"+
                "应用帧提交波动　chrome（PID 2048） 前台画面冻结线索。\r\n帧异常区间　2026-01-02 00:00:16.320 至 2026-01-02 00:00:17.170";
            File.WriteAllText(game,report);
            string desktop=read(2);
            Check(desktop.Contains("桌面帧间隔") && desktop.Contains("没有明确匹配的问题") && !desktop.Contains("游戏卡顿"),"desktop redraw remains a clue in review");
            File.WriteAllText(game,report.Replace("chrome","DemoGame"));
            Check(read(2).Contains("DemoGame · 游戏卡顿"),"game evidence stays visible in review");
            Check(RecentReview.Read(root,root,now.AddSeconds(-30),now,2,false).Contains("跨越开机"),"review discloses a boot boundary");
            if(!ui)return;
            using(var page=new Dashboard(false)){
                page.Opacity=0;page.ShowInTaskbar=false;page.Show();page.Size=page.MinimumSize;
                var button=page.Controls.Find("recentReview",true).Single();
                Check(button.Visible && button.Parent.Controls.Cast<Control>().Where(c=>c!=button).All(c=>!button.Bounds.IntersectsWith(c.Bounds)),"review action fits minimum dashboard");
                using(var dialog=page.ReviewWindow(read)){
                    dialog.Opacity=0;dialog.ShowInTaskbar=false;dialog.Show(page);dialog.Size=dialog.MinimumSize;
                    var span=(ComboBox)dialog.Controls.Find("reviewSpan",true).Single();
                    var body=dialog.Controls.Find("reviewResult",true).Single();
                    Ready(span);
                    Check(body.Text.StartsWith("近 2 分钟") && span.SelectedIndex==0 && body.Top>=span.Parent.Bottom,"review opens on last two minutes");
                    span.SelectedIndex=2;Ready(span);
                    Check(body.Text.Contains("Old.exe") && body.Text.StartsWith("近 10 分钟"),"changing interval refreshes review");
                    dialog.Close();
                }
            }
            using(var tray=new Dashboard(false,true))
            using(var dialog=tray.ReviewWindow(read)){
                tray.ShowInTaskbar=false;tray.Opacity=0;tray.Show();
                dialog.Opacity=0;dialog.ShowInTaskbar=false;
                dialog.Shown+=(o,e)=>dialog.BeginInvoke(new Action(()=>{
                    Ready(dialog.Controls.Find("reviewSpan",true).Single());
                    dialog.DialogResult=DialogResult.Cancel;
                }));
                dialog.ShowDialog(tray);
                Check(!tray.Visible && tray.Controls.Count==0 && dialog.Controls.Find("reviewResult",true).Single().Text.StartsWith("近 2 分钟"),
                    "tray review does not initialize the dashboard");
            }
        }finally{Directory.Delete(root,true);}
    }
}
