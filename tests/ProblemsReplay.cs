using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Diagnostics;

internal static class ProblemsReplay {
    internal static void Live(){
        DateTime now=DateTime.UtcNow;
        var events=Analysis.Events(now.AddDays(-30),now,"(Provider[@Name='Application Error'] and EventID=1000) or (Provider[@Name='Application Hang'] and EventID=1002)",64,"Application");
        var popups=Analysis.Events(now.AddDays(-30),now,"Provider[@Name='Application Popup'] and EventID=26",64);
        var launches=popups.Where(e=>EventProgress.FailedLaunch(e)!="").ToList();
        Console.WriteLine("Real events (bounded): crash "+events.Count(e=>e.id==1000)+" hang "+events.Count(e=>e.id==1002)+" launch "+launches.Count);
        events.AddRange(launches);
        if(events.Count==0)return;
        string root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE-events-"+Guid.NewGuid())).FullName;
        try{
            var start=now.AddDays(-31);
            for(int i=0;i<2;i++){
                var sink=new RunReports(root,start);sink.Initialize();
                foreach(var ev in events)sink.Add(ev,new List<Fact>());
                var index=new RecentProblems(root);index.Load(root,256,i==0);
                Check(index.facts.Count==events.Count,"real local event archive replay "+i);
                if(i==0)Console.WriteLine("Real events with reliable signature "+index.facts.Count(f=>f.signature!=""));
            }
        }finally{Directory.Delete(root,true);}
    }
    static void Check(bool ok,string title){if(!ok)throw new Exception(title);Console.WriteLine("PASS "+title);}
    internal static void Run(bool ui){
        string root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE30-"+Guid.NewGuid())).FullName;
        try{
            var reader=new SensorService.Reader();
            var packet=Recorder.Utf8.GetBytes(Recorder.Encode(new Sample{utc=1,metrics=new Dictionary<string,double>{{"CPU load %",12}}}));
            var one=reader.Decode(packet);
            Check(one!=null && object.ReferenceEquals(one,reader.Decode(packet)),"unchanged sensor sample skips JSON parsing");
            packet[50]^=1;
            Check(reader.Decode(packet)==null,"changed packet with stale checksum rejected");
            Check(reader.Decode(Recorder.Utf8.GetBytes(Recorder.Encode(new Sample{utc=2}))).utc==2,"new sensor packet replaces prior sample");
            var start=new DateTime(2026,1,1,23,58,0,DateTimeKind.Local).ToUniversalTime();
            var reports=new RunReports(root,start);reports.Initialize();
            var fields=new Dictionary<string,string>{{"AppName","Office.exe"},{"AppVersion","1.2"},{"ModuleName","edit.dll"},{"ExceptionCode","c0000005"},{"AppPath",@"C:\Test\Office.exe"}};
            var crash=new Fact{provider="Application Error",id=1000,time=start.AddSeconds(5),record=22,fields=fields};
            var none=new List<Fact>();
            reports.Add(crash,none);reports.Add(crash,none);
            Func<bool,RecentProblems> load=rebuild=>{var index=new RecentProblems(root);index.Load(root,100,rebuild);return index;};
            var first=load(false);
            Check(first.facts.Count==1 && first.Groups(false).Length==1,"one saved failure");
            var again=new RunReports(root,start);again.Initialize();again.Add(crash,none);
            var cached=load(false);
            cached.facts.AddRange(first.facts);
            Check(cached.Groups(false).Single().Length==1,"restart and repeated facts");
            var item=first.facts.Single();
            first.Set(item,"hide");
            Check(load(true).Groups(false).Length==0 && load(false).Groups(true).Length==1,"exclusion survives rebuild");
            first.Set(item,"");
            ReportFiles.Delete(root,ReportFiles.Id(root,item.path));
            var replay=new RunReports(root,start);replay.Initialize();replay.Add(crash,none);
            Check(load(false).facts.Count==0 && load(true).facts.Count==0,"delete, replay and rebuild");
            crash.time=start.AddMinutes(1);replay.Add(crash,none);
            Check(load(false).facts.Count==1,"record number reused after rotation");
            fields["IntegratorReportId"]=Guid.NewGuid().ToString();
            for(int i=0;i<2;i++){
                crash.record=23+i;crash.time=start.AddMinutes(3+i);replay.Add(crash,none);
                fields.Remove("IntegratorReportId");
            }
            var repeated=load(false);
            var trio=repeated.Groups(false).Single();
            Check(trio.Length==3 && trio.First().At.Date!=trio.Last().At.Date,"three matching crashes across midnight");
            var wer=new Fact{provider="Windows Error Reporting",id=1001,time=crash.time,record=99,
                fields=new Dictionary<string,string>{{"P1","Office.exe"},{"ReportId",trio[1].reportId},{"EventName","APPCRASH"}}};
            repeated.Corroborate(new[]{wer});
            Check(repeated.facts.Count==4 && repeated.Groups(false).Single().Length==3,"matching WER adds evidence without incrementing recurrence");
            repeated.Corroborate(new[]{new Fact{provider=wer.provider,id=1001,fields=new Dictionary<string,string>{{"ReportId",Guid.NewGuid().ToString()}}}});
            Check(repeated.facts.Count==4,"unmatched WER ignored");
            Check(!RunReports.Read(trio[0].path).Contains(@"C:\Test"),"path stays out of report");
            repeated.Set(trio[1],"split");
            Check(load(true).Groups(false).Length==2,"split survives rebuild");
            repeated.Set(trio[1],"");
            replay.Add(new Fact{time=crash.time,record=25,provider="Application Hang",id=1002,fields=fields},none);
            fields["AppVersion"]="1.3";crash.record=26;replay.Add(crash,none);
            fields["AppVersion"]="1.2";fields["AppPath"]=@"D:\Test\Office.exe";crash.record=27;replay.Add(crash,none);
            fields["AppName"]="Player.exe";fields["AppPath"]=@"D:\Test\Player.exe";crash.record=28;replay.Add(crash,none);
            fields.Remove("AppVersion");crash.record=29;replay.Add(crash,none);
            Check(load(false).Groups(false).Length==6,"hang, version, path, simultaneous app and missing version stay distinct");
            var popup=new Fact{time=start.AddMinutes(7),record=30,provider="Application Popup",id=26,
                fields=new Dictionary<string,string>{{"Caption","Player.exe - 应用程序错误"},{"Message","程序已正常退出"}}};
            replay.Add(popup,none);
            replay.Add(new Fact{time=popup.time,provider="Process Exit",id=1,fields=fields},none);
            Check(load(true).facts.Count==8,"no verdict from fast exit or generic popup");
            popup.fields["Message"]="应用程序无法正常启动(0xc000007b)。";replay.Add(popup,none);
            var result=load(false);
            Check(result.Groups(false).Length==7 && result.facts.Single(f=>f.kind=="启动失败").app=="Player.exe","explicit startup evidence");
            File.WriteAllText(Directory.GetFiles(Path.Combine(root,"problem-index"),"*.json")[0],"corrupt");
            Check(load(false).facts.Count==9,"damaged cache rebuild");
            if(ui){
                var cards=ProblemCard.Build(result,root,1);
                var repeatCard=cards.Single(c=>c.title.Contains("3 次"));
                using(var owner=new Dashboard(false))
                using(var home=owner.ProblemWindow(root,root,false,repeatCard.key)){
                    owner.BindHome(cards);
                    home.Opacity=0;home.ShowInTaskbar=false;home.Show(owner);
                    var detail=home.Controls.Find("problemDetail",true).Single();
                    var timer=Stopwatch.StartNew();
                    while(!detail.Text.Contains("edit.dll") && timer.ElapsedMilliseconds<5000){Application.DoEvents();System.Threading.Thread.Sleep(10);}
                    Check(detail.Text.Contains("edit.dll"),"home card opens the corresponding problem");
                    home.Close();
                }
                using(var tray=new Dashboard(false,true)){
                    tray.ShowInTaskbar=false;tray.Opacity=0;tray.Show();
                    Check(!tray.Visible && tray.Controls.Count==0,"tray does not create dashboard pages");
                    tray.Show();Application.DoEvents();
                    Check(tray.Visible && tray.Controls.Find("recentProblems",true).Length==1,"first reveal builds dashboard");
                    tray.Hide();tray.Show();
                    Check(tray.Controls.Find("recentProblems",true).Length==1,"repeated reveal reuses dashboard");
                }
                using(var page=new Dashboard(false))
                using(var dialog=page.ProblemWindow(root,root,false)){
                    dialog.Opacity=0;dialog.ShowInTaskbar=false;dialog.Show(page);
                    var list=(ListView)dialog.Controls.Find("problemList",true).Single();
                    var detail=(RichTextBox)dialog.Controls.Find("problemDetail",true).Single();
                    var clock=Stopwatch.StartNew();
                    while(list.Items.Count==0 && clock.ElapsedMilliseconds<5000){Application.DoEvents();System.Threading.Thread.Sleep(10);}
                    Check(list.Items.Count==7 && detail.Text.Contains("启动失败") && detail.Text.Contains("先试"),"recent problems loads grouped rows and first evidence");
                    Check(dialog.Controls.Find("openGuide",true).Single().Enabled,"first selection enables guide after asynchronous loading");
                    list.Items[0].Selected=false;
                    list.Items.Cast<ListViewItem>().Single(i=>i.SubItems[2].Text=="3").Selected=true;
                    Application.DoEvents();
                    Check(detail.Text.Contains("edit.dll") && detail.Height>85,"select repeated problem and inspect signature");
                    bool opened=false;
                    using(var timer=new Timer{Interval=100}){
                        var wait=Stopwatch.StartNew();
                        timer.Tick+=(o,e)=>{
                            var modal=dialog.OwnedForms.FirstOrDefault();
                            if(modal==null)return;
                            var box=modal.Controls.Find("patternText",true).FirstOrDefault();
                            if(box!=null && box.Text.StartsWith("正在") && wait.ElapsedMilliseconds<4000)return;
                            opened=box!=null && box.Text.Contains("软件闪退") && !box.Text.Contains("无法完成本地对照");
                            timer.Stop();modal.Close();
                        };
                        timer.Start();
                        ((Button)dialog.Controls.Find("openPatterns",true).Single()).PerformClick();
                    }
                    Check(opened,"recurring comparison reachable from repeated crash");
                    Check(dialog.Controls.Find("openConflicts",true).Single().Enabled && dialog.Controls.Find("openErrorCodes",true).Single().Enabled,
                        "conflict analysis and code lookups enabled for software crashes");
                    using(var viewer=page.PatternsWindow(root,root,result,result.facts.First(f=>f.kind=="软件闪退"),true)){
                        viewer.Opacity=0;viewer.ShowInTaskbar=false;viewer.Show(page);
                        clock.Restart();
                        while(viewer.Controls.Find("formattedReport",true).Length==0 && clock.ElapsedMilliseconds<5000){Application.DoEvents();System.Threading.Thread.Sleep(10);}
                        var report=(RichTextBox)viewer.Controls.Find("formattedReport",true).Single();
                        Check(report.ReadOnly && report.Text.Contains("数据不足"),"conflict view shows limitations in read-only report");
                    }
                    opened=false;
                    using(var timer=new Timer{Interval=100}){
                        timer.Tick+=(o,e)=>{
                            var modal=dialog.OwnedForms.FirstOrDefault();
                            if(modal==null)return;
                            var box=modal.Controls.Find("performanceText",true).FirstOrDefault();
                            opened=box!=null && box.Text.Contains("开机、登录与后台服务");
                            timer.Stop();modal.Close();
                        };
                        timer.Start();
                        ((Button)dialog.Controls.Find("openPerformance",true).Single()).PerformClick();
                    }
                    Check(opened,"performance and startup dialog reachable from recent problems");
                    dialog.Close();
                }
            }
            var burst=Enumerable.Range(1,100).Select(i=>new Fact{provider="Application Error",id=1000,fields=fields,record=100+i,time=start.AddMinutes(8)}).ToList();
            EventProgress.Query query=(from,to,where,count,log,newest)=>{
                var match=System.Text.RegularExpressions.Regex.Match(where,@"EventRecordID > (\d+)");
                long last=match.Success?long.Parse(match.Groups[1].Value):0;
                return (newest?burst.AsEnumerable().Reverse():burst).Where(f=>f.time>=from && f.record>last).Take(count).ToList();
            };
            var watch=Stopwatch.StartNew();
            for(int i=0;i<4;i++){
                var cursor=new EventProgress(root,start,"Application","EventID=1000");
                Check(cursor.Pump(start.AddMinutes(10),f=>replay.Add(f,none),query)==(i<3),"bounded cursor restart "+i);
            }
            Check(load(true).facts.Count==109,"100 failures with timestamp ties and overlapping newest-first replay");
            Console.WriteLine("100 failures and rebuild ms "+watch.ElapsedMilliseconds);
            string bulk=Directory.CreateDirectory(Path.Combine(root,"bulk")).FullName;
            string appDir=Directory.CreateDirectory(Path.Combine(bulk,"reports",RunReports.AppFolder,Recorder.BootKey(start))).FullName;
            for(int day=0;day<100;day++){
                var time=start.AddDays(day);
                string path=Path.Combine(appDir,RunReports.FileStamp(time)+"_软件崩溃_Office.exe_当日汇总.txt");
                File.WriteAllText(path,string.Join(RunReports.Divider,Enumerable.Range(1,100).Select(n=>
                    RunReports.Stamp(time.AddSeconds(n))+"  软件崩溃  Office.exe\r\nWindows 应用程序日志  Application Error / 1000 / 记录号 "+n+
                    "\r\n程序名称  Office.exe\r\n程序版本  1.2\r\n异常代码  c0000005\r\n故障模块  edit.dll\r\n程序标识  "+trio[0].identity)));
            }
            foreach(bool rebuild in new[]{true,false}){
                watch.Restart();
                var index=new RecentProblems(bulk);index.Load(bulk,128,rebuild);
                Check(index.Groups(false).Single().Length==10000,"10k records "+(rebuild?"rebuild":"cached query"));
                Console.WriteLine("10k ms "+watch.ElapsedMilliseconds);
            }
        }finally{Directory.Delete(root,true);}
    }
}
