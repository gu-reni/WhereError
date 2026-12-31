using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;

internal static class FollowupReplay {
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);}
    internal static void Live(){
        using(var process=Process.GetCurrentProcess()){
            var before=AppUsage.Resolve(process.Id,DateTime.UtcNow.Ticks);
            Check(before!=null && before.identity.Length==64,"live application identity and version");
            Check(AppUsage.Resolve(process.Id,before.born-1)==null,"live PID reuse rejected");
            string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE-usage-"+Guid.NewGuid())).FullName;
            try{
                var usage=new AppUsage(dir);
                for(int n=0;n<2;n++){
                    using(var child=Process.Start(new ProcessStartInfo(process.MainModule.FileName,"-NoProfile -NonInteractive -Command Start-Sleep -Seconds 4"){
                        CreateNoWindow=true,UseShellExecute=false})){
                        // Process creation uses a finer clock than DateTime.UtcNow on some hosts.
                        // A window cannot receive focus before its process exists.
                        long born=child.StartTime.ToUniversalTime().Ticks;
                        if(!System.Threading.SpinWait.SpinUntil(()=>DateTime.UtcNow.Ticks>=born,1000))
                            throw new Exception("process clock ahead of focus clock");
                        long since=DateTime.UtcNow.Ticks;
                        Check(usage.Prepare(child.Id,since,since)==null,"new focus has no usage yet");
                        System.Threading.Thread.Sleep(2500);
                        usage.Prepare(child.Id,since,DateTime.UtcNow.Ticks)();
                        child.WaitForExit(8000);
                    }
                }
                var rows=AppUsage.Read(dir,before.identity).ToArray();
                Check(rows.Length==2 && rows[0].born!=rows[1].born,"two live process launches with simulated focus, rows="+rows.Length);
                Console.WriteLine("Real launches 2 sampled ms "+rows.Sum(x=>x.to-x.from)/TimeSpan.TicksPerMillisecond);
                Check(!File.ReadAllText(Path.Combine(dir,"foreground.tsv")).Contains(process.ProcessName),"usage log omits executable name");
            }finally{Directory.Delete(dir,true);}
        }
    }
    internal static void Run(bool ui){
        IssueReplay.Run(ui);
        string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE-change-"+Guid.NewGuid())).FullName;
        try{
            var at=new DateTime(2026,1,5,12,0,0,DateTimeKind.Local).ToUniversalTime();
            var index=new RecentProblems(dir);
            Func<int,string,ProblemFact> app=(n,v)=>new ProblemFact{app="demo.exe",kind="闪退",key="e"+n,incident="e"+n,
                identity="one",signature="module",version=v,occurred=at.AddMinutes(n).Ticks};
            var f=app(-1,"1.0");index.facts.Add(f);
            var m=new Followup(index,f,dir);
            m.Record(at,"设置",false);
            Check(m.View(m.items.Last()).Contains("数据不足"),"unused after change stays unknown");
            var sample=new AppUsage.Entry{identity="one",version="1.0",born=at.AddSeconds(-20).Ticks};
            Action<int> write=n=>AppUsage.Append(dir,sample,at.AddSeconds(n).Ticks,at.AddSeconds(n+4).Ticks);
            write(-10);write(-10);write(-2);write(3);
            sample.version="2.0";sample.born=at.AddSeconds(7).Ticks;write(8);
            var samples=AppUsage.Read(dir,"one").ToArray();
            Check(samples.Length==4 && !AppUsage.Read(dir,"other").Any(),"usage isolation and duplicate rejection");
            Check(AppUsage.Stats(samples,at.Ticks,false).Contains("启动 1 次") &&
                AppUsage.Stats(samples.Where(x=>x.version=="1.0"),at.Ticks,true).Contains("启动 0 次"),"no relaunch on focus return or crossing pivot");
            var test=new Followup(index,f,dir);test.Load(dir,false);
            Check(test.View(test.items.Single(x=>x.manual)).Contains("数据不足"),"other version cannot validate retest");
            sample.version="1.0";sample.born=at.AddSeconds(13).Ticks;
            for(int i=14;i<46;i+=4)write(i);
            test=new Followup(index,f,dir);test.Load(dir,false);
            Check(test.View(test.items.Single(x=>x.manual)).Contains("暂未复现"),"relaunch and 30 seconds of valid use");
            Check(AppUsage.Stats(AppUsage.Read(dir,"one").Where(x=>x.version=="1.0"),at.Ticks,true).Contains("启动 1 次"),"one start across many windows");
            File.AppendAllText(Path.Combine(dir,"foreground.tsv"),"one\t1.0\t1\t2\t3\nbroken\n");
            Check(AppUsage.Read(dir,"one").Count()==12,"invalid usage duration and stale rows excluded");
            m.Record(at.AddMinutes(1),"确认",true);
            index.facts.Add(app(2,"2.0"));index.facts.Add(app(3,"2.0"));
            RunReports.Write(Path.Combine(dir,Health.Changes),RunReports.Stamp(at)+"　新增或变更　demo");
            m=new Followup(index,f,dir);m.Load(dir,false);
            var text=m.View(m.items.First(x=>x.version=="2.0"));
            Check(text.Contains("同日有多项") && text.Contains("从该时刻起 2 次") && m.items.Any(x=>x.label.Contains("驱动观察")),"observed version comparison with concurrent changes");
            Check(m.View(m.items.Single(x=>x.resolved)).Contains("用户确认解决") && !m.View(m.items.Single(x=>x.resolved)).Contains("重开"),"different version cannot reopen");
            var repeat=app(4,"1.0");index.facts.Add(repeat);
            m=new Followup(index,f,dir);
            Check(m.View(m.items.Single(x=>x.resolved)).Contains("自动重开") && m.items.Count(x=>x.manual)==2,"confirmed issue reopened by same signature");
            var third=app(5,"1.0");index.facts.Add(third);
            var cards=ProblemCard.Build(index,dir,0);
            Check(cards.Length==2 && cards[0].title.Contains("3 次") && cards[0].title.Contains("确认后复发"),"one home card per signature and version after recurrence");
            Check(ProblemCard.Build(index,dir,5).Length==0 && ProblemCard.Category(new ProblemFact{kind="USB 启动失败"})==4,"home network and device scopes");
            index.facts.Remove(third);
            index.Set(repeat,"split");m=new Followup(index,f,dir);
            Check(!m.View(m.items.Single(x=>x.resolved)).Contains("重开"),"split evidence excluded from recurrence");
            var game=new ProblemFact{key="game",incident="game",kind="游戏卡顿",app="DemoGame",version="",signature="",identity="",occurred=at.Ticks};
            index.facts.Add(game);
            for(int i=-10;i<=11;i++){
                long end=at.AddSeconds(i*5+1).Ticks;
                Tracking.Record(dir,new FrameScene{from=end-4*TimeSpan.TicksPerSecond,to=end,gameStart=at.AddMinutes(-5).Ticks,
                    app=game.app,mode=Tracking.Game,state=i<=0?"已采样，发现帧异常":i==11?ProcessTraffic.Short:"有效"});
            }
            Tracking.Repair(game.app,at.ToLocalTime(),"更改画质","复测",Path.Combine(dir,"repairs.tsv"));
            var gameView=new Followup(index,game,dir);gameView.Load(dir,false);
            string compare=gameView.View(gameView.items.Single(x=>x.label.Contains("更改画质")));
            Check(compare.Contains("-100") && compare.Contains("短停顿 1 次") && compare.Contains("10 / 10"),"integrated game comparison excludes straddling window and separates short stalls");
            if(ui)using(var page=new Dashboard(false))using(var dialog=page.FollowupWindow(dir,dir,index,f,false)){
                dialog.ShowInTaskbar=false;dialog.Opacity=0;dialog.Show(page);
                var box=dialog.Controls.Find("followupText",true).Single();
                var timer=Stopwatch.StartNew();
                while(box.Text.StartsWith("正在") && timer.ElapsedMilliseconds<5000){Application.DoEvents();System.Threading.Thread.Sleep(10);}
                Check(box.Text.Contains("用户确认解决"),"followup dialog restores last manual mark");
                dialog.Close();
            }
        }finally{Directory.Delete(dir,true);}
    }
}
