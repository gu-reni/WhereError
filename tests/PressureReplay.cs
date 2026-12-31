using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Counter=ProcessComparison.Counter;

internal static class PressureReplay {
    // Force collection only in the disposable replay host, never in the tray.
    static void FocusHandles(){
        var pipe="WhereError.TestFocus."+Guid.NewGuid().ToString("N");
        using(var tracker=new ForegroundTracker(pipe))
        using(var process=System.Diagnostics.Process.GetCurrentProcess()){
            Func<int> handles=()=>{process.Refresh();return process.HandleCount;};
            Action collect=()=>{GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();};
            for(int i=0;i<12;i++)ForegroundTracker.Read(pipe);
            collect();
            int baseline=handles(),max=baseline,received=0;
            for(int i=0;i<600;i++){
                if(ForegroundTracker.Read(pipe)!=null)received++;
                if(i%50==49)max=Math.Max(max,handles());
            }
            collect();
            int final=handles();
            Console.WriteLine("Focus pipe received "+received+" handles "+baseline+" / "+max+" / "+final);
            Check(received>=570 && final<=baseline+50,"bounded foreground pipe handles after finalization");
        }
    }
    internal static void Live(){
        FocusHandles();
        var pipe="WhereError.TestBusy."+Guid.NewGuid().ToString("N");
        int calls=0;
        using(var blocked=new System.Threading.ManualResetEvent(false))
        using(var release=new System.Threading.ManualResetEvent(false))
        using(var done=new System.Threading.ManualResetEvent(false))
        using(var tracker=new ForegroundTracker(pipe,(id,since,at)=>{
            if(System.Threading.Interlocked.Increment(ref calls)!=1)return null;
            return delegate{blocked.Set();release.WaitOne(3000);done.Set();};
        })){
            try{
                Check(ForegroundTracker.Read(pipe)!=null && blocked.WaitOne(1000),"usage work started after reply");
                Check(ForegroundTracker.Read(pipe)!=null && !done.WaitOne(0),"foreground replies while usage write blocked");
            }finally{release.Set();done.WaitOne(4000);}
        }
        var monitor=new DesktopPressure();
        var paging=new PagingEvidence{available=384,total=8192};
        var retained=new List<byte[]>();
        using(var self=System.Diagnostics.Process.GetCurrentProcess()){
            long now=DateTime.UtcNow.Ticks,born=self.StartTime.ToUniversalTime().Ticks;
            for(int n=0;n<2;n++)monitor.Observe(now-(2-n)*30*TimeSpan.TicksPerSecond,12,paging,"外接电源",Tracking.Normal,0,0,null,null,4);
            for(int n=0;n<2;n++){
                var before=ProcessComparison.Snapshot();
                var clock=System.Diagnostics.Stopwatch.StartNew();
                var block=new byte[24*1024*1024];
                for(int j=0;j<block.Length;j+=4096)block[j]=1;
                retained.Add(block);
                System.Threading.Thread.Sleep(1050);
                var after=ProcessComparison.Snapshot();
                var result=monitor.Observe(DateTime.UtcNow.Ticks,12,paging,"外接电源",Tracking.Normal,self.Id,born,before,after,clock.Elapsed.TotalSeconds);
                Console.WriteLine("Measured MiB growth "+(after[self.Id].privateBytes-before[self.Id].privateBytes)/1048576.0);
                Console.WriteLine("Clock delta "+(DateTime.FromFileTimeUtc(after[self.Id].born).Ticks-born)+" self "+after[self.Id].name+" "+result.kind+" "+result.context.Contains("前台"));
                Check(result.context.IndexOf("前台 "+self.ProcessName,StringComparison.OrdinalIgnoreCase)>=0,"live process identity and committed growth under simulated pressure "+n);
            }
        }
        GC.KeepAlive(retained);
    }
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);}
    internal static void Run(){
        var boot=new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc);
        long born=boot.ToFileTimeUtc();
        var first=new Dictionary<int,Counter>{{4,new Counter{name="Export",born=born}},{8,new Counter{name="Browser",born=born}}};
        var last=new Dictionary<int,Counter>{{4,new Counter{name="Export",born=born,cpu=36000000L*Environment.ProcessorCount}},
            {8,new Counter{name="Browser",born=born,privateBytes=35*1048576L,read=45*1048576L}}};
        var p=new PagingEvidence{available=6000,total=16000,latency=1,queue=0,input=0,reads=0};
        var monitor=new DesktopPressure();
        int seconds=0;
        Func<double,string,PressureWindow> observe=(cpu,power)=>monitor.Observe(boot.AddSeconds(seconds+=30).Ticks,cpu,p,power,Tracking.Normal,4,boot.Ticks,first,last,4);
        Func<double,PressureWindow> sample=cpu=>observe(cpu,"外接电源");
        Check(sample(99).kind=="" && sample(8).kind=="","isolated CPU peak stays a reading");
        for(int i=0;i<11;i++)sample(8);
        Check(sample(98).readings.Contains("中位数　CPU 8%"),"same power local baseline");
        Check(observe(98,"电池").readings.Contains("样本不足"),"battery baseline separate");
        Check(sample(98).kind=="" && sample(98).kind=="","no pressure inherited across power changes");
        var high=sample(98);
        Check(high.kind==DesktopPressure.Loaded && high.context.Contains("前台 Export") && high.context.Contains("主动任务"),"intentional foreground export not diagnosed as slow");
        Check(sample(96).context.Contains("2 个压力窗口"),"recurring process with matching creation time");
        last[4].born++;
        Check(!sample(95).context.Contains("Export"),"reused PID excluded");last[4].born=born;
        seconds+=360;
        Check(sample(98).kind=="","sleep gap resets streak");
        p.available=420;
        sample(20);sample(20);
        Check(sample(20).kind==DesktopPressure.Tight,"low available memory alone does not prove paging");
        p.input=450;p.reads=48;
        sample(20);sample(20);
        var pressure=sample(20);
        Check(pressure.kind==DesktopPressure.Paging && pressure.context.Contains("后台 Browser") && pressure.context.Contains("35 MiB"),"page-in with sustained low memory and background growth");
        p.available=6000;p.input=0;p.reads=0;p.latency=50;p.queue=0.2;
        Check(sample(30).kind=="","disk latency without queue stays unconfirmed");
        p.queue=3;sample(30);sample(30);
        Check(sample(30).kind==DesktopPressure.Disk,"sustained storage wait independent of frames");
        var normal=new DesktopPressure();
        var quiet=new PagingEvidence{available=8192,total=16384,latency=1,queue=0.05,input=5,reads=1};
        var download=new TrafficWindow{top=new[]{new TrafficRate{pid=8,name="Download",down=64000000}}};
        for(int n=1;n<=12;n++)download.pressure=normal.Observe(boot.AddSeconds(30*n).Ticks,22,quiet,"外接电源",
            Tracking.Normal,4,boot.Ticks,first,last,4);
        Check(download.pressure.kind=="" && !download.pressure.context.Contains("Browser"),"download without latency or pressure does not implicate a process");
        var game=normal.Observe(boot.AddSeconds(390).Ticks,22,quiet,"外接电源",Tracking.Game,4,boot.Ticks,first,last,4);
        Check(game.readings.Contains("样本不足") && !download.pressure.readings.Contains("样本不足"),"desktop and enhanced game baselines separate");
        var expired=normal.Observe(boot.AddHours(2).Ticks,22,quiet,"外接电源",Tracking.Normal,4,boot.Ticks,first,last,4);
        Check(expired.readings.Contains("样本不足"),"baseline expires after inactive hour");
        var gap=monitor.Observe(boot.AddSeconds(seconds+30).Ticks,-1,null,"供电未知",Tracking.Game,0,0,null,null,4);
        Check(gap.kind=="" && gap.readings.Contains("未知"),"missing counters not treated as normal");
        var start=new Fact{id=100,fields=new Dictionary<string,string>{{"BootStartTime",boot.ToString("o")},{"BootTime","65432"},{"MainPathBootTime","32000"},{"BootPostBootTime","33432"}}};
        var services=new List<Fact>{
            new Fact{provider="Service Control Manager",id=7000,time=boot.AddSeconds(12),fields=new Dictionary<string,string>{{"param1","ExampleSvc"}}},
            new Fact{provider="Microsoft-Windows-Power-Troubleshooter",id=1,time=boot.AddSeconds(65)},
            new Fact{provider="Service Control Manager",id=7000,time=boot.AddSeconds(85),fields=new Dictionary<string,string>{{"param1","WakeOnly"}}}};
        string summary=BootPerformance.Describe(boot,start,services);
        Check(summary.Contains("32 秒") && summary.Contains("ExampleSvc") && !summary.Contains("WakeOnly") && summary.Contains("登录相关分段"),"startup duration, login gaps, service failure and wake boundary");
        Check(BootPerformance.Describe(boot.AddHours(1),start,null).Contains("耗时未知"),"other boot cannot supply timing");
        var folder=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WhereError-pressure-"+Guid.NewGuid())).FullName;
        try{
            var bank=new PerformanceBaseline("test");
            for(int i=0;i<12;i++)bank.Learn(0,boot.AddMinutes(i).Ticks,10+i,7000,1);
            var stampAt=boot.AddMinutes(12).Ticks;
            string checkpoint=bank.Checkpoint(stampAt);
            Check(checkpoint!=null && bank.Checkpoint(stampAt)==null && !checkpoint.Contains("Browser"),"baseline checkpoint bounded and free of process names");
            var writer=new DesktopHistory(folder,boot);
            writer.Observe(new TrafficWindow{pressure=new PressureWindow{at=stampAt},referenceData=checkpoint},stampAt);
            writer.Save();
            var restart=new PerformanceBaseline("test");restart.Restore(folder,stampAt);
            var stats=restart.Read(0,stampAt);
            Check(stats.cpu.count==12 && stats.cpu.median==15.5 && stats.cpu.p90==20,"baseline persists and restores median and percentile");
            var different=new PerformanceBaseline("other");different.Restore(folder,stampAt);
            Check(different.Read(0,stampAt).cpu.count==0 && restart.Read(4,stampAt).cpu.count==0,"device and supply isolation after restart");
            var longTerm=new PerformanceBaseline();
            for(int i=0;i<20;i++)longTerm.Learn(0,boot.AddMinutes(16*i).Ticks,20,5000,1);
            Check(longTerm.Read(0,boot.AddHours(8).Ticks).cpu.count==20 && longTerm.Read(0,boot.AddDays(2).Ticks).cpu.count==0,"sparse 24-hour fallback expires");
            var adaptive=new DesktopPressure();
            for(int n=0;n<12;n++)adaptive.baseline.Learn(0,boot.AddSeconds(n*30).Ticks,15,6000,2);
            last[8].cpu=3000000L*Environment.ProcessorCount;
            PressureWindow result=null;
            for(int n=12;n<16;n++)result=adaptive.Observe(boot.AddSeconds(n*30).Ticks,76,quiet,"外接电源",Tracking.Normal,4,boot.Ticks,first,last,4);
            Check(result.kind==DesktopPressure.Loaded && result.context.Contains("前台 Export") && result.context.Contains("后台 Browser") &&
                result.context.Contains("覆盖 8 秒"),"adaptive load with concurrent foreground and background contributors");
            Check(adaptive.baseline.Read(0,result.at).cpu.count==12,"pressure does not train its own baseline");
            last[8].cpu=0;
            var reports=new RunReports(folder,boot);reports.Initialize();
            var data=new DesktopHistory(folder,boot);
            var packet=new TrafficWindow{pressure=pressure,bootSummary=summary};
            var decoded=Recorder.Decode(Recorder.Encode(new Sample{traffic=packet}));
            data.Observe(decoded.traffic,pressure.at);data.Observe(decoded.traffic,pressure.at);data.Save();
            var stored=new DesktopHistory(folder,boot).View(new[]{new ProblemFact{kind="软件无响应",app="Test.exe",occurred=pressure.at}});
            Check(stored.Contains("Test.exe") && stored.Contains("ExampleSvc") && stored.Split(new[]{DesktopPressure.Paging},StringSplitOptions.None).Length==2,"one pressure interval persists with concurrent hang after restart");
            Check(data.Current(pressure.at+TimeSpan.TicksPerMinute*2).Contains("等待"),"stale window marked unavailable");
            Check(ReportFiles.Reports(folder).Count()==0,"pressure summaries create no incident reports");
            var index=new RecentProblems(folder);
            data.Observe(new TrafficWindow{pressure=high},pressure.at);
            data.Include(index);
            Check(index.Groups(false).Single().Single().kind==DesktopPressure.Paging,"pressure surfaces in recent problems");
            var loadOnly=new DesktopHistory(folder,boot);
            loadOnly.Observe(new TrafficWindow{pressure=high},high.at);loadOnly.Save();
            var second=new RecentProblems(folder);loadOnly.Include(second);
            Check(second.facts.Count==1,"CPU-only export not presented as an incident");
            second.facts.Add(new ProblemFact{kind="软件无响应",app="Editor",occurred=high.at,key="test"});
            loadOnly.Include(second);
            Check(second.facts.Any(f=>f.kind==DesktopPressure.Loaded && f.original.Contains("Editor")),"high CPU with simultaneous hang shown as correlation");
            for(int n=1;n<=40;n++){
                long stamp=boot.AddMinutes(60+n).Ticks;
                data.Observe(new TrafficWindow{pressure=new PressureWindow{at=stamp,since=stamp-TimeSpan.TicksPerMinute,kind=DesktopPressure.Disk}},stamp);
                if(n%8==0)data.Save();
            }
            var bounded=new RecentProblems(folder);
            data.Include(bounded);
            Check(bounded.facts.Count==32 && bounded.facts.All(f=>f.kind==DesktopPressure.Disk),"bounded pressure history replaces oldest intervals");
        }finally{Directory.Delete(folder,true);}
    }
}
