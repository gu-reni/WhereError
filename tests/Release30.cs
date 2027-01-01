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
