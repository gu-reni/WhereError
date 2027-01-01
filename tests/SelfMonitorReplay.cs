using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Counter=ProcessComparison.Counter;

internal static class SelfMonitorReplay {
    static void Check(bool ok,string why){
        if(!ok)throw new Exception(why);
        Console.WriteLine("PASS self monitor "+why);
    }
    static string Temp(){return Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE-Self-"+Guid.NewGuid())).FullName;}
    internal static void Run(bool ui){
        string root=Temp();
        try{
            var now=DateTime.UtcNow;var monitor=new SelfMonitor();
            var c=new Counter{name="WhereError.exe",born=now.AddHours(-1).ToFileTimeUtc(),privateBytes=52*1048576,handles=305,threads=8};
            var rows=new Dictionary<int,Counter>{{1,c},{2,new Counter{name="Other.exe",born=1}}};
            string path=Path.Combine(root,SelfMonitor.FileName);
            monitor.Observe(root,now.AddMinutes(-1).Ticks,rows);
            Check(new SelfMonitor.Item(1,c,File.ReadAllText(path),now.Ticks,2).cpu<0,"warmup not zero");
            c.cpu=3*TimeSpan.TicksPerSecond;c.ioWrite=1048576;
            monitor.Observe(root,now.Ticks,rows);
            string cache=File.ReadAllText(path);
            Check(File.ReadAllLines(path).Length==2 && !cache.Contains(".exe"),"own counters only");
            var item=new SelfMonitor.Item(1,c,cache,now.Ticks,2);
            Check(item.cpu==2.5 && item.write==1,"CPU normalized and IO delta measured");
            Check(new SelfMonitor.Item(1,c,cache,now.AddMinutes(2).Ticks,2).cpu<0,"stale rates unavailable");
            c.born++;
            Check(new SelfMonitor.Item(1,c,cache,now.Ticks,2).cpu<0,"PID reuse");
            c.born--;
            monitor.Observe(root,now.AddMinutes(3).Ticks,rows);
            Check(new SelfMonitor.Item(1,c,File.ReadAllText(path),now.AddMinutes(3).Ticks,2).cpu<0,"resume gap");
            var report=Path.Combine(root,RunReports.CurrentName);
            File.WriteAllText(report,"记录自检　本次服务启动以来 · 传感器过期 2 次\r\n关注　样本缺失");
            Check(SelfMonitor.HealthReport(root,DateTime.UtcNow.AddSeconds(1),c.born).Contains("样本缺失"),"capture warnings");
            Check(SelfMonitor.HealthReport(root,DateTime.UtcNow.AddHours(1),c.born).Contains("不能判断"),"stale health");
            File.WriteAllBytes(Path.Combine(root,"data"),new byte[1048576]);
            Check(SelfMonitor.Storage(root).Contains(1.0.ToString("F2")+" MiB") && SelfMonitor.Storage(Path.Combine(root,"missing")).Contains("已读部分"),"bounded storage accounting");
            if(ui)foreach(var theme in new[]{UiTheme.LightMode,UiTheme.DarkMode}){
                var result=new SelfMonitor.Result{stamp="12:00:00",health="样本缺失"};
                for(int i=0;i<3;i++)result.items[i]=item;
                using(var page=new Dashboard(false,true){Theme=theme})
                using(var view=page.CreateMonitorWindow(()=>result)){
                    view.Opacity=0;view.ShowInTaskbar=false;view.Size=view.MinimumSize;view.Show(page);
                    var total=view.Controls.Find("monitorTotal0",true).Single();
                    var wait=Stopwatch.StartNew();
                    while(total.Text=="—" && wait.ElapsedMilliseconds<3000){Application.DoEvents();System.Threading.Thread.Sleep(10);}
                    Check(total.Text.Contains("156") && total.Width>=180 && total.Height>=24 &&
                        view.Controls.Find("monitorHealth",true).Single().Text.Contains("样本缺失"),"minimum layout dark="+theme.Dark);
                    view.Close();
                }
            }
        }finally{Directory.Delete(root,true);}
    }
    internal static void Live(){
        string root=Temp();
        try{
            using(var proc=Process.GetCurrentProcess()){
                var before=ProcessComparison.Snapshot()[proc.Id];
                File.WriteAllBytes(Path.Combine(root,"test.bin"),new byte[512*1024]);
                var after=ProcessComparison.Snapshot()[proc.Id];
                Console.WriteLine("Self monitor live IO delta "+(after.ioWrite-before.ioWrite));
                Check(after.born==before.born && after.ioWrite-before.ioWrite>=512*1024,"real write transfer counter");
            }
            var data=SelfMonitor.Read(Recorder.DefaultRoot);
            Console.WriteLine("Self monitor services detected "+data.items.Count(i=>i.current!=null));
            Check(data.items[2].current==null,"replay host excluded from tray metrics");
        }finally{Directory.Delete(root,true);}
    }
}
