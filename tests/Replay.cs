using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using System.Net;
using System.Net.Sockets;
using System.Threading;

internal static class Replay {
    static void Check(bool yes,string label){if(!yes)throw new Exception(label);Console.WriteLine("PASS "+label);}
    [System.Runtime.InteropServices.DllImport("kernel32")] static extern uint SetErrorMode(uint mode);
    [STAThread] static int Main(string[] args){
        SetErrorMode(3);
        try{Run(args);return 0;}catch(Exception e){Console.Error.WriteLine(e.GetType().FullName+" "+e.Message);Console.Error.WriteLine(e.StackTrace);return 1;}
    }
    [System.Runtime.InteropServices.DllImport("dbghelp.dll",SetLastError=true)]
    static extern bool MiniDumpWriteDump(IntPtr process,int id,Microsoft.Win32.SafeHandles.SafeFileHandle file,int flags,IntPtr exception,IntPtr streams,IntPtr callbacks);
    static void Run(string[] args){
        if(args.Length==1 && args[0]=="local-dump"){
            string fixturePath=Path.Combine(Path.GetTempPath(),"WE-fixture-"+Guid.NewGuid()+".dmp");
            try{
                using(var self=Process.GetCurrentProcess())
                using(var file=new FileStream(fixturePath,FileMode.CreateNew,FileAccess.Write))
                    Check(MiniDumpWriteDump(self.Handle,self.Id,file.SafeFileHandle,0,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero),"test process produced a local minidump");
                string analysis=DumpReader.Analyze(fixturePath);
                string desktop=Path.GetFullPath("WhereError.exe");
                if(File.Exists(desktop)){
                    var childInfo=new ProcessStartInfo(desktop,"dump-read \""+fixturePath+"\""){CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true};
                    using(var child=Process.Start(childInfo)){
                        var result=child.StandardOutput.ReadToEndAsync();
                        Check(child.WaitForExit(30000) && child.ExitCode==0 && System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(result.Result)).Contains("当前线程调用栈"),"production desktop executable returns a usable stack");
                    }
                }
                Check(analysis.Contains("当前线程调用栈"),"isolated offline debugging engine reads minidump and stack");
            }finally{File.Delete(fixturePath);}
            return;
        }
        if(args.Length==1 && args[0]=="local-health"){
            string dirHealth=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE-health-"+Guid.NewGuid())).FullName;
            try{
                var probe=new Health(dirHealth);probe.Inspect();
                var metrics=new Dictionary<string,double>();
                Hardware.Interrupts(metrics);Thread.Sleep(100);Hardware.Interrupts(metrics);
                Check(metrics.ContainsKey("CPU DPC %") && metrics["CPU ISR %"]>=0,"deep-mode processor interrupt counters");
                Check(probe.Results.Any(l=>l.Contains("GiB")),"system volume check");
                Console.WriteLine("Health checks "+probe.Results.Count()+" / unavailable "+probe.Results.Count(l=>l.StartsWith("数据不足")));
                foreach(string line in probe.Results.Where(l=>l.StartsWith("数据不足")))Console.WriteLine(line);
                Console.WriteLine("Driver versions "+File.Exists(Path.Combine(dirHealth,"drivers.cache")));
                Check(Health.Timeline(dirHealth,DateTime.UtcNow.AddDays(-1),DateTime.UtcNow).Length>0,"read system timeline");
            }finally{Directory.Delete(dirHealth,true);}
            return;
        }
        if(args.Length==2 && args[0]=="dump-read")Environment.Exit(DumpReader.Output(args[1]));
        if(args.Length==2 && (args[0]=="v25-previews" || args[0]=="v24-previews" || args[0]=="v23-previews" || args[0]=="v22-previews" || args[0]=="v21-previews")){
            Application.EnableVisualStyles();
            var root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE-preview-"+Guid.NewGuid())).FullName;
            try{
                const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static;
                typeof(Recorder).GetField("DefaultRoot",flags).SetValue(null,root);
                typeof(Tracking).GetField("Folder",flags).SetValue(null,root);
                if(Recorder.DefaultRoot!=root || Tracking.Folder!=root)throw new InvalidOperationException("演示目录未隔离");
                using(var page=new Dashboard(false)){
                    page.ShowInTaskbar=false;page.Show();
                    if(args[0]=="v25-previews")page.Release25(args[1],root);
                    else if(args[0]=="v24-previews"){
                        Directory.CreateDirectory(args[1]);
                        page.Release22(args[1],root,true);
                        page.Release23(args[1],root,true);
                    }else if(args[0]=="v23-previews")page.Release23(args[1],root);else page.Release22(args[1],root);
                }
            }finally{Directory.Delete(root,true);}
            return;
        }
        if(args.Length==2 && args[0]=="release-previews"){
            Application.EnableVisualStyles();
            using(var dashboard=new Dashboard(false)){dashboard.ShowInTaskbar=false;dashboard.Show();dashboard.SaveReleasePreviews(args[1]);}
            return;
        }
        if(args.Length==1 && args[0]=="paging-live"){
            using(var probe=new PagingProbe()){
                int pid=System.Diagnostics.Process.GetCurrentProcess().Id;
                for(int i=0;i<3;i++){
                    var clock=Stopwatch.StartNew();probe.Begin();
                    var countersBefore=ProcessComparison.Snapshot();
                    clock.Stop();Thread.Sleep(1100);clock.Start();
                    var after=ProcessComparison.Snapshot();var p=probe.End();clock.Stop();
                    var win=ProcessComparison.Delta(countersBefore,after,1.1,pid,p);
                    Check(win!=null && p.Complete && p.output>=0 && p.queue>=0,"native page and disk counters");
                    Console.WriteLine("read pair incl process snapshots "+clock.ElapsedMilliseconds+" ms, hard faults "+p.faults+" input "+p.input+" output "+p.output+" reads "+p.reads+" queue "+p.queue+" latency "+p.latency);
                }
            }
            return;
        }
        if(args.Length==1 && args[0]=="process-counters"){
            var self=System.Diagnostics.Process.GetCurrentProcess();
            var sw=Stopwatch.StartNew();
            var a=ProcessComparison.Snapshot();
            Check(a!=null && a.ContainsKey(self.Id),"native bulk process snapshot includes this PID");
            var testFile=Path.Combine(Path.GetTempPath(),"WhereError-counter-"+Guid.NewGuid());
            try{using(var file=new FileStream(testFile,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.WriteThrough)){
                file.Write(new byte[1024*1024],0,1024*1024);file.Flush(true);
            }}finally{if(File.Exists(testFile))File.Delete(testFile);}
            var z=ProcessComparison.Snapshot();
            Console.WriteLine("Process counters: "+a[self.Id].name+" / "+a[self.Id].read+" / "+a[self.Id].write+" -> "+z[self.Id].write+" ; snapshot pair plus test write "+sw.ElapsedMilliseconds+" ms");
            Check(z[self.Id].born==a[self.Id].born && z[self.Id].cpu>=a[self.Id].cpu,"process lifetime and CPU counter sanity");
            return;
        }
        if(args.Length==1 && args[0]=="network-live"){LiveNetwork();return;}
        if(args.Length==1 && args[0]=="network-report"){LiveReport();return;}
        Check(IncidentDetails.Event6008Time("00000000000000000000000000000000EA070B0000001D000B001B001C008600")==new DateTime(2026,11,29,11,27,28,134,DateTimeKind.Utc) &&
            IncidentDetails.Event6008Time("bad")==null,"6008 UTC interruption and incomplete event");
        var reportId=Guid.NewGuid().ToString();
        var sys=new Fact{fields=new Dictionary<string,string>{{"param3",reportId}}};
        var appWer=new Fact{fields=new Dictionary<string,string>{{"EventName","BlueScreen"},{"ReportId",reportId},{"Bucket","TEST_IMAGE_example.sys"}}};
        Check(IncidentDetails.DriverClue(sys,new[]{appWer})=="example.sys","driver clue tied to the same blue screen report");
        appWer.fields["ReportId"]=Guid.NewGuid().ToString();
        Check(IncidentDetails.DriverClue(sys,new[]{appWer})==null,"unrelated driver bucket ignored");
        var stamps=new List<long>{0};
        for(int i=1;i<100;i++)stamps.Add(stamps.Last()+(i==21 || i==45?90:16)*10000L);
        Check(ProcessTraffic.FrameEvidence(stamps)!=null && ProcessTraffic.FrameEvidence(stamps.Take(20).ToList())==null,"repeated long frames with an established baseline");
        var ordered=new List<long>{0};
        for(int i=1;i<=100;i++)ordered.Add(ordered.Last()+(i==100?50:i<=50?15:17)*10000L);
        ordered.Reverse();
        string explanation;long leftFrame,rightFrame;ProcessTraffic.IntervalStats distribution;
        Check(ProcessTraffic.FrameEvidence(ordered,true,out leftFrame,out rightFrame,out explanation,out distribution)==null &&
            distribution.count==100 && distribution.p50==16 && distribution.p99==17 && distribution.peak==50 &&
            distribution.median==17,"one interval sort preserves legacy threshold and computes percentiles");
        var frozen=new List<long>{0};
        for(int i=1;i<85;i++)frozen.Add(frozen.Last()+(i==45?850:16)*10000L);
        long begin,end;
        Check(ProcessTraffic.FrameEvidence(frozen,true,out begin,out end)!=null && begin==frozen[44] && end==frozen[45],"single foreground freeze uses actual bracketing frames");
        Check(ProcessTraffic.FrameEvidence(frozen,false,out begin,out end)==null && ProcessTraffic.FrameEvidence(frozen.Take(46).ToList(),true,out begin,out end)==null,"unverified focus and missing recovery cannot confirm a freeze");
        var baseTime=new DateTime(2026,12,8,12,0,0,DateTimeKind.Utc);
        PagingRules();
        Stage24();
        Stage24Analysis();
        Stage25();
        LongSession();
        var compareActivity=new ProcessComparison();string finding=null;
        for(int i=0;i<5;i++){
            bool hitch=i<2;
            var cw=new ProcessComparison.Window{game=123,pid=13,at=baseTime.AddSeconds(i*30).Ticks,slow=hitch};
            cw.rates[new ProcessComparison.ProcessKey("Updater",22,1)]=new ProcessComparison.Rate{cpu=hitch?24:1,disk=hitch?12:0.1};
            cw.rates[new ProcessComparison.ProcessKey("AlwaysBusy",23,2)]=new ProcessComparison.Rate{cpu=30,disk=18};
            finding=compareActivity.Observe(cw);
        }
        Check(finding.Contains("Updater CPU升高") && finding.Contains("Updater 磁盘读写升高") && finding.Contains("卡顿 2/2，平稳 0/3") && !finding.Contains("AlwaysBusy"),"later smooth controls distinguish repeated spikes from steady load");
        Check(compareActivity.Observe(new ProcessComparison.Window{game=124,pid=13,at=baseTime.AddMinutes(3).Ticks,slow=true}).Contains("平稳 0"),"baseline isolated across game process restart");
        var states=new[]{new FrameScene{from=baseTime.Ticks,to=baseTime.AddSeconds(4).Ticks,pauseUntil=baseTime.AddSeconds(26).Ticks,state="已采样，未发现帧异常"},
            new FrameScene{from=baseTime.AddSeconds(30).Ticks,to=baseTime.AddSeconds(34).Ticks,state="采集丢失"}};
        string cov=StutterReports.FrameCoverage(states,baseTime,baseTime.AddSeconds(34));
        Check(cov.Contains("计划内未采样") && cov.Contains("采集丢失") && cov.Contains("已采样，未发现帧异常") && cov.Contains("无覆盖记录，状态未知"),"schedule, loss, clean capture and unexplained gaps remain distinct");
        states[0].app="DemoGame";states[0].foregroundAt=states[0].to;
        var lastSample=new Sample{utc=baseTime.AddSeconds(20).Ticks,metrics=new Dictionary<string,double>(),scene=states[0]};
        var sceneSummary=Analysis.SceneSummary(new List<Fact>{new Fact{id=6008,interruption=baseTime.AddSeconds(28)}},new List<Sample>{lastSample},baseTime.AddMinutes(1));
        Check(sceneSummary.Contains("DemoGame") && sceneSummary.Contains("距估计中断 8 秒") && sceneSummary.Contains("硬件状态未知"),"reboot scene preserves confirmation time and terminal evidence gap");
        Check(Analysis.SceneSummary(new List<Fact>(),new List<Sample>(),baseTime).Contains("没有已确认"),"old journal does not invent foreground identity");
        var cutoff=baseTime.AddSeconds(22);
        var power=new List<Fact>{new Fact{provider="EventLog",id=6008,interruption=cutoff}};
        lastSample.sensorUtc=baseTime.AddSeconds(4).Ticks;lastSample.metrics["CPU | CPU Package Temperature"]=68;
        var ages=Analysis.SceneSummary(power,new List<Sample>{lastSample},baseTime.AddHours(10));
        Check(ages.Contains("距估计中断 18 秒") && ages.Contains("距估计中断 2 秒") && ages.Contains("GPU 最后可用温度：暂无读数"),"individual sensor ages and missing GPU");
        var demoPath="2026-12-08_08-00-00_启动时发现上次异常中断_整机诊断报告_x.txt";
        var aged=Analysis.Report(power,new List<Fact>(),new List<Sample>{lastSample},0,baseTime.AddHours(10));
        var agedPlot=FaultChart.Parse(demoPath,aged);
        Check(Math.Abs((agedPlot.marker-agedPlot.series["CPU 温度 (°C)"].Keys.Single()).TotalSeconds-18)<0.1,"temperature curve preserves sensor age and estimated interruption");
        string redacted=System.Text.Encoding.UTF8.GetString(FaultPackage.Build(demoPath,aged,agedPlot,null,true)["诊断报告.txt"]);
        Check(redacted.Contains("温度距估计中断 18 秒") && redacted.Contains("系统采样距估计中断 2 秒"),"temperature and system freshness retained after redaction");
        var oldDisplay=new Fact{provider="Display",id=4101,time=cutoff.AddHours(-8)};
        var oldOnly=Analysis.Report(power,new List<Fact>{oldDisplay},new List<Sample>(),0,baseTime.AddHours(10));
        Check(oldOnly.Contains("背景") && !oldOnly.Contains("有迹象：") && oldOnly.Contains("6008 估计中断于"),"old driver recovery excluded without hardware readings");
        oldDisplay.time=cutoff.AddSeconds(-10);
        Check(Analysis.Report(power,new List<Fact>{oldDisplay},new List<Sample>(),0,baseTime.AddHours(10)).Contains("中断前 10 秒"),"nearby driver recovery timed");
        power[0].interruption=baseTime;
        var conflict=Analysis.Report(power,new List<Fact>(),new List<Sample>{lastSample},0,baseTime.AddHours(10));
        Check(conflict.Contains("时间冲突") && !conflict.Contains("6008 估计中断于"),"conflicting 6008 cannot override sample");
        var growth=new ResourceGrowth();string trend="";
        for(int i=0;i<=10;i++)trend=growth.Observe(baseTime.AddMinutes(i).Ticks,new Dictionary<int,ProcessComparison.Counter>{
            {1,new ProcessComparison.Counter{name="Growing",born=1,threads=1,privateBytes=i*65000000L}},
            {2,new ProcessComparison.Counter{name="Stable",born=2,threads=1,privateBytes=900000000L}}});
        Check(trend.Contains("Growing") && !trend.Contains("Stable"),"memory trend excludes stable processes");
        Check(Health.Difference("Driver 1",new[]{"Driver 2"},baseTime).Contains("Driver 1") && Health.Difference("",new[]{"Driver 1"},baseTime)=="","first inventory is a baseline, changes retain old versions");
        var sessions=Enumerable.Range(-10,20).Select(i=>new Tracking.Round{at=baseTime.AddMinutes(i),bad=i<0,session=i<0?"a":"b"});
        Check(Tracking.Compare(sessions,baseTime).Contains("-100") && Tracking.Compare(sessions.Take(3),baseTime).Contains("暂不判断"),"repair comparison requires adequate controls");
        var probes=Rounds(2,30,35);
        probes[4].first=probes[5].first=220;probes[4].second=probes[5].second=-1;
        Check(StutterReports.NetworkSpike(probes),"two paired internet spikes after stable probes");
        probes[5].second=35;
        Check(!StutterReports.NetworkSpike(probes),"single-target fluctuation suppressed");
        string examplePath="2026-12-06_10-00-00_自动卡顿线索.txt";
        string plotData="2026-12-06 09:59:55  CPU 60 °C　GPU 70 °C　显卡功耗 45 W\r\n2026-12-06 10:00:01  网关 3 ms / 公网 A 未应答 / B 22 ms\r\n2026-12-06 09:59:59.125  帧提交间隔峰值 72.5 ms";
        var graph=FaultChart.Parse(examplePath,plotData);
        Check(graph.marker.Hour==10 && graph.series.Count==6 && !graph.series.ContainsKey("公网 A 延迟 (ms)"),"incident curves preserve measured series and missing replies");
        var powerPlot=FaultChart.Parse("2026-12-06_11-00-00_启动时发现上次异常中断_整机诊断报告_x.txt","最后有效采样 2026-12-06 09:59:55\nWindows 6008 估计中断于 2026-12-06 10:00:00，距最后有效采样 5 秒。");
        Check(powerPlot.marker.Hour==10 && powerPlot.label=="估计中断","power curve marker uses estimated interruption rather than boot time");
        var gaps=FaultChart.Gaps(new double[]{-18,-15,2,6},-40,25,12).ToArray();
        Check(gaps.Length==3 && gaps[0].Item1==-40 && gaps[1].Item2==2 && gaps[2].Item2==25,"leading internal and trailing gaps");
        Check(!FaultChart.Gaps(new double[]{-4,0,5},-5,6,8).Any(),"ordinary sampling cadence stays unshaded");
        string secret=@"DOMAIN\PrivateTester　C:\Users\PrivateTester\Secret Folder　\\server\share";
        graph.Add(secret+" (W)",graph.marker,"58");
        string numeric="进程上行 2.75 Mbps，进程下行 0.12 Mbps\n网卡上行 3.2 Mbps，网卡下行 0.45 Mbps\n异常轮次　网关 3 ms，公网 A 未应答，公网 B 290 ms";
        var safeNet=FaultPackage.Build(examplePath,numeric+"\n进程上行 4 Mbps，进程下行 2 Mbps "+secret,graph,null,true);
        string safeNumbers=System.Text.Encoding.UTF8.GetString(safeNet["诊断报告.txt"]);
        Check(safeNumbers.Contains("2.75 Mbps") && safeNumbers.Contains("公网 B 290 ms") && !safeNumbers.Contains("4 Mbps"),"shareable network evidence accepts only complete numeric rows");
        var bundle=FaultPackage.Build(examplePath,secret+"\n异常代码  c0000005",graph,secret+" (W)",true);
        Check(bundle.Count==3 && bundle.ContainsKey("故障曲线.png") &&
            bundle.Where(f=>!f.Key.EndsWith(".png")).All(f=>!System.Text.Encoding.UTF8.GetString(f.Value).Contains("PrivateTester")) &&
            System.Text.Encoding.UTF8.GetString(bundle["诊断报告.txt"]).Contains("c0000005"),"private fields excluded from summary and sample labels");
        string zip=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".zip");
        try{
            FaultPackage.Save(zip,bundle);
            var imported=FaultPackage.Import(zip);
            Check(imported.Count==3 && imported.All(item=>item.Value.SequenceEqual(bundle[item.Key])),"read-only import preserves the original package");
            using(var stream=File.OpenRead(zip))
            using(var archive=new System.IO.Compression.ZipArchive(stream)){
                Check(archive.Entries.Count==bundle.Count,"preview file count matches ZIP");
                foreach(var entry in archive.Entries)using(var input=entry.Open())using(var copy=new MemoryStream()){
                    input.CopyTo(copy);Check(copy.ToArray().SequenceEqual(bundle[entry.FullName]),"ZIP bytes match preview "+entry.FullName);
                }
            }
        }finally{File.Delete(zip);}
        var empty=FaultChart.Parse(examplePath,"");
        Check(FaultPackage.Build(examplePath,secret,empty,null,false).Count==2 &&
            System.Text.Encoding.UTF8.GetString(FaultPackage.Build(examplePath,secret,empty,null,false)["诊断报告.txt"])==secret,"explicit original report and no-data export");
        var attribution=Rounds(3,240,250);Check(ReportBrief.Network(attribution,null).Contains("外网出口"),"incident-time upstream attribution");
        attribution.Last().errors=1;Check(ReportBrief.Network(attribution,null).Contains("本机网卡"),"local adapter evidence");
        Check(ReportBrief.Read("WhereError\n本次判断　网卡重置\n前两分钟\n大量数据",false).Contains("网卡重置"),"short report prioritizes saved attribution");
        Check(MetricGuide.Explain("GPU 0 thermal limit").Contains("温度限制") && MetricGuide.Explain("CPU load %").Contains("逻辑核心"),"sensor guides distinguish flags and percentages");
        string mixed=ReportBrief.Read("应用帧提交波动　ExampleGame（PID 42） 两次长帧\n本次判断　优先排查路由器外网出口和宽带线路。",false);
        Check(mixed.Contains("ExampleGame") && mixed.Contains("公网方向") && !mixed.Contains("排查"),"mixed incidents show both diagnoses without troubleshooting prompts");
        Check(ReportBrief.Read("没有事件证据",false).Contains("原因未定"),"inconclusive diagnosis stays explicit");
        Check(mixed.StartsWith("本次归因　软件侧") && mixed.Split('\n')[0].Contains("运营商") && mixed.Contains("厂商服务端　未验证"),"software and upstream classifications retain vendor uncertainty");
        string[] records={"本机网卡曾重置","疑似软件带宽争用：ExampleSync","本地链路疑似出现延迟。","未知记录"};
        string[] expected={"本机原因","进程原因","本机到路由器","原因未定"};
        for(int n=0;n<records.Length;n++)Check(ReportBrief.Read("本次判断　"+records[n],false).StartsWith("本次归因　"+expected[n]),"historical attribution "+expected[n]);
        NetworkRules();
        var boot=DateTime.UtcNow;
        const string adapter="AMD Radeon(TM) 610M | /gpu-amd/0/load/3 | ";
        Check(SensorIndex.Category(adapter+"GPU Memory Used SmallData")=="显卡" &&
            SensorIndex.Category("Virtual Memory | /vram/load/1 | Memory Load")=="内存" &&
            SensorIndex.Category("AMD Ryzen with Radeon Graphics | /amdcpu/0/clock/0 | Core Clock")=="CPU",
            "category follows hardware source even with ambiguous device and memory names");
        string key=adapter+"D3D Video Decode 1 Load";
        Check(SensorIndex.Matches("显卡",SensorLabels.Name(key),key,new[]{"解码","radeon","LOAD"}) &&
            !SensorIndex.Matches("显卡",SensorLabels.Name(key),key,new[]{"解码","xyz123"}),"Chinese and English multi-term sensor search");
        Check(SensorLabels.Name(adapter+"D3D Video Decode 1 Load")=="视频解码引擎 1 使用率 · AMD Radeon(TM) 610M","localized GPU engine preserves index and device");
        Check(SensorLabels.Name(adapter+"GPU Memory Clock").StartsWith("显存频率") && Metrics.Display(adapter+"Fullscreen FPS Factor",-1)=="暂无读数","localized clock and unavailable frame rate");
        Check(SensorLabels.Name(adapter+"Vendor XYZ Temperature").StartsWith("Vendor XYZ温度"),"unknown sensor keeps vendor name and localized type");
        var s=new Sample{utc=boot.AddMinutes(-1).Ticks,metrics=new Dictionary<string,double>{{"GPU 0 temperature C",98}}};
        using(var map=System.IO.MemoryMappedFiles.MemoryMappedFile.CreateNew(null,SensorService.Capacity))
        using(var view=map.CreateViewAccessor()){
            SensorService.Write(view,s);
            var copy=SensorService.Read(view);
            Check(copy.utc==s.utc && copy.metrics["GPU 0 temperature C"]==98,"hardware snapshot transport");
        }
        Check(Metrics.Temperature(s.metrics,true)=="暂无读数","GPU cannot stand in for CPU temperature");
        var encoded=Recorder.Encode(s);
        Check(Recorder.Decode(encoded).utc==s.utc,"journal roundtrip");
        Check(Recorder.Decode(encoded.Substring(0,encoded.Length-5))==null,"torn tail ignored");
        var history=new List<Fact>();
        var recovery=new List<Fact>{new Fact{provider="Microsoft-Windows-Kernel-Power",id=41,time=boot}};
        var samples=new List<Sample>{s};
        Check(!Analysis.Unexpected(new List<Fact>(),history),"normal boot does not archive");
        var planned=new List<Fact>{new Fact{provider="User32",id=1074,time=boot.AddMinutes(-2)},new Fact{provider="EventLog",id=6006,time=boot.AddMinutes(-1)}};
        Check(!Analysis.Unexpected(recovery,planned),"completed planned shutdown does not archive from generic signal");
        Check(Analysis.Unexpected(recovery,history),"unexplained abrupt interruption is retained");
        string report=Analysis.Report(recovery,history,samples,1,boot);
        Check(report.Contains("具体原因未定")&&!report.Contains("已确认：Kernel-Power"),"hot sample and Event 41 do not prove thermal shutdown");
        history.Add(new Fact{provider="Display",id=4101,time=boot.AddMinutes(-1)});
        report=Analysis.Report(recovery,history,samples,0,boot);
        Check(report.Contains("恢复")&&!report.Contains("已确认：Windows 报告蓝屏"),"recovered display timeout");
        recovery[0].code=0x116;s.metrics["GPU 0 thermal limit"]=1;
        Check(Analysis.Unexpected(recovery,planned),"explicit bugcheck survives earlier shutdown request");
        report=Analysis.Report(recovery,history,samples,0,boot);
        Check(report.Contains("显卡超时恢复失败")&&report.Contains("因果关系未确定"),"TDR and concurrent thermal limit");
        s.metrics.Clear();
        Check(Analysis.Report(recovery,history,samples,0,boot).Contains("温度不可用"),"missing sensor");
        Check(Recorder.Boot()<boot,"boot identity available");
        string fixture=Path.Combine(Path.GetTempPath(),"WhereError-fixture-"+Guid.NewGuid());
        DateTime before=boot.AddHours(-2);
        string dir=Directory.CreateDirectory(Path.Combine(fixture,"sessions",Recorder.BootKey(before))).FullName;
        try{
            StageOne(fixture+"-stage");
            StageTwo(fixture+"-episodes");
            var when=boot.AddSeconds(-10);
            var nearSample=new Sample{utc=when.Ticks,metrics=new Dictionary<string,double>{{"CPU load %",17}}};
            var earlier=new Sample{utc=when.AddMinutes(-5).Ticks,metrics=new Dictionary<string,double>{{"CPU load %",99}}};
            var segment=Path.Combine(dir,earlier.utc.ToString("D19")+"-marker.log");
            File.WriteAllLines(segment,new[]{Recorder.Encode(earlier),Recorder.Encode(nearSample)});
            var net=Path.Combine(fixture,"net-test.txt");
            File.WriteAllText(net,"近期时间线\r\n"+RunReports.Stamp(when)+"  matching probe\r\n"+RunReports.Stamp(when.AddMinutes(-5))+"  expired probe");
            var marked=StutterReports.MarkWindow(when.AddMinutes(-2),when.AddSeconds(1),dir,net);
            Check(marked.Contains("17 %") && !marked.Contains("99 %") && marked.Contains("matching probe") && !marked.Contains("expired probe"),"marker preserves only requested hardware and network window");
            var autoRoot=Directory.CreateDirectory(Path.Combine(fixture,"autotest")).FullName;
            var auto=new StutterReports(autoRoot);
            var networkRoot=Directory.CreateDirectory(Path.Combine(fixture,"network-group")).FullName;
            var networkGroup=new StutterReports(networkRoot);
            var startAt=new DateTime(2026,12,7,3,10,0,DateTimeKind.Utc);
            for(int k=0;k<2;k++){
                var at=startAt.AddMinutes(k*10);
                var burst=Rounds(2,30,35);
                for(int n=0;n<burst.Length;n++){
                    burst[n].at=at.AddSeconds((n-5)*5);
                    if(n>=4){burst[n].first=230;burst[n].second=240;}
                }
                networkGroup.Observe(at,burst,null);
                networkGroup.Observe(at.AddSeconds(150),new NetRound[0],null);
            }
            var seriesFile=ReportFiles.Reports(networkRoot).Single();
            var episodes=RunReports.Sections(RunReports.Read(seriesFile));
            Check(episodes.Length==2 && episodes.All(v=>v.Contains("后两分钟")) && (FaultChart.Parse(seriesFile,episodes[0]).marker-FaultChart.Parse(seriesFile,episodes[1]).marker).TotalMinutes==10,"daily network report retains individual charts and post-event data");
            var frame=new TrafficWindow{frameUtc=when.Ticks,frameEvidence="fixture slow frames"};
            auto.Observe(when,new NetRound[0],frame);
            auto.Observe(when.AddSeconds(5),new NetRound[0],frame);
            var captured=Directory.GetFiles(Path.Combine(autoRoot,"reports",StutterReports.Folder),"*.txt").Single();
            Check(File.ReadAllLines(captured).Length>3 && RunReports.Read(captured).Contains("fixture slow frames"),"automatic report created and repeated snapshot deduplicated");
            auto.Observe(when.AddSeconds(141),new NetRound[0],frame);
            Check(RunReports.Read(captured).Contains("后两分钟") && !RunReports.Read(captured).Contains("等待后续"),"automatic report finalized with trailing context");
            ReportFiles.Delete(autoRoot,ReportFiles.Id(autoRoot,captured));
            Check(!File.Exists(captured),"automatic report deletion");
            auto=new StutterReports(autoRoot);
            var game=new TrafficWindow{framePid=72,frameProcessStart=before.Ticks,frameUtc=when.AddMilliseconds(-850).Ticks,frameEndUtc=when.Ticks,frameEvidence="ExampleGame（PID 72） 前台画面冻结线索。"};
            auto.Observe(when,new NetRound[0],game);
            game.frameUtc=when.AddSeconds(30).Ticks;game.frameEndUtc=game.frameUtc+8500000;
            auto.Observe(when.AddSeconds(31),new NetRound[0],game);
            var merged=ReportFiles.Reports(autoRoot).Single();string saved=RunReports.Read(merged);
            Check(saved.Split(new[]{"卡顿记录　"},StringSplitOptions.None).Length==3,"two freezes in one process lifetime share one report");
            var focusedPlot=FaultChart.Parse(merged,saved);
            Check(Math.Abs((focusedPlot.marker-new DateTime(game.frameUtc,DateTimeKind.Utc).ToLocalTime()).TotalMilliseconds)<1 && (focusedPlot.spanEnd-focusedPlot.marker).TotalMilliseconds==850,"latest freeze chart uses measured interval");
            string safe=System.Text.Encoding.UTF8.GetString(FaultPackage.Build(merged,saved,focusedPlot,null,true)["诊断报告.txt"]);
            Check(safe.Contains("850 ms") && safe.Contains("会话异常窗口数 2") && !safe.Contains("ExampleGame"),"redaction keeps duration and count without process identity");
            new StutterReports(autoRoot).Observe(when.AddSeconds(32),new NetRound[0],game);
            Check(RunReports.Read(merged)==saved,"restarted recorder deduplicates a replayed frame window");
            game.frameProcessStart=when.Ticks;game.frameUtc+=TimeSpan.TicksPerMinute;game.frameEndUtc+=TimeSpan.TicksPerMinute;
            auto.Observe(when.AddSeconds(91),new NetRound[0],game);
            Check(ReportFiles.Reports(autoRoot).Count()==2,"reused PID starts a separate game report");
            var late=new TrafficWindow{framePid=72,frameProcessStart=before.Ticks,scene=new FrameScene{to=when.AddMinutes(3).Ticks},comparison=finding};
            auto.Observe(when.AddMinutes(3),new NetRound[0],late);
            string refreshed=RunReports.Read(merged);
            Check(ReportBrief.Read(refreshed,false).Contains("Updater CPU升高"),"completed game report receives late controls in its first screen");
            var privateSummary=System.Text.Encoding.UTF8.GetString(FaultPackage.Build(merged,refreshed,focusedPlot,null,true)["诊断报告.txt"]);
            Check(privateSummary.Contains("匿名进程 CPU升高") && !privateSummary.Contains("Updater"),"shared comparison keeps counts without process identity");
            var profileScene=new FrameScene{app="Sample",gameStart=before.Ticks,to=when.Ticks,state="已采样，发现帧异常"};
            Tracking.Record(autoRoot,profileScene);
            Check(Tracking.Rounds(autoRoot).Single().bad,"game profile persisted independently of report creation");
            profileScene.to+=TimeSpan.TicksPerMinute;profileScene.from=profileScene.to-4*TimeSpan.TicksPerSecond;
            profileScene.mode=Tracking.Game;profileScene.intervalsUs=new[]{240,16667,18880};
            Tracking.Record(autoRoot,profileScene);
            var mixedHistory=Tracking.Rounds(autoRoot).ToArray();
            Check(mixedHistory.Length==2 && mixedHistory.Count(r=>r.intervals==240 && r.medianUs==16667 && r.p99Us==18880)==1 &&
                Tracking.Details(mixedHistory).Contains("P99"),"legacy plus percentile game windows roundtrip");
            Check(Tracking.FrameStats(new[]{new Tracking.Round{intervals=99,ms=4000}})=="" &&
                Tracking.FrameStats(new[]{new Tracking.Round{intervals=100,ms=4000},new Tracking.Round{intervals=101,mode=Tracking.Game,ms=4000}})=="","no short or mixed-mode percentile estimates");
            var old=Path.Combine(autoRoot,"2025-11-02_01-00-01_整机诊断报告_x.txt");
            File.WriteAllText(old,"已确认：Windows 报告蓝屏，停止码 0x116。\n—— 上次运行报告快照 ——\n硬件线索：存在 WHEA 硬件记录。");
            string compare=Analysis.CompareReboots(autoRoot,Path.Combine(autoRoot,"2026-12-01_01-00-00_整机诊断报告_x.txt"),"没有可归入上次启动的有效采样。");
            Check(compare.Contains("0x116") && !compare.Contains("WHEA") && compare.Contains("末次温度不可用"),"previous boot comparison excludes nested history and marks missing evidence");
            File.Delete(segment);
            var running=new RunReports(fixture,before);running.Initialize();
            string current=Path.Combine(fixture,RunReports.CurrentName);
            Check(File.Exists(current) && RunReports.Read(current).Contains("网络诊断") && !Directory.Exists(Path.Combine(fixture,"reports")),"always-readable report with network section and no incidents");
            s.metrics["Memory load %"]=78;running.Observe(s);
            var crash=new Fact{provider="Application Error",id=1000,time=boot.AddMinutes(-1).AddSeconds(1),record=42,
                fields=new Dictionary<string,string>{{"AppName","ExampleGame.exe"},{"ModuleName","engine.dll"},{"ExceptionCode","c0000005"}}};
            running.Add(crash,history);running.Add(crash,history);running.Render(boot,"测试");
            string[] appFiles=Directory.GetFiles(Path.Combine(fixture,"reports",RunReports.AppFolder),"*.txt",SearchOption.AllDirectories);
            Check(appFiles.Length==1 && Path.GetFileName(appFiles[0]).Contains("ExampleGame") && File.ReadAllText(appFiles[0]).Contains("访问冲突") && File.ReadAllText(appFiles[0]).Contains("78%"),"deduplicated software report with exception and preceding sample");
            var secondCrash=new Fact{provider=crash.provider,id=1000,time=crash.time,record=77,fields=crash.fields};
            running.Add(secondCrash,history);running.Add(secondCrash,history);
            Check(RunReports.Sections(RunReports.Read(appFiles[0])).Length==2,"same day duplicate app failures share a report, retaining both event IDs");
            running.Add(new Fact{provider="Other",id=1000,time=crash.time},history);
            running.Add(new Fact{provider="Application Hang",id=1002,time=crash.time.AddSeconds(1),record=43,fields=crash.fields},history);
            running.Render(boot,"测试");
            Check(Directory.GetFiles(Path.Combine(fixture,"reports",RunReports.AppFolder),"*.txt",SearchOption.AllDirectories).Length==2 && File.ReadAllText(current).Contains("软件无响应"),"hang is distinct and unrelated events are ignored");
            var restarted=new RunReports(fixture,before);restarted.Initialize();
            Check(File.ReadAllText(current).Contains("engine.dll"),"service restart preserves the current timeline");
            var next=new RunReports(fixture,boot);next.Initialize();
            Check(!File.ReadAllText(current).Contains("ExampleGame") && File.ReadAllText(Path.Combine(dir,RunReports.Checkpoint)).Contains("ExampleGame"),"boot rollover preserves previous timeline before resetting current report");
            Check(Directory.GetFiles(Path.Combine(fixture,"reports"),"*.txt").Length==0,"software fault and boot rollover alone create no machine archive");
            File.WriteAllText(Path.Combine(dir,"test.log"),encoded+"\n"+encoded.Substring(0,60));
            var prior=new List<Fact>{new Fact{time=before,bootTime=before}};
            Analysis.SaveIncident(fixture,boot,recovery,prior,history);
            Analysis.SaveIncident(fixture,boot,recovery,prior,history);
            var reports=Directory.GetFiles(Path.Combine(fixture,"reports"),"*.txt");
            Check(reports.Length==1 && File.ReadAllText(reports[0]).Contains("已跳过损坏记录 1"),"replayed session survives torn write and repeated boot analysis");
            Check(Path.GetFileName(reports[0]).Contains("整机诊断报告") && File.ReadAllText(reports[0]).Contains("上次运行报告快照") && File.ReadAllText(reports[0]).Contains("ExampleGame.exe"),"machine archive includes previous run and crash timeline");
            prior[0].bootTime=before.AddMinutes(10);
            Analysis.SaveIncident(fixture,boot,recovery,prior,history);
            Check(File.ReadAllText(reports[0]).Contains("没有可归入"),"stale session excluded");
            string snapshot=RunReports.Read(current),export=Path.Combine(fixture,"snapshot.txt");
            ReportFiles.Export(Path.Combine(fixture,"reports"),export,snapshot);
            next.Render(boot.AddMinutes(1),"刷新后");
            Check(RunReports.Read(export)==snapshot && RunReports.Read(current)!=snapshot,"export is an independent UTF-8 snapshot");
            bool protectedData=false;
            try{ReportFiles.Export(fixture,current,"wrong");}catch(IOException){protectedData=true;}
            Check(protectedData && RunReports.Read(current).Contains("刷新后"),"export cannot overwrite active data");
            var appId=ReportFiles.Id(fixture,appFiles[0]);
            ReportFiles.Delete(fixture,appId);
            ReportFiles.Delete(fixture,appId);
            var replayed=new RunReports(fixture,before);
            replayed.Add(crash,history);
            Check(!File.Exists(appFiles[0]) && File.Exists(current),"deleted software report stays deleted on replay");
            replayed.Add(secondCrash,history);
            Check(!File.Exists(appFiles[0]),"deleted daily reports do not reappear during replay");
            var laterCrash=new Fact{provider=crash.provider,id=1000,time=crash.time,record=78,fields=crash.fields};
            replayed.Add(laterCrash,history);
            var continued=ReportFiles.Reports(fixture).Single(p=>p.Contains("续2"));
            Check(RunReports.Sections(RunReports.Read(continued)).Length==1,"new failure after cleanup creates a fresh daily report");
            File.SetLastWriteTimeUtc(continued,DateTime.UtcNow.AddDays(-120));
            File.SetLastWriteTimeUtc(reports[0],DateTime.UtcNow.AddDays(-120));
            var expired=ReportFiles.Expired(fixture,90).ToArray();
            Check(expired.Length==1 && expired[0]==continued,"cleanup excludes machine reports and recent data");
            string token=ReportFiles.Selection(fixture,expired);
            File.SetLastWriteTimeUtc(continued,DateTime.UtcNow.AddDays(-119));
            bool stale=false;
            try{ReportFiles.Clean(fixture,90,token);}catch(IOException){stale=true;}
            Check(stale && File.Exists(continued),"changed preview cancels cleanup");
            ReportFiles.Clean(fixture,90,ReportFiles.Selection(fixture,expired));
            Check(!File.Exists(continued) && File.Exists(reports[0]),"approved scope cleanup preserves machine report");
            ReportFiles.Delete(fixture,ReportFiles.Id(fixture,reports[0]));
            Analysis.SaveIncident(fixture,boot,recovery,prior,history);
            Check(!File.Exists(reports[0]) && File.Exists(export),"deleted machine report stays deleted on repeated boot analysis");
            bool refused=false;
            try{ReportFiles.Id(fixture,current);}catch(IOException){refused=true;}
            Check(refused,"current timeline cannot be deleted through the archive action");
        }finally{Directory.Delete(fixture,true);}
        if(args.Length==3 && args[0]=="package"){
            var exe=System.Reflection.Assembly.LoadFrom(args[1]);
            exe.GetType("Bundle").GetMethod("Extract",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).Invoke(null,new object[]{args[2]});
            File.Copy(args[1],Path.Combine(args[2],"WhereError.exe"),true);
            Check(File.Exists(Path.Combine(args[2],"WhereError.exe.config")) && File.Exists(Path.Combine(args[2],"LibreHardwareMonitorLib.dll")),"offline installed layout");
            return;
        }
        if(args.Length>0){
            Application.EnableVisualStyles();
            string endpoint="WhereError.TestFocus."+Guid.NewGuid().ToString("N");
            using(var tracker=new ForegroundTracker(endpoint)){
                var state=ForegroundTracker.Read(endpoint);
                Check(state!=null && state.Item2<=DateTime.UtcNow.Ticks,"interactive tray provides a bounded foreground snapshot through the pipe");
            }
            using(var page=new TabPage{Size=new Size(720,420)})
            using(var bitmap=new Bitmap(720,420)){
                FaultChart.Show(page,examplePath,plotData);page.CreateControl();page.DrawToBitmap(bitmap,new Rectangle(0,0,720,420));
                Check(FaultChart.NiceCeiling(185)==200 && new double[]{0,1,9,14,880,11111}.All(n=>FaultChart.NiceCeiling(n)>=n && FaultChart.NiceCeiling(n)%4==0),"integer chart ticks cover all values");
                Check(page.Controls.OfType<ComboBox>().Single().Items.Count==7,"historical report chart renders on demand");
            }
            using(var window=new Dashboard(false)){
                window.CreateControl();window.ShowInTaskbar=false;window.Opacity=0;window.Show();
                window.CheckReportSelection();
                window.CheckEpisodeSelection();
                window.CheckSceneTab(sceneSummary);
                window.CheckTools();
                window.CheckOverview();
                window.SaveDemoPreview(args[0]);
                if(args.Length>=2)window.SaveCurvePreview(args[1],args.Length==4?args[2]:null,args.Length==4?args[3]:null);
                Check(window.Controls.Count>0,"desktop first-run render");
                window.OpenSensorTest();
                var search=(TextBox)window.Controls.Find("sensorSearch",true).Single();
                var list=(SensorList)window.Controls.Find("sensorReadings",true).Single();
                var example=new Dictionary<string,double>{{"CPU load %",20},{key,10}};
                window.SetReadings(example);
                Check(list.Items.Cast<SensorList.Reading>().Select(r=>r.category).Distinct().Count()==2 && list.Items.Count==2,"all sensors grouped");
                ((Button)window.Controls.Find("filter显卡",true).Single()).PerformClick();search.Text="解码 radeON";
                Check(list.Items.Count==1 && ((SensorList.Reading)list.Items[0]).key==key,"live category and search intersect");
                example[key]=75;window.SetReadings(example);
                Check(list.Items.Count==1 && ((SensorList.Reading)list.Items[0]).value.Contains("75"),"refresh preserves filter and updates value");
                ((Button)window.Controls.Find("filterCPU",true).Single()).PerformClick();Check(list.Items.Count==0,"empty filter result");
                search.Clear();Check(list.Items.Count==1 && ((SensorList.Reading)list.Items[0]).key=="CPU load %","clearing search keeps chosen category");window.Hide();
            }
        }
    }
    static NetRound[] Rounds(int gw,int a,int b){
        var last=DateTime.UtcNow;
        return Enumerable.Range(0,6).Select(i=>new NetRound{at=last.AddSeconds((i-5)*5),hasRoute=true,comparable=true,gateway=gw,first=a,second=b}).ToArray();
    }
    static void Stage25(){
        string root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE25-"+Guid.NewGuid())).FullName;
        try{
            var at=DateTime.Today.AddDays(2).AddSeconds(-20).ToUniversalTime();
            var start=at.AddMinutes(-5);
            var history=new ProcessComparison();var monitor=new StutterReports(root);
            var none=new NetRound[0];
            Func<int,ProcessComparison.Window> window=i=>new ProcessComparison.Window{
                at=at.AddSeconds(i*15+2).Ticks,game=start.Ticks,pid=35,focus=start.Ticks,mode=Tracking.Game,
                slow=i<3,incident=i<3?at.AddSeconds(i*15).Ticks:0,
                paging=new PagingEvidence{total=12288,available=i<3?148:3000,seconds=4,reads=i<3?310:2,
                    input=i<3?6000:12,output=390,latency=48,faults=i<3?370:2}};
            for(int i=0;i<3;i++){
                var w=window(i);
                var scene=new FrameScene{app="Example",from=w.at-40000000,to=w.at,gameStart=w.game,peakMs=350,
                    mode=w.mode,focusSince=w.focus,state=ProcessTraffic.Short,pagingState=1,concentrated=true};
                Tracking.Record(root,scene);Tracking.Record(root,scene);
                string compare=history.Observe(w);
                monitor.Observe(new DateTime(w.at,DateTimeKind.Utc),none,new TrafficWindow{scene=scene,
                    frameUtc=w.incident,frameEndUtc=w.incident+3500000,frameProcessStart=w.game,framePid=35,
                    frameEvidence="Example（PID 35） "+ProcessTraffic.Short,paging=history.PagingReport(w),comparison=compare});
            }
            var rows=Tracking.Rounds(root).ToArray();
            Check(rows.Length==3 && rows.All(r=>r.brief && !r.bad && r.mode==Tracking.Game) &&
                Tracking.BriefStats(rows).Contains("3 次") && Tracking.Stats(rows).Contains("暂无有效"),"short windows deduplicate separately from historical rate");
            var archive=ReportFiles.Reports(root).Single();
            var local=at.ToLocalTime();
            Check(SymptomReport.Overlaps(archive,local.AddSeconds(25),local.AddMinutes(1)) &&
                !SymptomReport.Overlaps(archive,local.AddDays(1),local.AddDays(2)),"lazy session bounds span midnight");
            var other=window(3);other.mode=Tracking.Burst;history.Observe(other);
            other=window(4);other.focus++;history.Observe(other);
            Dictionary<string,string> updates=null;
            for(int i=5;i<=7;i++){
                var good=window(i);history.Observe(good);updates=history.LaterAll(good);
                if(i<7)Check(updates==null,"exclude incident burst and switched foreground "+i);
            }
            Check(updates!=null && updates.Count==3 && history.LaterAll(window(8))==null,"all three incidents receive one later comparison");
            var control=new TrafficWindow{framePid=35,frameProcessStart=start.Ticks,scene=new FrameScene{to=window(7).at,mode=Tracking.Game},updates=updates};
            var sent=Recorder.Decode(Recorder.Encode(new Sample{traffic=control})).traffic;
            monitor.Observe(at.AddMinutes(2),none,sent);
            var view=new ReportEpisodes(archive,RunReports.Read(archive));
            Check(Enumerable.Range(0,3).All(i=>view[i].Contains("后续内存对照") && view[i].Contains("370 次")),"single archive retains initial and late evidence per event");
            var safe=System.Text.Encoding.UTF8.GetString(FaultPackage.Build(archive,view[0],FaultChart.Parse(archive,view[0]),null,true)["诊断报告.txt"]);
            Check(safe.Contains("本场单次短停顿　3 次") && safe.Contains("370 次") && !safe.Contains("Example"),"anonymous short count and selected evidence");
            var repairs=Path.Combine(root,"repairs.tsv");
            File.WriteAllText(repairs,"Example\t"+local.AddMinutes(-1).Ticks+"\t已解决");
            Tracking.Repair("Example",local,"关浏览器","待验证",repairs);
            Tracking.Repair("Example",local.AddSeconds(22),"暂停下载","待验证",repairs);
            var marks=Tracking.History(repairs);
            Check(marks.Length==3 && Tracking.Slice(rows,marks,"Example",Tracking.Game,at).Length==1,"legacy repair survives, both edges and crossing windows excluded");
            var event1=new Fact{provider="Display",id=4101,time=at};
            var disk=new Fact{provider="stornvme",id=129,time=at.AddSeconds(-2)};
            var retry=new Fact{provider="disk",id=153,time=at.AddSeconds(10)};
            var facts=new List<Fact>{event1,disk,retry};
            Check(FaultContext.Disk(facts,at).Contains("重置 #129") && !FaultContext.Disk(facts,at).Contains("153"),"storage context ignores post-event retry");
            var whea=new Fact{provider="Microsoft-Windows-WHEA-Logger",id=17,time=at.AddSeconds(-4),fields=new Dictionary<string,string>{
                {"PrimaryDeviceName","PCI\\EXAMPLE"},{"ErrorSeverity","2"},{"Segment","0"},{"Bus","1"},{"Device","0"},{"Function","0"}}};
            facts.Add(whea);
            facts.Add(new Fact{provider=whea.provider,id=17,time=at.AddMinutes(-10),fields=whea.fields});
            Check(FaultContext.Baseline(new[]{new Tracking.Round{at=at.AddMinutes(-10).AddSeconds(1),ms=4000}},facts,at.AddHours(-2),at).Contains("1/1"),"same identified device also appeared during smooth observation");
            Check(FaultContext.Hardware(whea).Contains("已纠正") && FaultContext.Hardware(whea).Contains("上游桥") &&
                FaultContext.Hardware(new Fact()).Contains("身份不足"),"WHEA location, severity and evidence boundary");
            string text=FaultContext.Interruption(new List<Fact>(),facts,new List<Sample>(),at,at.AddHours(8));
            Check(text.Contains("估计中断") && text.Contains("下次启动发现") && text.Contains("无法区分") && !text.Contains("重试"),"overnight interruption never attributes later errors");
            string timeline=Health.Describe(event1)+"\r\n"+Health.Describe(disk);
            string display=SymptomReport.Analyze("黑屏后恢复",local,root,"",timeline);
            Check(display.Contains("最匹配记录") && display.Contains("无法确认实际黑屏") && !SymptomReport.Analyze("蓝屏",local,root,"",timeline).Contains("最匹配记录"),"driver recovery separated from blue screen");
            string sleep=Health.Describe(new Fact{provider="Microsoft-Windows-Kernel-Power",id=42,time=at});
            Check(SymptomReport.Analyze("整机无响应后重启",local,root,"",sleep).Contains("先排除睡眠"),"sleep is not a crash");
            ReportFiles.Delete(root,ReportFiles.Id(root,archive));
            monitor.Observe(at.AddMinutes(3),none,sent);
            Check(!File.Exists(archive) && !SymptomReport.Analyze("游戏卡顿",local,root,"","").Contains("最匹配记录"),"lazy index and late controls respect deletion");
        }finally{Directory.Delete(root,true);}
    }
    static void Stage24Analysis(){
        var time=DateTime.UtcNow;
        var scene=new FrameScene{baselineFrom=time.AddMinutes(-1).Ticks,gameStart=time.AddMinutes(-5).Ticks};
        Func<int,int,int,int,int,int,Sample> gpu=(offset,id,used,shared,clock,limit)=>{
            long at=time.AddSeconds(offset).Ticks;
            string prefix="Sensitive | /gpu-nvidia/"+id+"/smalldata/",card="GPU "+id+" ";
            return new Sample{utc=at,sensorUtc=at,metrics=new Dictionary<string,double>{
                {prefix+"1 | D3D Dedicated Memory Used SmallData",used},{prefix+"2 | GPU Memory Total SmallData",8192},
                {prefix+"3 | D3D Shared Memory Used SmallData",shared},{prefix+"4 | GPU Core Load",97},
                {card+"thermal limit",limit},{card+"clock MHz",clock},{card+"load %",96}}};
        };
        var before=gpu(-6,0,7500,128,1850,0);
        var high=gpu(-1,0,7900,128,1850,0);
        var pressure=gpu(-1,0,8000,512,1850,0);
        var heat=gpu(-1,0,8000,512,1100,1);
        Func<Sample[],string> describe=rows=>Bottleneck.Graphics(rows,scene,time.Ticks);
        Check(Bottleneck.Candidates(describe(new[]{before,high})).Length==0,"high memory alone is not a cause");
        Check(Bottleneck.Candidates(describe(new[]{before,pressure})).Single().Contains("共享增加 384"),"same card rise in dedicated and shared usage");
        Check(Bottleneck.Candidates(describe(new[]{before,gpu(-1,1,8000,512,1100,1)})).Length==0,"no cross GPU correlation");
        Check(Bottleneck.Candidates(describe(new[]{before,high,gpu(1,0,8000,512,1100,1)})).Length==0,"later thermal flag is not pre-event evidence");
        Check(Bottleneck.Candidates(describe(new[]{gpu(-18,0,7500,128,1850,0),gpu(-10,0,8000,512,1100,1)})).Length==0,"stale card sample ignored");
        string combined=describe(new[]{before,heat});
        Check(Bottleneck.Candidates(combined).Length==2 && Bottleneck.Safe(combined).Count()==2,"two supported candidates with safe numerical evidence");
        scene.baselineFrom=time.AddSeconds(-3).Ticks;
        Check(Bottleneck.Candidates(describe(new[]{before,heat})).Length==0,"switch or new mode invalidates old baseline");
        Check(!Bottleneck.Safe(combined.Replace("1100","SecretName")).Any(s=>s.Contains("SecretName")),"reject injected card labels");
        var h=new ProcessComparison();
        var memory=new PagingEvidence{total=12288,available=280,seconds=4,faults=180,reads=150,input=3600,latency=52,output=512};
        var bad=new ProcessComparison.Window{paging=memory,at=1,game=3,pid=8,slow=true,incident=42};
        bad.rates[new ProcessComparison.ProcessKey("Secret",24,3)]=new ProcessComparison.Rate{disk=102};h.Observe(bad);
        string first=h.PagingReport(bad);
        Check(first.Contains("后台读写较多") && first.Contains("102 MiB/s") && !first.Contains("较强关联"),"background transfer weakens attribution");
        for(int i=0;i<6;i++){
            var good=new ProcessComparison.Window{at=i+2,game=3,pid=8,deep=i<3,paging=memory};
            h.Observe(good);var late=h.LaterAll(good);
            if(i==5)Check(late!=null && late["42"].Contains("流畅时也有") && h.LaterAll(good)==null,"later baseline targets original event once");
            else Check(late==null,"insufficient same-mode baseline "+i);
        }
        string path="2026-12-06_10-00-00_自动卡顿线索.txt";
        string raw=combined+"\r\n"+first;
        var bundle=System.Text.Encoding.UTF8.GetString(FaultPackage.Build(path,raw,FaultChart.Parse(path,raw),null,true)["诊断报告.txt"]);
        Check(Bottleneck.Candidates(raw).Length==2 && Bottleneck.Safe(raw).All(bundle.Contains) && !bundle.Contains("Sensitive"),"same two findings in redacted preview");
        string detail=Tracking.Details(new[]{new Tracking.Round{at=time,ms=4000,peak=510,paging=1},new Tracking.Round{at=time.AddSeconds(12),ms=4000}});
        Check(detail.Contains("8 秒/分钟") && detail.Contains("510 ms") && detail.Contains("1/1") && detail.Contains("缺失 1"),"observed time, peak and missing counter coverage");
    }
    static void LongSession(){
        string root=Path.Combine(Path.GetTempPath(),"WhereError-long-"+Guid.NewGuid());
        try{
            var at=DateTime.UtcNow;var rec=new StutterReports(root);
            var none=new NetRound[0];
            var samples=Directory.CreateDirectory(Path.Combine(root,"sessions",Recorder.BootKey(Recorder.Boot()))).FullName;
            var start=at.AddMinutes(-2);
            File.WriteAllLines(Path.Combine(samples,start.Ticks+"-data.log"),Enumerable.Range(0,560).Select(i=>
                Recorder.Encode(new Sample{utc=start.AddSeconds(2*i).Ticks,metrics=new Dictionary<string,double>{{"CPU temperature C",60+i%15}}})));
            var watch=Stopwatch.StartNew();
            for(int i=0;i<100;i++){
                var time=at.AddSeconds(9*i);
                rec.Observe(time.AddSeconds(3),none,new TrafficWindow{framePid=8,frameProcessStart=start.Ticks,
                    frameUtc=time.Ticks,frameEndUtc=time.AddMilliseconds(501+i).Ticks,frameEvidence="SecretGame（PID 8） 前台画面冻结线索。"});
            }
            rec.Observe(at.AddSeconds(1060),none,null);
            long elapsed=watch.ElapsedMilliseconds;watch.Restart();
            string file=ReportFiles.Reports(root).Single();
            var view=new ReportEpisodes(file,RunReports.Read(file));
            Check(view.Count==100 && view[99].Contains("501 ms") && view[0].Contains("600 ms") && !view[0].Contains("等待后续") &&
                view[0].Contains("后两分钟") && view[99].Contains("后两分钟"),"100 incidents one archive, replay "+elapsed+" ms open "+watch.ElapsedMilliseconds+" ms size "+new FileInfo(file).Length);
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    static void Stage24(){
        long a,b;string reason;
        foreach(int gap in new[]{16,149,150,350,499,500,850}){
            var stamps=new List<long>{0};
            for(int i=0;i<120;i++)stamps.Add(stamps.Last()+(i==60?gap:16)*10000L);
            string line=ProcessTraffic.FrameEvidence(stamps,true,out a,out b,out reason);
            Check((gap<150?line==null:line!=null && line.StartsWith(gap<500?ProcessTraffic.Short:"前台画面冻结") && b-a==gap*10000L)
                && ProcessTraffic.FrameEvidence(stamps,false,out a,out b)==null,"single gap and unknown foreground "+gap);
            if(gap>=150)Check(ProcessTraffic.FrameEvidence(stamps.Take(62).ToList(),true,out a,out b,out reason)==null && reason==ProcessTraffic.Edge,"incomplete recovery "+gap);
        }
        var auto=new AutoMonitor();
        long now=DateTime.UtcNow.Ticks;
        Func<string,int,bool,string,FrameScene> make=(app,pid,render,state)=>{
            now+=15*TimeSpan.TicksPerSecond;
            return new FrameScene{candidatePid=pid,candidateStart=100,app=app,rendering=render,state=state,from=now-4*TimeSpan.TicksPerSecond,to=now};
        };
        var lobby=make("LeagueClientUx",1,true,"有效帧不足");
        Check(auto.Update(lobby)==22000 && lobby.automatic==null,"launcher stays idle");
        var lol=make("League of Legends",2,false,"有效帧不足");
        Check(auto.Update(lol)==7000 && lol.automatic==AutoMonitor.Game,"League gameplay needs no GPU threshold or DXGI evidence");
        var first=make("UnknownGame",3,true,"已采样，未发现帧异常");
        Check(auto.Update(first)==7000 && first.automatic==null,"unknown renderer receives an early recheck");
        var second=make("UnknownGame",3,true,"已采样，未发现帧异常");
        Check(auto.Update(second)==7000 && second.automatic==AutoMonitor.Render,"sustained rendering raises coverage");
        var incidentWindow=make("UnknownGame",3,true,ProcessTraffic.Short);
        Check(auto.Update(incidentWindow)==1000 && incidentWindow.automatic==AutoMonitor.Burst,"automatic incident burst");
        var reuse=make("UnknownGame",3,false,"有效帧不足");reuse.candidateStart++;
        Check(auto.Update(reuse)==22000 && reuse.automatic==null,"focus change clears incident even with identical PID");
        Check(auto.Update(make("UnknownGame",4,true,"有效帧不足"))==7000,"renderer recognized again");
        Check(auto.Update(make("chrome",5,true,"已采样，未发现帧异常"))==22000,"browser does not promote by rendering alone");
        foreach(var desktopName in new[]{"Weixin","WECHAT","chrome","Discord"}){
            Check(new[]{ProcessTraffic.Short,ProcessTraffic.Edge,"已采样，发现帧异常"}.All(state=>{
                var sample=make(desktopName,5,true,state);
                return auto.Update(sample)==22000 && sample.automatic==null;
            }),"desktop redraw does not enter game burst "+desktopName);
        }
        Check(auto.Update(make("TFTTencentClient-Win64-Shipping",6,true,ProcessTraffic.Short))==1000,
            "real game still triggers short stall burst after desktop focus");
        Check(auto.Update(make("Rare",6,true,"采集丢失"))==22000,"lost frame events do not promote");
        Check(auto.Update(make("Rare",6,true,ProcessTraffic.Short))==1000,"first anomaly without history raises coverage");
        now+=46*TimeSpan.TicksPerSecond;
        Check(auto.Update(make("Rare",6,false,"有效帧不足"))==22000 && !AutoMonitor.Active(incidentWindow,now),"automatic expiry");
        Check(auto.Update(null)==22000 && auto.Update(make("League of Legends",0,false,"前台未确认"))==22000,"unknown focus returns to normal");
        string root=Path.Combine(Path.GetTempPath(),"whereerror-24-"+Guid.NewGuid());
        try{
            var boot=Recorder.Boot();var at=DateTime.Today.AddDays(2).AddSeconds(-40).ToUniversalTime();
            string session=Directory.CreateDirectory(Path.Combine(root,"sessions",Recorder.BootKey(boot))).FullName;
            var scene=new FrameScene{from=at.AddSeconds(-2).Ticks,to=at.AddSeconds(2).Ticks,app="Game",gameStart=at.AddSeconds(-4).Ticks,
                state="已采样，未发现帧异常",pagingState=1,processState=1,pauseFrom=at.AddSeconds(2).Ticks,pauseUntil=at.AddSeconds(24).Ticks};
            var sample=new Sample{scene=scene,utc=at.AddSeconds(3).Ticks,metrics=new Dictionary<string,double>{{"CPU temperature C",65}}};
            File.WriteAllLines(Path.Combine(session,sample.utc+"-part.log"),new[]{Recorder.Encode(sample),"truncated"});
            string coverage=SymptomReport.Coverage(root,at.ToLocalTime(),"Game");
            Check(coverage.Contains("未发现帧异常") && coverage.Contains("分页　有同期窗口") && coverage.Contains("最近采样"),"exact time matches frame, system and paging");
            Check(SymptomReport.Coverage(root,at.ToLocalTime(),"Other").Contains("与查询应用不同") &&
                SymptomReport.Coverage(root,at.AddSeconds(10).ToLocalTime(),"").Contains("计划内") &&
                SymptomReport.Coverage(root,at.AddSeconds(30).ToLocalTime(),"").Contains("状态未知"),"different game, pause and missing coverage");
            var rec=new StutterReports(root);
            var w=new TrafficWindow{framePid=3,frameProcessStart=scene.gameStart,frameUtc=at.Ticks,frameEndUtc=at.AddMilliseconds(350).Ticks,
                frameEvidence="Game（PID 3） "+ProcessTraffic.Short};
            var none=new NetRound[0];
            rec.Observe(at.AddSeconds(1),none,w);
            new StutterReports(root).Observe(at.AddSeconds(1),none,w);
            string game=ReportFiles.Reports(root).Single();
            Check(new GameArchive(RunReports.Read(game)).entries.Count==1 && !RunReports.Read(game).Contains("等待后续"),"short event compact and deduplicated");
            w.frameUtc=at.AddSeconds(1).Ticks;w.frameEndUtc=at.AddMilliseconds(1850).Ticks;w.frameEvidence="Game（PID 3） 前台画面冻结";
            rec.Observe(at.AddSeconds(3),none,w);
            w.framePid=0;w.frameUtc=at.AddSeconds(2).Ticks;
            rec.Observe(at.AddSeconds(4),none,w);
            var restart=new StutterReports(root);restart.Recover(at.AddSeconds(90),boot);
            restart.Observe(at.AddSeconds(150),none,null);
            Check(ReportFiles.Reports(root).Count()==2 && ReportFiles.Reports(root).All(f=>RunReports.Read(f).Contains("记录服务曾中断") &&
                !RunReports.Read(f).Contains("等待后续") && RunReports.Read(f).Contains("系统采样缺口")),"game and daily resume after service restart");
            w.framePid=3;w.frameUtc=at.AddSeconds(151).Ticks;w.frameEndUtc=at.AddMilliseconds(151850).Ticks;
            restart.Observe(at.AddSeconds(153),none,w);
            new StutterReports(root).Recover(at.AddSeconds(180),at.AddSeconds(170));
            var raw=RunReports.Read(game);
            new StutterReports(root).Recover(at.AddSeconds(200),at.AddSeconds(170));
            Check(raw.Contains("已跨启动") && raw==RunReports.Read(game),"boot boundary and idempotent finalization");
            ReportFiles.Delete(root,ReportFiles.Id(root,game));
            new StutterReports(root).Recover(at.AddSeconds(300),boot);
            Check(!File.Exists(game),"recovery respects deletion");
            using(var queue=new System.Collections.Concurrent.BlockingCollection<Sample>()){
                queue.Add(sample);queue.CompleteAdding();
                Recorder.WriteQueue(Path.Combine(root,"absent"),queue);
                Check(CaptureHealth.Summary(DateTime.UtcNow).Contains("近期写入失败") &&
                    !CaptureHealth.Summary(DateTime.UtcNow.AddMinutes(2)).Contains("近期写入失败"),"journal failure reported without killing writer");
            }
            for(int i=0;i<3;i++){
                sample.utc=scene.to=at.AddSeconds(30*i).Ticks;scene.state="前台未确认";CaptureHealth.Observe(sample);
            }
            Check(CaptureHealth.Summary(at).Contains("连续 3") && CaptureHealth.Summary(at).Contains("未刷新"),"stale sensors and missing focus warning");
            sample.sensorUtc=sample.utc=scene.to=at.AddSeconds(90).Ticks;scene.state="有效帧不足";CaptureHealth.Observe(sample);
            Check(!CaptureHealth.Summary(at.AddSeconds(90)).Contains("关注　"),"warnings clear after recovery");
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    static void PagingRules(){
        var history=new ProcessComparison();
        var before=new Dictionary<int,ProcessComparison.Counter>{
            {8,new ProcessComparison.Counter{born=1,hardFaults=100}},{10,new ProcessComparison.Counter{born=2}}};
        var after=new Dictionary<int,ProcessComparison.Counter>{
            {8,new ProcessComparison.Counter{born=1,hardFaults=500}},{10,new ProcessComparison.Counter{born=2,name="PrivateApp",privateBytes=120*1048576}}};
        for(int i=1;i<=3;i++)history.Observe(new ProcessComparison.Window{game=1,pid=8,at=i,
            paging=new PagingEvidence{seconds=4,total=12288,available=3000,reads=2,input=8,faults=3}});
        var p=new PagingEvidence{total=12288,available=172,commit=80,reads=486,input=17000,output=1,latency=126,queue=4};
        var w=ProcessComparison.Delta(before,after,4,8,p);w.pid=8;w.game=1;w.slow=true;w.at=4;
        history.Observe(w);
        string text=history.PagingReport(w);
        Check(text.Contains(PagingEvidence.Pressure) && text.Contains("400 次") && text.Contains("卡顿 1/1，流畅 0/3") && text.Contains("PrivateApp"),"low available RAM, hard faults, disk wait and smooth controls");
        var raw="应用帧提交波动　Game（PID 8） 前台画面冻结\r\n"+text;
        Check(ReportBrief.Read(raw,false).StartsWith("本次归因　"+PagingEvidence.Pressure),"memory diagnosis on first screen");
        string file="2026-12-06_10-00-00_自动卡顿线索.txt";
        var safe=System.Text.Encoding.UTF8.GetString(FaultPackage.Build(file,raw,FaultChart.Parse(file,raw),null,true)["诊断报告.txt"]);
        Check(!safe.Contains("PrivateApp") && safe.Contains("120 MiB") && safe.Contains("400 次") && safe.Contains("126 ms") && safe.Contains("流畅 0/3"),"paging export is numerical and anonymous");
        string root=Path.Combine(Path.GetTempPath(),"WhereError-paging-"+Guid.NewGuid());
        try{
            var at=DateTime.UtcNow;
            var game=new TrafficWindow{framePid=8,frameProcessStart=at.AddMinutes(-5).Ticks,frameUtc=at.AddMilliseconds(-856).Ticks,
                frameEndUtc=at.Ticks,frameEvidence="Game（PID 8） 前台画面冻结",paging=text};
            var sent=Recorder.Decode(Recorder.Encode(new Sample{utc=at.Ticks,traffic=game,metrics=new Dictionary<string,double>()}));
            var recorder=new StutterReports(root);
            recorder.Observe(at,new NetRound[0],sent.traffic);
            recorder.Observe(at.AddMinutes(3),new NetRound[0],null);
            var report=RunReports.Read(ReportFiles.Reports(root).Single());
            Check(report.Contains(text) && report.Contains("后两分钟") && ReportBrief.Read(report,false).Contains("400 次"),"paging survives service transport and finalized game report");
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
        p.available=4096;
        Check(history.PagingReport(w).Contains(PagingEvidence.Storage),"healthy RAM with latency prioritizes storage");
        p.latency=1;
        Check(history.PagingReport(w).Contains(PagingEvidence.Loading),"resource reads alone are inconclusive");
        p.available=172;p.faults=0;
        Check(history.PagingReport(w).Contains(PagingEvidence.Low),"low RAM alone does not prove paging");
        p.reads=-1;
        Check(history.PagingReport(w).Contains(PagingEvidence.Missing),"missing counters do not become zero");
        after[8].born=9;
        Check(ProcessComparison.Delta(before,after,4,8,new PagingEvidence()).paging.faults<0,"PID reuse has no fault delta");
    }
    static void StageTwo(string root){
        Directory.CreateDirectory(root);
        try{
            var at=new DateTime(2026,12,7,22,0,0,DateTimeKind.Local).ToUniversalTime();
            var session=Directory.CreateDirectory(Path.Combine(root,"sessions",Recorder.BootKey(Recorder.Boot()))).FullName;
            var shared=new Sample{utc=at.AddSeconds(-10).Ticks,metrics=new Dictionary<string,double>{{"CPU temperature C",66}}};
            var earlier=new Sample{utc=at.AddSeconds(-110).Ticks,metrics=new Dictionary<string,double>{{"CPU temperature C",52}}};
            var after=new Sample{utc=at.AddSeconds(135).Ticks,metrics=new Dictionary<string,double>{{"CPU temperature C",88}}};
            File.WriteAllLines(Path.Combine(session,earlier.utc+"-part.log"),new[]{Recorder.Encode(earlier),Recorder.Encode(shared),Recorder.Encode(after)});
            var rec=new StutterReports(root);
            for(int i=0;i<2;i++){
                var t=at.AddSeconds(30*i);
                string ms=i==0?"850":"620";
                rec.Observe(t.AddSeconds(1),new NetRound[0],new TrafficWindow{framePid=14,frameProcessStart=at.AddMinutes(-3).Ticks,
                    frameUtc=t.Ticks,frameEndUtc=t.AddMilliseconds(int.Parse(ms)).Ticks,comparison="Window"+i,
                    frameEvidence="TslGame（PID 14） 前台画面冻结\r\n"+t.ToLocalTime().ToString(StutterReports.Clock)+"  帧提交间隔峰值 "+ms+" ms"});
            }
            var file=ReportFiles.Reports(root).Single();
            rec.Observe(at.AddSeconds(145),new NetRound[0],null);
            var partial=new ReportEpisodes(file,RunReports.Read(file));
            Check(partial.Count==2 && partial[1].Contains("后两分钟") && partial[0].Contains("等待后续"),"overlapping events finalize independently");
            rec.Observe(at.AddSeconds(175),new NetRound[0],null);
            string raw=RunReports.Read(file);
            var view=new ReportEpisodes(file,raw);
            Check(raw.Split(new[]{"CPU 66 °C"},StringSplitOptions.None).Length==2 && view[1].Contains("CPU 66 °C") && view[0].Contains("CPU 66 °C"),"overlapping telemetry stored once and expanded twice");
            Check(view.labels[0].Contains("第 2 次 · 620 ms") && view.labels[1].Contains("第 1 次 · 850 ms"),"episode chronology and duration");
            for(int i=0;i<2;i++){
                string text=view[i];var plot=FaultChart.Parse(file,text);
                Check(plot.marker==at.ToLocalTime().AddSeconds(30*(1-i)) && (plot.spanEnd-plot.marker).TotalMilliseconds==(i==0?620:850) &&
                    plot.series["帧提交间隔峰值 (ms)"].Count==1 && text.Contains("Window"+(1-i)) && !text.Contains("Window"+i),"isolated frame marker, duration and evidence "+i);
                var anon=System.Text.Encoding.UTF8.GetString(FaultPackage.Build(file,text,plot,null,true)["诊断报告.txt"]);
                Check(!anon.Contains(i==0?"850 ms":"620 ms") && !anon.Contains("TslGame") && !text.Contains(i==0?"CPU 52 °C":"CPU 88 °C"),"selected export excludes neighboring event "+i);
            }
            var legacy=GameArchive.First(view[0])+"\r\n"+GameArchive.Key(view[1])+"\r\n"+GameArchive.Key(view[0])+"\r\n最近一次现场\r\n"+view[0].Substring(view[0].IndexOf("应用帧提交波动"));
            var old=new ReportEpisodes(file,legacy);
            Check(old.Count==2 && old[1].Contains(GameArchive.Legacy) && FaultChart.Parse(file,old[1]).series.Count==0 && !old[1].Contains("620 ms"),"legacy ledger cannot borrow newest graph");
            var boot=at.AddDays(-10);
            var service=new RunReports(root,boot);service.Initialize();
            for(int i=0;i<6;i++){
                bool hang=i==4;
                var fields=new Dictionary<string,string>{{"AppName",i==5?"Other.exe":"TslGame.exe"},{"AppVersion",i==1?"0.9":"1.0"},{"ModuleName","Engine.dll"},{"ExceptionCode",i==0?"0xC0000005":"c0000005"}};
                service.Add(new Fact{provider=hang?"Application Hang":"Application Error",id=hang?1002:1000,time=at.AddSeconds(new[]{-86400,-500,-16,0,-1,1}[i]),record=201+i,fields=fields},new List<Fact>());
            }
            var apps=ApplicationIncident.Read(root,boot.ToLocalTime(),at.ToLocalTime().AddMinutes(1)).ToArray();
            var chosen=apps.Single(a=>a.at==at.ToLocalTime());
            var analysis=chosen.Explain(apps.Concat(apps));
            string chosenText=RunReports.Sections(RunReports.Read(chosen.path)).Single(section=>ApplicationIncident.Parse(chosen.path,section).id==chosen.id);
            var crashShare=System.Text.Encoding.UTF8.GetString(FaultPackage.Build(chosen.path,chosenText,FaultChart.Parse(chosen.path,chosenText),null,true,root)["诊断报告.txt"]);
            Check(crashShare.Contains("同版本同签名 3 次") && crashShare.Contains("无响应 1 次") && !crashShare.Contains("TslGame") && !crashShare.Contains("Engine.dll"),"anonymous crash package uses selected version and excludes application identity");
            Check(analysis.Contains("3/4") && analysis.Contains("无响应 1 次") && analysis.Contains("访问冲突") && analysis.Contains("不能证明"),"application crash recurrence across dates, version isolation and hang separation");
            Check(chosen.Explain(apps.Where(a=>a.at>at.ToLocalTime().AddDays(-1))).Contains("2/3"),"same version, code, module 2/3");
            var missing=ApplicationIncident.Parse(file,RunReports.Stamp(at)+"  软件崩溃  TslGame.exe  c0000005  engine.dll\r\n故障模块  engine.dll\r\n异常代码  c0000005");
            Check(missing.Signature==null && missing.Explain(apps).Contains("不完整"),"legacy missing version cannot confirm match");
            string crash=SymptomReport.Analyze("软件闪退",at.ToLocalTime().AddSeconds(1),root,"TslGame","");
            Check(crash.Contains("3/4") && !crash.Contains("Other.exe") && crash.IndexOf("软件闪退　TslGame.exe")<crash.IndexOf("最长帧间隔"),"symptom and application prioritized over unrelated nearest event");
            string slow=SymptomReport.Analyze("游戏卡顿",at.ToLocalTime().AddSeconds(31),root,"TslGame.exe","");
            Check(slow.Contains("游戏卡顿　TslGame") && slow.IndexOf("620 ms")<slow.IndexOf("850 ms"),"nearest episode selected by symptom");
            Check(SymptomReport.Analyze("软件无响应",at.ToLocalTime(),root,"TslGame","").Contains("无响应单独统计") &&
                SymptomReport.Analyze("突然关机或重启",at.ToLocalTime(),root,"","").Contains("未找到直接匹配"),"hang and missing machine incident remain distinct");
        }finally{Directory.Delete(root,true);}
    }
    static void StageOne(string root){
        Directory.CreateDirectory(root);
        try{
            var at=new DateTime(2026,12,7,22,0,0,DateTimeKind.Local).ToUniversalTime();
            var file=Path.Combine(root,"2026-12-08_08-00-00_启动时发现上次异常中断_整机诊断报告_x.txt");
            var body=Analysis.Report(new List<Fact>{new Fact{provider="EventLog",id=6008,interruption=at}},new List<Fact>(),new List<Sample>(),1,at.AddHours(10));
            File.WriteAllText(file,body);
            string caption;FaultChart.Latest(new[]{file},out caption);
            Check(FaultChart.Occurred(file)==at.ToLocalTime() && FaultChart.Parse(file,body).marker==at.ToLocalTime() && caption==FaultChart.ArchiveCaption(file),"overnight outage without samples has one time");
            string earlier=Path.Combine(root,"2026-12-07_08-00-00_整机诊断报告_a.txt");
            File.WriteAllText(earlier,"硬件线索：存在 WHEA 硬件记录。\r\n同期 WHEA 设备　A");
            var distinct=Analysis.CompareReboots(root,file,"硬件线索：存在 WHEA 硬件记录。\r\n同期 WHEA 设备　B");
            Check(!distinct.Contains("重复线索") && Analysis.CompareReboots(root,file,File.ReadAllText(earlier)).Contains("重复线索"),"WHEA repeats need matching device evidence");
            var burst=Rounds(3,25,25);
            for(int i=0;i<6;i++){
                burst[i].at=at.AddSeconds(5*i-25);burst[i].down=10000000;
                if(i>=4)burst[i].first=burst[i].second=140;
            }
            var w=new TrafficWindow{start=at.AddSeconds(-4).Ticks,end=at.Ticks,top=new[]{new TrafficRate{name="SecretDownload",down=8000000}}};
            Check(NetworkMonitor.Diagnose(burst).Contains("短时") && NetworkMonitor.Competition(w,burst).Contains("SecretDownload") && ReportBrief.Network(burst,w).Contains("争用"),"140 ms relative spike shared by live and saved reports");
            burst[4].gateway=burst[5].gateway=55;
            Check(ReportBrief.Network(burst,null).Contains("本地链路") && NetworkMonitor.Diagnose(burst).Contains("55 ms"),"relative gateway delay below 60 ms");
            burst[4].gateway=burst[5].gateway=3;burst[5].path="new";
            Check(!StutterReports.NetworkSpike(burst),"route change resets baseline");
            burst[5].path=null;
            var record=new StutterReports(root);
            var game=new TrafficWindow{framePid=21,frameProcessStart=at.AddHours(-1).Ticks,frameUtc=at.AddSeconds(-30).Ticks,frameEndUtc=at.AddSeconds(-30).AddMilliseconds(850).Ticks,frameEvidence="Game（PID 21） 冻结"};
            record.Observe(at,burst,game);
            var files=ReportFiles.Reports(root).ToArray();
            var net=files.Single(p=>p.Contains("当日汇总"));
            Check(files.Length==2 && !RunReports.Read(files.Single(p=>p.Contains("游戏会话"))).Contains("网络异常首轮"),"separate unrelated freeze and network events");
            var unmatched=new TrafficWindow{start=at.AddSeconds(1).Ticks,end=at.AddSeconds(4).Ticks,top=w.top};
            record.Observe(at.AddSeconds(5),new NetRound[0],unmatched);
            Check(RunReports.Read(net).Contains("覆盖 0/2") && !RunReports.Read(net).Contains("SecretDownload"),"non-overlapping traffic ignored");
            record.Observe(at.AddSeconds(8),new NetRound[0],w);
            var raw=RunReports.Read(net);
            Check(raw.Contains("覆盖 1/2") && raw.Contains("64 Mbps") && raw.Contains("80 Mbps") && raw.Contains("SecretDownload"),"late traffic updates original event");
            var safe=System.Text.Encoding.UTF8.GetString(FaultPackage.Build(net,raw,FaultChart.Parse(net,raw),null,true)["诊断报告.txt"]);
            Check(safe.Contains("覆盖 1/2") && safe.Contains("25 / 25 ms") && safe.Contains("64 Mbps") && !safe.Contains("SecretDownload"),"redacted traffic retains rates and coverage");
            var monitor=new NetworkMonitor(root);
            foreach(var r in burst)monitor.Update(r,w);
            Check(monitor.summary.Contains("短时") && monitor.summary.Contains("SecretDownload"),"live summary uses identical process evidence");
            for(int i=1;i<=14;i++){
                var next=new NetRound{at=at.AddSeconds(5*i),hasRoute=true,comparable=true,gateway=3,first=140,second=140};
                monitor.Update(next,null);
            }
            Check(monitor.summary.Contains("持续异常") && monitor.summary.Contains("16 轮"),"sustained spike survives 12-probe buffer");
            monitor.Update(new NetRound{at=at.AddSeconds(75),hasRoute=true,comparable=true,gateway=3,first=25,second=25},null);
            Check(monitor.summary.Contains("已回落") && monitor.summary.Contains(RunReports.Stamp(at.AddSeconds(70))) && monitor.summary.Contains(RunReports.Stamp(at.AddSeconds(75))),"live recovery distinguishes incident and current time");
            ReportFiles.Delete(root,ReportFiles.Id(root,net));
            record.Observe(at.AddSeconds(150),new NetRound[0],w);
            Check(!File.Exists(net),"late update respects deletion");
        }finally{Directory.Delete(root,true);}
    }
    static void NetworkRules(){
        Check(NetworkMonitor.Diagnose(Rounds(3,20,30)).Contains("平稳"),"responsive gateway and internet");
        Check(NetworkMonitor.Diagnose(Rounds(-1,20,30)).Contains("无法认定"),"silent gateway with healthy internet");
        Check(NetworkMonitor.Diagnose(Rounds(80,250,280)).Contains("电脑到路由器"),"local segment latency");
        Check(NetworkMonitor.Diagnose(Rounds(2,250,280)).Contains("上游"),"two degraded internet paths with stable gateway");
        Check(NetworkMonitor.Diagnose(Rounds(2,250,20)).Contains("单个"),"single degraded target");
        Check(NetworkMonitor.Diagnose(Rounds(2,-1,-1)).Contains("ICMP"),"unresponsive public targets remain ambiguous");
        var intermittent=Rounds(4,20,25).Concat(Rounds(4,20,25)).ToArray();
        intermittent[3].first=intermittent[3].second=intermittent[8].first=intermittent[8].second=-1;
        Check(NetworkMonitor.Diagnose(intermittent).Contains("间歇性"),"intermittent paired public losses");
        var adapter=Guid.NewGuid();var at=DateTime.UtcNow;
        var reset=new Fact{provider="Microsoft-Windows-NDIS",id=10400,time=at.AddSeconds(-15),
            fields=new Dictionary<string,string>{{"IfGuid",adapter.ToString("B")}}};
        Check(NetworkMonitor.MatchesReset(reset,adapter,at) && !NetworkMonitor.MatchesReset(reset,Guid.NewGuid(),at) &&
            !NetworkMonitor.MatchesReset(reset,adapter,at.AddMinutes(3)),"NDIS reset must match interface and time");
        var rounds=Rounds(3,220,210);var last=rounds.Last();last.comparable=false;
        Check(NetworkMonitor.Diagnose(rounds).Contains("同一条"),"split routes have no common attribution");
        last.comparable=true;last.drops=8;
        Check(NetworkMonitor.Diagnose(rounds).Contains("网卡报告"),"local interface discards");
        last.hasRoute=false;
        Check(NetworkMonitor.Diagnose(rounds).Contains("本机连接"),"unavailable route");
        last.hasRoute=true;last.drops=0;last.up=400000;
        var w=new TrafficWindow{start=last.at.AddSeconds(-3).Ticks,end=last.at.AddSeconds(1).Ticks,
            top=new[]{new TrafficRate{pid=1,name="测试应用",up=500000,down=32000}}};
        Check(NetworkMonitor.Competition(w,rounds).Contains("测试应用"),"overlapping interface traffic and two degraded public paths");
        last.up=0;
        Check(NetworkMonitor.Competition(w,rounds)=="","loopback-only traffic cannot implicate an application");
        last.up=400000;w.start-=TimeSpan.FromMinutes(2).Ticks;w.end-=TimeSpan.FromMinutes(2).Ticks;
        Check(NetworkMonitor.Competition(w,rounds)=="" && NetworkMonitor.Processes(w,last.at).Contains("等待"),"stale traffic window ignored");
        using(var map=System.IO.MemoryMappedFiles.MemoryMappedFile.CreateNew(null,SensorService.Capacity))
        using(var view=map.CreateViewAccessor()){
            SensorService.Write(view,new Sample{metrics=new Dictionary<string,double>(),traffic=w});
            Check(SensorService.Read(view).traffic.top[0].up==500000,"process window crosses sensor channel");
        }
    }
    static void LiveNetwork(){
        // Exercise both ends locally, without generating public test traffic.
        using(var done=new ManualResetEvent(false))
        using(var receiver=new UdpClient(new IPEndPoint(IPAddress.Loopback,0)))
        using(var sender=new UdpClient()){
            var endpoint=(IPEndPoint)receiver.Client.LocalEndPoint;
            var payload=new byte[1200];
            var generator=new Thread(delegate(){
                IPEndPoint remote=null;
                while(!done.WaitOne(2)){
                    for(int i=0;i<8;i++){sender.Send(payload,payload.Length,endpoint);receiver.Receive(ref remote);}
                }
            }){IsBackground=true};
            generator.Start();
            try{
                int pid=Process.GetCurrentProcess().Id;
                var w=ProcessTraffic.Measure(done,"WhereError.NetworkCheck."+pid);
                Check(w.top.Any(p=>p.pid==pid && p.up>0 && p.down>0),"live UDP upload and download attributed to test PID");
            }finally{done.Set();generator.Join(2000);}
        }
    }
    static void LiveReport(){
        var dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WhereError-network-"+Guid.NewGuid())).FullName;
        var network=new NetworkMonitor(dir);
        try{
            network.Start();
            var path=Path.Combine(dir,NetworkMonitor.ReportName);
            var wait=Stopwatch.StartNew();
            string text="";
            while(wait.Elapsed.TotalSeconds<30){
                if(File.Exists(path)){
                    text=RunReports.Read(path);
                    if(text.Contains("近期分段探测") && !text.Split('\n')[1].Contains("正在建立网络基线"))break;
                }
                Thread.Sleep(500);
            }
            Check(text.Contains("近期分段探测") && text.Contains("近期时间线") && !text.Contains("暂不可用："),"live route sampling and report file");
            Console.WriteLine(text.Split('\n')[1]);
        }finally{Recorder.Shutdown.Set();network.Join();Directory.Delete(dir,true);}
    }
}

// Render the release preview with deterministic examples instead of host telemetry.
internal sealed partial class Dashboard {
    [System.Runtime.InteropServices.DllImport("user32")]
    static extern bool PrintWindow(IntPtr window,IntPtr dc,uint flags);
    static void CaptureRelease(Form view,string path){
        view.Update();
        using(var image=new Bitmap(view.ClientRectangle.Width,view.ClientRectangle.Height)){
            using(var g=Graphics.FromImage(image)){
                IntPtr dc=g.GetHdc();
                try{if(!PrintWindow(view.Handle,dc,3))throw new IOException("窗口截图失败");}finally{g.ReleaseHdc(dc);}
            }
            image.Save(path,System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    internal void SaveReleasePreviews(string destination,string isolatedRoot=null){
        refresh.Stop();
        var root=isolatedRoot??Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WhereError-preview-"+Guid.NewGuid())).FullName;
        try{
            var dir=Directory.CreateDirectory(Path.Combine(root,"reports")).FullName;
            var games=Directory.CreateDirectory(Path.Combine(dir,StutterReports.Folder)).FullName;
            var game=Path.Combine(games,"2026-12-10_19-15-00_游戏会话_演示_自动卡顿线索.txt");
            var at=new DateTime(2026,12,10,19,24,16,320);
            var data=new System.Text.StringBuilder("WhereError · 游戏会话　最近卡顿 2026-12-10 19:24:16.320　ExampleGame\r\n");
            data.AppendLine("应用帧提交波动　ExampleGame（PID 2048） 前台画面冻结线索。");
            data.AppendLine("帧异常区间　2026-12-10 19:24:16.320 至 2026-12-10 19:24:17.170");
            for(int i=-15;i<=22;i++){
                if(i>0 && i<9)continue;
                var time=i==9?at.AddMilliseconds(850):at.AddMilliseconds(100*i);
                data.AppendLine(time.ToString(StutterReports.Clock)+"  帧提交间隔峰值 "+(i==9?850:16+Math.Abs(i)%3)+" ms");
            }
            File.WriteAllText(game,data.ToString());
            Navigate(3,root);
            CaptureRelease(this,Path.Combine(destination,"WhereError-diagnosis.png"));
            mode.PerformClick();Size=MinimumSize;
            CaptureRelease(this,Path.Combine(destination,"WhereError-diagnosis-dark.png"));
            mode.PerformClick();ClientSize=new Size(UiTheme.Px(this,1120),UiTheme.Px(this,736));
            ReadReport(game,false);
            using(var view=OwnedForms.Single()){
                view.Controls.OfType<TabControl>().Single().SelectedIndex=1;
                CaptureRelease(view,Path.Combine(destination,"WhereError-freeze.png"));
            }
            string machine=null;
            foreach(string day in new[]{"2026-11-28","2026-12-07","2026-12-09","2026-12-10"}){
                machine=Path.Combine(dir,day+"_20-12-04_启动时发现上次异常中断_整机诊断报告_演示.txt");
                string cause=day.EndsWith("07")?"硬件线索：存在 WHEA 硬件记录。":day.EndsWith("28")?"已确认：Windows 报告上次异常中断。具体原因未定。":"已确认：Windows 报告蓝屏，停止码 0x116。\r\n有迹象：上次会话记录过显示驱动超时并恢复。";
                File.WriteAllText(machine,cause+"\r\nCPU 温度（最后可用） 62 °C；GPU 温度（最后可用） 71 °C");
            }
            ReadReport(machine,false);
            using(var view=OwnedForms.Single()){
                var tabs=view.Controls.OfType<TabControl>().Single();
                tabs.SelectedTab=tabs.TabPages.Cast<TabPage>().Single(t=>t.Text=="重启对比");
                view.Width=1160;
                CaptureRelease(view,Path.Combine(destination,"WhereError-reboot-comparison.png"));
            }
            Navigate(5,isolatedRoot==Recorder.DefaultRoot?null:root);
            var archive=archivePage.Controls.OfType<RoundedPanel>().Single().Controls.OfType<ArchiveList>().Single();
            var search=(TextBox)archivePage.Controls.Find("archiveSearch",true).Single();
            if(!search.Visible || search.Width<100)throw new Exception("archive search clipped");
            search.Text="ExampleGame";
            if(archive.SelectedPath!=game)throw new Exception("archive search");
            search.Clear();archive.Filter("",true);
            if(archive.SelectedPath==null)throw new Exception("similar incident grouping");
            archive.Filter("2026",false);
            var toggle=typeof(ArchiveList).GetMethod("Toggle",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
            int full=archive.Items.Count;
            toggle.Invoke(archive,new object[]{0});
            if(archive.Items.Count>=full)throw new Exception("archive collapse");
            toggle.Invoke(archive,new object[]{0});
            if(archive.Items.Count!=full)throw new Exception("archive expansion");
            archive.Filter("2026",false);
            Console.WriteLine("PASS archive search and similar incident grouping");
            CaptureRelease(this,Path.Combine(destination,"WhereError-history.png"));
            Navigate(0);
        }finally{if(isolatedRoot==null)Directory.Delete(root,true);}
    }
    internal void OpenSensorTest(){Navigate(2);}
    internal void CheckOverview(){
        var root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE-overview-"+Guid.NewGuid())).FullName;
        try{
            string marker=Path.Combine(root,"setup-complete");
            if(App.SetupCurrent(marker))throw new Exception("missing installation");
            File.WriteAllText(marker,"2");
            if(App.SetupCurrent(marker))throw new Exception("v2.1 upgrade skipped");
            File.WriteAllText(marker,"3");
            if(App.SetupCurrent(marker))throw new Exception("v2.2 upgrade skipped");
            File.WriteAllText(marker,"4");
            if(App.SetupCurrent(marker))throw new Exception("phase one upgrade skipped");
            File.WriteAllText(marker,"5");
            if(App.SetupCurrent(marker))throw new Exception("v2.3 upgrade skipped");
            File.WriteAllText(marker,"6");
            if(App.SetupCurrent(marker))throw new Exception("manual monitoring upgrade skipped");
            File.WriteAllText(marker,"7");
            if(App.SetupCurrent(marker))throw new Exception("auto monitoring upgrade skipped");
            File.WriteAllText(marker,"8");
            if(App.SetupCurrent(marker))throw new Exception("v2.4 upgrade skipped");
            File.WriteAllText(marker,"9");
            if(App.SetupCurrent(marker))throw new Exception("v2.5 upgrade skipped");
            File.WriteAllText(marker,"10");
            if(App.SetupCurrent(marker))throw new Exception("phase one upgrade skipped");
            File.WriteAllText(marker,"11");
            if(App.SetupCurrent(marker))throw new Exception("upgrade skipped from revision 11");
            File.WriteAllText(marker,"12");
            if(App.SetupCurrent(marker))throw new Exception("upgrade skipped from revision 12");
            File.WriteAllText(marker,"13");
            if(App.SetupCurrent(marker))throw new Exception("upgrade skipped from revision 13");
            File.WriteAllText(marker,"14");
            if(App.SetupCurrent(marker))throw new Exception("upgrade skipped from revision 14");
            File.WriteAllText(marker,"15");
            if(App.SetupCurrent(marker))throw new Exception("upgrade skipped from revision 15");
            File.WriteAllText(marker,"16");
            if(App.SetupCurrent(marker))throw new Exception("upgrade skipped from revision 16");
            File.WriteAllText(marker,"17");
            if(App.SetupCurrent(marker))throw new Exception("upgrade skipped from revision 17");
            File.WriteAllText(marker,"18");
            if(App.SetupCurrent(marker))throw new Exception("upgrade skipped from revision 18");
            File.WriteAllText(marker,"19");
            if(App.SetupCurrent(marker))throw new Exception("upgrade skipped from revision 19");
            File.WriteAllText(marker,"20");
            if(App.SetupCurrent(marker))throw new Exception("upgrade skipped from revision 20");
            File.WriteAllText(marker,"21");
            if(App.SetupCurrent(marker))throw new Exception("upgrade skipped from revision 21");
            File.WriteAllText(marker,"22");
            if(App.SetupCurrent(marker))throw new Exception("upgrade skipped from revision 22");
            File.WriteAllText(marker,"23");
            if(App.SetupCurrent(marker))throw new Exception("upgrade skipped from revision 23");
            File.WriteAllText(marker,"24");
            if(App.SetupCurrent(marker))throw new Exception("upgrade skipped from revision 24");
            File.WriteAllText(marker,"25");
            if(App.SetupCurrent(marker))throw new Exception("upgrade skipped from revision 25");
            File.WriteAllText(marker,"26");
            if(App.SetupCurrent(marker))throw new Exception("upgrade skipped from revision 26");
            File.WriteAllText(marker,"27");
            if(App.SetupCurrent(marker))throw new Exception("upgrade skipped from revision 27");
            File.WriteAllText(marker,"28");
            if(!App.SetupCurrent(marker))throw new Exception("v3.7 reinstall loop");
            Console.WriteLine("PASS v3.7 release marker distinguishes v3.6");
            long end=DateTime.UtcNow.Ticks;
            var file=Path.Combine(root,"01.log");
            Func<int,int,string> line=(seconds,temp)=>Recorder.Encode(new Sample{utc=end-seconds*TimeSpan.TicksPerSecond,
                metrics=new Dictionary<string,double>{{"CPU temperature C",temp}}})+"\n";
            File.WriteAllText(file,line(301,95)+line(42,67)+line(41,72));
            var samples=ReadTrend(root,end-TimeSpan.TicksPerMinute*5,end,null,0);
            long offset=new FileInfo(file).Length;
            File.AppendAllText(file,line(20,52));
            File.WriteAllText(Path.Combine(root,"02.log"),line(1,59));
            var more=ReadTrend(root,end-TimeSpan.TicksPerSecond*41,end,file,offset);
            samples.AddRange(more);
            var series=Buckets(samples,end,30,p=>p.Cpu);
            if(samples.Count!=4 || more.Count!=2 || series[25]!=72 || !double.IsNaN(series[28]) || series[29]!=59 ||
               !Buckets(samples,end+TimeSpan.TicksPerMinute*5,30,p=>p.Cpu).All(double.IsNaN))
                throw new Exception("trend window, gap or rotation");
            if(FrameLabel("采集丢失")!="帧采集丢失" || FrameLabel("有效帧不足或前台未确认")!="有效帧不足")
                throw new Exception("missing frame data");
            File.WriteAllText(Path.Combine(root,"report.txt"),"Windows 蓝屏停止码 0x116。");
            if(Evidence(Path.Combine(root,"report.txt"),"整机中断")!="停止码 0x116")throw new Exception("incident evidence");
            SetRowCount(5);
            for(int n=1;n<5;n++)if(rows[n].Top<=rows[n-1].Top)throw new Exception("row order");
            if(cpuCard.Height<UiTheme.Px(this,130) || latestIncident.Height<UiTheme.Px(this,60))throw new Exception("clipped cards");
            Console.WriteLine("PASS overview peaks, missing samples, file rotation, frame loss, incident order and cards");
        }finally{Directory.Delete(root,true);}
    }
    internal void CheckTools(){
        foreach(int index in new[]{0,1,3,4,0}){
            OpenTools(index);
            if(!tabs.Visible || tabs.TabCount!=5 || tabs.SelectedIndex!=index || tabs.SelectedTab.Controls.Count<2)
                throw new Exception("missing embedded tool");
        }
        foreach(int page in new[]{2,3,4,5,1,0}){
            navigation[page].PerformClick();
            if(currentPage!=page || !navigation[page].Active || navigation.Count(n=>n.Active)!=1 ||
                stage.Controls.Cast<Control>().Count(c=>c.Visible)!=1 || OwnedForms.Length!=0)
                throw new Exception("navigation failed "+page);
        }
        var original=Size;
        Size=MinimumSize;
        var riskAction=Controls.Find("openRisk",true).Single();
        riskAction.Text="风险趋势 · 99";Application.DoEvents();
        if(riskAction.Right>riskAction.Parent.ClientSize.Width || riskAction.Left<homeScope.Right)throw new Exception("home risk action clipped");
        var importButton=Controls.Find("importIssue",true).Single();
        if(!importButton.Visible || importButton.Right>importButton.Parent.ClientSize.Width ||
            importButton.Bottom>importButton.Parent.ClientSize.Height || importButton.Left<homeScope.Right)
            throw new Exception("home import action clipped");
        if(Math.Abs(rail.Width-UiTheme.Px(this,204))>2 || Math.Abs(header.Height-UiTheme.Px(this,58))>2 ||
           stageSub.Right>action.Left || mode.Parent.Top<navigation[5].Bottom ||
           report.Parent.Bottom>homePage.ClientRectangle.Height || recentList.Height<UiTheme.Px(this,64))
            throw new Exception("minimum shell layout");
        Size=original;
        using(var surface=new Bitmap(120,68)){
            foreach(var graphic in new UiGraphic[]{new RingGauge{Fraction=.6},new SlimProgressBar{Fraction=.3},
                new SparklineBox{Samples=new[]{4d,1d,2d,double.NaN,7d,3d}},new SparklineBox{Bars=true,Samples=new[]{0d,5d}}}){
                using(graphic){graphic.Size=surface.Size;graphic.DrawToBitmap(surface,new Rectangle(Point.Empty,surface.Size));}
            }
        }
        Console.WriteLine("PASS minimum layout and graphics at scale "+UiTheme.Scale(this));
        SetAttention(3);
        mode.PerformClick();
        if(!Theme.Dark || navigation[1].Count!=3 || stage.BackColor!=Theme.CanvasBg)throw new Exception("theme switch");
        BindHome(new[]{new ProblemCard{time="2026-12-30 21:05:00",badge="软件",title="3 次 · 确认后复发 · "+new string('长',120),note="先试　"+new string('测',120),key="test"}});
        using(var image=new Bitmap(rows[0].Width,rows[0].Height))rows[0].DrawToBitmap(image,rows[0].ClientRectangle);
        if(!rows[0].AccessibleName.Contains("先试") || !rows[0].AccessibleName.Contains("确认后复发"))
            throw new Exception("home card accessible content");
        Console.WriteLine("PASS home import at minimum size and long Chinese recurrence in dark mode");
        mode.PerformClick();SetAttention(0);
        Console.WriteLine("PASS embedded diagnostics, navigation, attention badge and theme switch");
    }
    internal void CheckSceneTab(string summary){
        string path=Path.Combine(Path.GetTempPath(),"2026-12-08_18-05-00_整机诊断报告_"+Guid.NewGuid()+".txt");
        try{
            File.WriteAllText(path,summary+"\r\n\r\n最后一段采样");
            ReadReport(path,false);
            using(var view=OwnedForms.Single()){
                var tab=view.Controls.OfType<TabControl>().Single().SelectedTab;
                if(tab.Text!="重启前现场" || !tab.Controls.OfType<ReportPane>().Single().Text.Contains("DemoGame"))throw new Exception("scene tab not visible");
            }
            Console.WriteLine("PASS machine report opens directly on the saved game scene");
        }finally{File.Delete(path);}
    }
    internal void CheckEpisodeSelection(){
        string root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE-view-"+Guid.NewGuid())).FullName;
        try{
            var at=new DateTime(2018,7,7,20,0,0,DateTimeKind.Local).ToUniversalTime();
            var rec=new StutterReports(root);
            for(int i=0;i<2;i++){
                var tick=at.AddSeconds(30*i);
                rec.Observe(tick.AddSeconds(1),new NetRound[0],new TrafficWindow{framePid=90,frameProcessStart=at.AddMinutes(-5).Ticks,
                    frameUtc=tick.Ticks,frameEndUtc=tick.AddMilliseconds(i==0?850:620).Ticks,frameEvidence="Demo（PID 90） 前台画面冻结"});
            }
            var path=ReportFiles.Reports(root).Single();
            ReadReport(path,false,1);
            using(var view=OwnedForms.Single()){
                var selector=view.Controls.OfType<ComboBox>().Single();
                var tabs=view.Controls.OfType<TabControl>().Single();
                var diagnosis=tabs.TabPages[0].Controls.OfType<DiagnosisView>().Single();
                var text=tabs.TabPages[2].Controls.OfType<TextBox>().Single();
                if(!selector.Text.Contains("850 ms") || text.Text.Contains("620 ms") || ((FaultChart.Plot)diagnosis.Chart.Tag).marker!=at.ToLocalTime())
                    throw new Exception("first episode mismatch");
                selector.SelectedIndex=0;
                if(!text.Text.Contains("620 ms") || text.Text.Contains("850 ms") || ((FaultChart.Plot)diagnosis.Chart.Tag).marker!=at.AddSeconds(30).ToLocalTime())
                    throw new Exception("second episode mismatch");
                tabs.SelectedIndex=1;selector.SelectedIndex=1;
                if(((FaultChart.Plot)tabs.TabPages[1].Tag).marker!=at.ToLocalTime())throw new Exception("chart tab mismatch");
                Console.WriteLine("PASS episode selector, diagnostic view, detailed text and chart switch together");
            }
            var service=new RunReports(root,at.AddHours(-1));service.Initialize();
            for(int i=0;i<2;i++)service.Add(new Fact{time=at.AddSeconds(i),id=1000,provider="Application Error",record=i+1,
                fields=new Dictionary<string,string>{{"AppName","GameFixture.exe"},{"AppVersion","1.2"},{"ModuleName","core.dll"},{"ExceptionCode","c0000005"}}},new List<Fact>());
            ReadReport(ReportFiles.Reports(root).Single(ApplicationIncident.FileKind),false);
            using(var view=OwnedForms.Single()){
                var tabs=view.Controls.OfType<TabControl>().Single();
                var box=tabs.SelectedTab.Controls.OfType<ReportPane>().Single();
                var list=tabs.SelectedTab.Controls.OfType<Panel>().Single().Controls.OfType<ListBox>().Single();
                var wait=Stopwatch.StartNew();
                while(list.Items.Count<2 && wait.ElapsedMilliseconds<3000){Application.DoEvents();Thread.Sleep(10);}
                if(!box.Text.Contains("2/2") || list.Items.Count!=2)throw new Exception("recurring crash tab "+box.Text);
                list.SelectedIndex=1;
                typeof(ListBox).GetMethod("OnDoubleClick",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Invoke(list,new object[]{EventArgs.Empty});
                if(view.Controls.OfType<ComboBox>().Single().SelectedIndex!=1)throw new Exception("crash time navigation");
                Console.WriteLine("PASS recurring crash view opens the matching timestamp");
            }
        }finally{Directory.Delete(root,true);}
    }
    internal void CheckReportSelection(){
        var file=Path.GetTempFileName();
        try{
            File.WriteAllText(file,"当前报告测试内容");
            ReadReport(file,true);
            using(var view=OwnedForms.Single()){
                var pages=view.Controls.OfType<TabControl>().Single();
                var box=pages.TabPages[1].Controls.OfType<TextBox>().Single();
                var reader=(RichTextBox)pages.SelectedTab.Controls.Find("formattedReport",true).Single();
                if(box.SelectionLength!=0 || reader.SelectionLength!=0 || reader.Text!=box.Text || !reader.ReadOnly || reader.DetectUrls)
                    throw new Exception("live report should be read-only, unselected, and match original");
            }
        }finally{File.Delete(file);}
    }
    internal void SaveCurvePreview(string destination,string diagnosis,string package){
        var dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WhereError-demo-"+Guid.NewGuid())).FullName;
        try{
            var at=new DateTime(2026,12,6,10,0,0);
            var data=new System.Text.StringBuilder();
            data.AppendLine("WhereError · 自动卡顿线索　2026-12-06 10:00:00");
            data.AppendLine("2026-12-06 10:00:00　网络探测波动　两个公网目标连续两轮同时恶化。最近一轮 176 ms / 179 ms，网关 3 ms。");
            data.AppendLine("本次判断　"+ReportBrief.Network(Enumerable.Range(0,6).Select(i=>new NetRound{comparable=true,gateway=3,first=i<4?29:176,second=i<4?32:179}).ToArray(),null));
            for(int t=-120;t<=120;t+=5){
                int delay=28+(int)(5*Math.Sin(t))+ (int)(160*Math.Exp(-Math.Pow((t+4)/13.0,2)));
                data.AppendLine(at.AddSeconds(t).ToString("yyyy-MM-dd HH:mm:ss")+"  网关 3 ms / 公网 A "+delay+" ms / B "+(delay+3)+" ms");
            }
            var path=Path.Combine(dir,"2026-12-06_10-00-00_自动卡顿线索.txt");
            File.WriteAllText(path,data.ToString());
            ReadReport(path,false);
            using(var view=OwnedForms.Single()){
                if(diagnosis!=null){
                    using(var image=new Bitmap(view.Width,view.Height)){view.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));image.Save(diagnosis,System.Drawing.Imaging.ImageFormat.Png);}
                    view.BeginInvoke(new Action(()=>{
                        var preview=Application.OpenForms.Cast<Form>().Single(f=>f.Text=="预览故障包");
                        try{
                            preview.Controls.OfType<TabControl>().Single().SelectedIndex=1;preview.Update();
                            using(var image=new Bitmap(preview.Width,preview.Height)){preview.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));image.Save(package,System.Drawing.Imaging.ImageFormat.Png);}
                        }finally{preview.Close();}
                    }));
                    FaultPackage.Preview(view,path,data.ToString(),FaultChart.Parse(path,data.ToString()),"公网 A 延迟 (ms)");
                }
                CaptureRelease(view,Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination)),"WhereError-report-dialog.png"));
                var reportTabs=view.Controls.OfType<TabControl>().Single();
                reportTabs.SelectedIndex=1;view.Update();
                var chart=reportTabs.SelectedTab.Controls.OfType<UiGraphic>().Single(c=>!(c is PillLabel));
                var move=chart.GetType().GetMethod("OnMouseMove",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
                move.Invoke(chart,new object[]{new MouseEventArgs(MouseButtons.None,0,chart.Width/2,chart.Height/2,0)});
                CaptureRelease(view,Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination)),"WhereError-hover.png"));
                var selector=reportTabs.SelectedTab.Controls.OfType<ComboBox>().Single();
                selector.SelectedIndex=1;selector.SelectedIndex=0;view.Update();
                using(var bitmap=new Bitmap(view.ClientRectangle.Width,view.ClientRectangle.Height)){
                    // Render the client controls directly to exclude the desktop.
                    foreach(Control c in view.Controls)c.DrawToBitmap(bitmap,c.Bounds);
                    bitmap.Save(destination,System.Drawing.Imaging.ImageFormat.Png);
                }
            }
        }finally{Directory.Delete(dir,true);}
    }
    internal void Release25(string output,string root){
        refresh.Stop();Directory.CreateDirectory(output);
        ClientSize=new Size(1260,686);running=true;lastReading=DateTime.UtcNow;
        status.Text="正在后台记录";action.Text="暂停记录";action.Glyph=UiIcon.Pause;startup.Text="开机自启 · 已开启";
        var at=new DateTime(2026,12,10,19,24,16,DateTimeKind.Local);
        var utc=at.ToUniversalTime();var start=utc.AddMinutes(-12);
        var demo=new StutterReports(root);
        var p=new PagingEvidence{total=12288,available=218,input=6810,output=340,reads=312,seconds=4,
            faults=326,latency=98,queue=3.2,commit=88,gameRead=14,background=1.2};
        for(int i=2;i>=0;i--){
            var tick=utc.AddSeconds(-15*i);
            demo.Observe(tick.AddSeconds(4),new NetRound[0],new TrafficWindow{framePid=2048,frameProcessStart=start.Ticks,
                frameUtc=tick.Ticks,frameEndUtc=tick.AddMilliseconds(350).Ticks,scene=new FrameScene{mode=Tracking.Game},
                frameEvidence="ExampleGame（PID 2048） "+ProcessTraffic.Short+"。帧提交间隔中位数 16 ms，出现 1 次长帧，最长 350 ms。",
                paging=p.Explain(new[]{new ProcessComparison.Window{paging=p,slow=true}}),comparison="仅有单个可比窗口，等待同一模式下的平稳样本。"});
        }
        Navigate(3,root);SetAttention(0);sampleState.Text="常规采样 5 秒 · 20:10:00";
        Application.DoEvents();CaptureRelease(this,Path.Combine(output,"short.png"));
        var pivot=at.Date.AddDays(-3).AddHours(18);
        using(var log=new StreamWriter(Path.Combine(root,"games.tsv"))){
            for(int d=0;d<8;d++){
                var first=pivot.AddDays(d-4).AddHours(2).ToUniversalTime();
                int spikes=new[]{4,6,3,3,1,0,1,2}[d];
                for(int j=0;j<100;j++){
                    bool brief=j>=90 && j<90+(d<4?5:1);
                    log.WriteLine(string.Join("\t",first.AddSeconds(j*15+4).Ticks,first.Ticks,"ExampleGame",j<spikes?1:0,0,4000,
                        brief?350:j<spikes?850-d*70:22,j<spikes?1:0,Tracking.Game,first.Ticks,brief?1:0));
                }
            }
        }
        Tracking.Repair("ExampleGame",pivot.AddDays(-5),"调整纹理质量","仍然存在");
        Tracking.Repair("ExampleGame",pivot,"关闭浏览器","暂时改善");
        ClientSize=new Size(1380,860);OpenTools(4);sampleState.Text="常规采样 5 秒 · 20:10:00";Application.DoEvents();
        CaptureRelease(this,Path.Combine(output,"repairs.png"));
        var recovery=utc.AddMinutes(15);
        var dir=Directory.CreateDirectory(Path.Combine(root,"sessions",Recorder.BootKey(start))).FullName;
        var points=new List<Sample>();
        for(int i=-20;i<=20;i++){
            var time=recovery.AddSeconds(i);
            var scene=i==-4 || i==8?new FrameScene{app="ExampleGame",gameStart=start.Ticks,from=time.AddSeconds(-4).Ticks,
                to=time.Ticks,state="已采样，未发现帧异常",foregroundAt=time.Ticks}:null;
            points.Add(new Sample{utc=time.Ticks,scene=scene,metrics=new Dictionary<string,double>{{"CPU temperature C",58},{"GPU 0 temperature C",66}}});
        }
        File.WriteAllLines(Path.Combine(dir,points[0].utc+"-demo.log"),points.Select(Recorder.Encode));
        ClientSize=new Size(1170,808);OpenTools(1);sampleState.Text="常规采样 5 秒 · 20:10:00";
        var toolbar=tabs.SelectedTab.Controls.OfType<FlowLayoutPanel>().Single();
        toolbar.Controls.OfType<ComboBox>().First().SelectedItem="黑屏后恢复";
        toolbar.Controls.OfType<DateTimePicker>().Single().Value=recovery.ToLocalTime();
        toolbar.Controls.OfType<TextBox>().Single().Text="ExampleGame.exe";
        var box=tabs.SelectedTab.Controls.OfType<RoundedPanel>().Single().Controls.OfType<ReportPane>().Single();
        var display=new Fact{provider="Display",id=4101,time=recovery};
        box.Text=SymptomReport.Analyze("黑屏后恢复",recovery.ToLocalTime(),root,"ExampleGame.exe",Health.Describe(display));
        box.Select(0,0);Application.DoEvents();CaptureRelease(this,Path.Combine(output,"display.png"));
        var stop=recovery.AddSeconds(42);var boot=stop.AddMinutes(2);
        var facts=new List<Fact>{display,new Fact{time=stop.AddSeconds(-16),id=153,provider="disk"},
            new Fact{time=stop.AddSeconds(-9),id=129,provider="stornvme"},new Fact{time=stop.AddSeconds(-6),id=1002,provider="Application Hang"}};
        var path=Path.Combine(root,"reports",RunReports.FileStamp(boot)+"_启动时发现上次异常中断_整机诊断报告_演示.txt");
        File.WriteAllText(path,Analysis.Report(new List<Fact>{new Fact{time=boot,id=6008,provider="EventLog",interruption=stop},
            new Fact{time=boot,id=41,provider="Microsoft-Windows-Kernel-Power"}},facts,points,0,boot,start));
        ReadReport(path,false);
        using(var view=OwnedForms.Single()){
            view.ClientSize=new Size(1030,632);Application.DoEvents();view.Refresh();Thread.Sleep(200);Application.DoEvents();
            CaptureRelease(view,Path.Combine(output,"timeline.png"));
        }
    }
    internal void Release23(string output,string root,bool v24=false){
        refresh.Stop();Directory.CreateDirectory(output);
        var at=new DateTime(2026,12,10,19,24,16,DateTimeKind.Local);
        var start=at.AddMinutes(-12).ToUniversalTime();
        var session=Directory.CreateDirectory(Path.Combine(root,"sessions",Recorder.BootKey(Recorder.Boot()))).FullName;
        var first=at.AddSeconds(-122).ToUniversalTime();
        using(var journal=new StreamWriter(Path.Combine(session,first.Ticks+"-demo.log"))){
            for(int i=0;i<11;i++){
                var time=first.AddSeconds(i*30);
                var scene=new FrameScene{from=time.Ticks,to=time.AddSeconds(4).Ticks,pauseFrom=time.AddSeconds(4).Ticks,
                    pauseUntil=time.AddSeconds(30).Ticks,state=i>=4 && i<=6?"已采样，发现帧异常":"已采样，未发现帧异常"};
                scene.gameStart=start.Ticks;scene.app="ExampleGame";
                Tracking.Record(root,scene);
                journal.WriteLine(Recorder.Encode(new Sample{utc=scene.to,scene=scene,metrics=new Dictionary<string,double>()}));
            }
        }
        var recorder=new StutterReports(root);
        var windows=new List<ProcessComparison.Window>();
        for(int i=0;i<4;i++)windows.Add(new ProcessComparison.Window{paging=new PagingEvidence{
            available=2260,total=12288,reads=2,input=8,seconds=4,faults=4}});
        foreach(int ms in new[]{850,620,740}){
            var time=at.AddSeconds((windows.Count-4)*30);
            var evidence=new System.Text.StringBuilder("ExampleGame（PID 2048） 前台画面冻结，帧提交暂停 "+ms+" ms 后恢复。");
            for(int j=-15;j<=22;j++){
                if(j>0 && j*100<ms)continue;
                bool gap=j==(ms+99)/100;
                evidence.Append("\r\n"+time.AddMilliseconds(gap?ms:j*100).ToString(StutterReports.Clock)+
                    "  帧提交间隔峰值 "+(gap?ms:16+Math.Abs(j*7)%5)+" ms");
            }
            var sample=new PagingEvidence{available=ms==850?2100:172,total=12288,commit=83,seconds=4,
                faults=ms==850?6:400,input=ms==850?12:17000,output=256,reads=ms==850?3:486,latency=ms==850?1:126,queue=3.2,gameRead=ms==850?1:18};
            windows.Add(new ProcessComparison.Window{slow=true,paging=sample});
            var utc=time.ToUniversalTime();
            recorder.Observe(utc.AddSeconds(1),new NetRound[0],new TrafficWindow{framePid=2048,frameProcessStart=start.Ticks,
                frameUtc=utc.Ticks,frameEndUtc=utc.AddMilliseconds(ms).Ticks,frameEvidence=evidence.ToString(),paging=sample.Explain(windows),
                comparison="本次已记录游戏进程和同期采样。"});
        }
        recorder.Observe(at.AddMinutes(5).ToUniversalTime(),new NetRound[0],null);
        var file=ReportFiles.Reports(root).Single();
        var reports=new RunReports(root,start);reports.Initialize();
        for(int i=0;i<4;i++){
            bool hang=i==1;
            reports.Add(new Fact{provider=hang?"Application Hang":"Application Error",id=hang?1002:1000,record=300+i,
                time=at.AddMinutes(23+i*8).ToUniversalTime(),fields=new Dictionary<string,string>{{"AppName","ExampleGame.exe"},
                {"ModuleName",i==2?"renderer.dll":"engine.dll"},{"AppVersion","1.8.2"},{"ExceptionCode","c0000005"}}},new List<Fact>());
        }
        ClientSize=new Size(1240,828);running=true;lastReading=DateTime.UtcNow;
        status.Text="正在后台记录";action.Text="暂停记录";startup.Text="开机自启 · 已开启";
        Navigate(3,root);SetAttention(0);sampleState.Text="常规采样 5 秒 · 19:35:02";
        var chooser=archivePage.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<ComboBox>().Last();
        if(v24){
            chooser.SelectedIndex=0;Application.DoEvents();
            CaptureRelease(this,Path.Combine(output,"bottleneck.png"));
            return;
        }
        chooser.SelectedIndex=2;Application.DoEvents();
        CaptureRelease(this,Path.Combine(output,"episodes.png"));
        ReadReport(file,false,1);
        using(var dialog=OwnedForms.Single()){
            dialog.ClientSize=new Size(1170,825);Application.DoEvents();
            CaptureRelease(dialog,Path.Combine(output,"paging.png"));
        }
        OpenTools(1);sampleState.Text="常规采样 5 秒 · 19:35:02";
        var bar=tabs.SelectedTab.Controls.OfType<FlowLayoutPanel>().Single();
        bar.Controls.OfType<DateTimePicker>().Single().Value=at.AddSeconds(30);
        bar.Controls.OfType<TextBox>().Single().Text="ExampleGame.exe";
        var box=tabs.SelectedTab.Controls.OfType<RoundedPanel>().Single().Controls.OfType<ReportPane>().Single();
        box.Text=SymptomReport.Analyze("游戏卡顿",at.AddSeconds(30),root,"ExampleGame.exe","该时段没有匹配的系统变更或异常记录。");
        box.Select(0,0);Application.DoEvents();
        CaptureRelease(this,Path.Combine(output,"symptoms.png"));
        ReadReport(ReportFiles.Reports(root).Single(p=>p.Contains("_软件崩溃_")),false);
        using(var dialog=OwnedForms.Single()){
            var tab=dialog.Controls.OfType<TabControl>().Single().SelectedTab;
            var watch=Stopwatch.StartNew();
            while(!tab.Controls.OfType<ReportPane>().Single().Text.Contains("2/3") && watch.ElapsedMilliseconds<5000){
                Application.DoEvents();Thread.Sleep(10);
            }
            if(!tab.Controls.OfType<ReportPane>().Single().Text.Contains("2/3"))throw new Exception("Missing crash history");
            dialog.ClientSize=new Size(1040,666);Application.DoEvents();
            CaptureRelease(dialog,Path.Combine(output,"crashes.png"));
        }
    }
    internal void Release22(string output,string root,bool v24=false){
        refresh.Stop();
        File.WriteAllText(Path.Combine(root,Health.FileName),
            "检查于 2026-12-10 21:12:00\r\n内存趋势　近期未见持续大幅增长\r\n系统盘　C:\\ 可用 128.6 GiB\r\n存储状态　示例 SSD · Windows 报告健康\r\n"+
            "设备管理器　未发现已启用设备的错误代码\r\n关注　近 24 小时 2 次，最近 2026-12-10 20:38:22　显卡驱动恢复　Display #4101\r\n驱动快照　128 项，版本变化见系统时间线");
        File.WriteAllText(NetworkPath,"演示数据");
        var pivot=new DateTime(2026,12,7,18,0,0,DateTimeKind.Local);
        using(var log=new StreamWriter(Path.Combine(root,"games.tsv"))){
            for(int day=0;day<8;day++){
                var start=pivot.AddDays(day-4).AddHours(2).ToUniversalTime();
                int spikes=new[]{4,6,3,3,1,0,1,2}[day];
                for(int i=0;i<100;i++)log.WriteLine(start.AddSeconds(i*30).Ticks+"\t"+start.Ticks+"\tExampleGame\t"+(i<spikes?1:0)+"\t0"+
                    (v24?"\t4000\t"+(i<spikes?850-day*70:22)+"\t"+(i<spikes?1:0):""));
            }
        }
        File.WriteAllText(Path.Combine(root,"repairs.tsv"),"ExampleGame\t"+pivot.AddDays(4).Ticks+"\t待验证");
        OpenTools(0);
        {
            var view=this;
            action.Text="暂停记录";action.Glyph=UiIcon.Pause;startup.Enabled=true;startup.Text="开机自启 · 已开启";
            running=true;lastReading=DateTime.UtcNow;
            lastFrameState="已采样，未发现帧异常 · 2026-12-10 21:11:56";
            SetReadings(new Dictionary<string,double>{{"CPU temperature C",57},{"GPU 0 temperature C",49},{"Memory load %",48},{"Memory commit %",37}});
            RefreshShell();
            tabs.SelectedTab.Controls.OfType<HealthSheet>().Single().ShowData(CheckHealth());
            view.ClientSize=new Size(UiTheme.Px(this,1160),UiTheme.Px(this,840));
            if(!v24)CaptureRelease(view,Path.Combine(output,"WhereError-health.png"));
            tabs.SelectedIndex=4;
            var tools=tabs.SelectedTab.Controls.OfType<FlowLayoutPanel>().Single();
            var time=tools.Controls.OfType<DateTimePicker>().Single();
            var state=tools.Controls.OfType<ComboBox>().Last();
            if(tools.Controls.OfType<ComboBox>().First().Text!="ExampleGame")throw new InvalidDataException("演示游戏未加载");

            if(!v24)CaptureRelease(view,Path.Combine(output,"WhereError-games.png"));
            time.Value=pivot;state.SelectedItem="暂时改善";
            tools.Controls.OfType<Button>().First().PerformClick();
            CaptureRelease(view,Path.Combine(output,v24?"repair.png":"WhereError-repair.png"));
        }
        SaveDemoPreview(Path.Combine(root,"example.png"));
        healthSummary.Set("1 项需关注 · 显卡驱动恢复","近 24 小时发生 2 次 Display #4101");
        latestIncident.Set("最近异常 · 游戏会话卡顿","ExampleGame · 2026-12-10 20:38:22");
        cpuCard.Set("57","正常",false,"5 分钟峰值 64 °C","负载 32%",new double[]{42,46,44,51,56,55,64,59,57},.57);
        gpuCard.Set("49","正常",false,"5 分钟峰值 58 °C","无热限制",new double[]{32,39,37,43,41,48,58,47,49},.49);
        countCard.Set("128","活跃",false,"帧探测已采样","网络已更新",new double[]{70,84,100,91,120,112,128},.94);
        SetRowCount(5);int number=0;
        var notes=new[]{"最长帧间隔 850 ms","公网探测连续两轮恶化","Application Error 1000","停止码 0x116","Application Hang 1002"};
        foreach(string line in new[]{"2026-12-10 20:38:22　游戏会话卡顿 · ExampleGame","2026-12-10 19:52:18　网络波动 · 当日汇总","2026-12-09 21:16:07　软件崩溃 · ExampleGame.exe · 当日汇总","2026-12-08 20:04:02　启动时发现整机异常中断","2026-12-06 19:18:32　软件无响应 · DemoPlayer.exe"}){
            var cols=line.Split('　');rows[number].Bind(cols[0],cols[1],notes[number],null);number++;
        }
        incidents.Items.Clear();incidents.Items.Add("2026-12-09 21:16:07　软件崩溃  ExampleGame.exe  · 当日汇总");incidents.SelectedIndex=0;

        ClientSize=new Size(UiTheme.Px(this,1120),UiTheme.Px(this,736));
        if(v24){
            var now=DateTime.UtcNow;
            trend.Clear();
            for(int i=11;i>=0;i--){
                long stamp=now.AddSeconds(-15*i).Ticks;
                latestScene=new FrameScene{to=stamp,app="League of Legends",candidatePid=11,candidateStart=1,
                    from=stamp-4*TimeSpan.TicksPerSecond,state=i==5?ProcessTraffic.Short:i==10?"有效帧不足":"已采样，未发现帧异常"};
                new AutoMonitor().Update(latestScene);
                trend.Add(new PointSample{At=stamp,Frame=stamp,Scene=latestScene,FrameState=latestScene.state});
            }
            frameCheckedAt=latestScene.to;lastFrameState=latestScene.state;
            countCard.Set("128",latestScene.automatic,false,FrameLabel(lastFrameState),"网络已更新",new double[]{70,84,100,91,120,112,128},.94);
            sampleState.Text="正在后台记录 · "+now.ToLocalTime().ToString("HH:mm:ss");
            CaptureRelease(this,Path.Combine(output,"automatic.png"));
            BeginInvoke(new Action(()=>{
                var view=OwnedForms.Single(o=>o.Text=="采样覆盖与记录自检");
                view.ClientSize=new Size(860,754);
                view.BeginInvoke(new Action(()=>{CaptureRelease(view,Path.Combine(output,"coverage.png"));view.Close();}));
            }));
            ShowCoverage();return;
        }
        CaptureRelease(this,Path.Combine(output,"WhereError-home.png"));
        mode.PerformClick();Size=MinimumSize;
        CaptureRelease(this,Path.Combine(output,"WhereError-home-dark.png"));
        Navigate(2);
        CaptureRelease(this,Path.Combine(output,"WhereError-sensors-dark.png"));
        mode.PerformClick();ClientSize=new Size(UiTheme.Px(this,1120),UiTheme.Px(this,736));
        CaptureRelease(this,Path.Combine(output,"WhereError-sensors.png"));
        SaveReleasePreviews(output,root);
        SaveCurvePreview(Path.Combine(output,"WhereError-chart.png"),null,null);
    }
    internal void SaveDemoPreview(string destination){
        refresh.Stop();Navigate(0);running=true;lastReading=DateTime.UtcNow;detail.Visible=false;
        status.Text="正在后台记录";status.ForeColor=Theme.SidebarTextActive;
        healthSummary.Set("1 项需关注 · 显卡驱动恢复","近 24 小时 2 次");SetAttention(1);
        action.Glyph=UiIcon.Pause;
        detail.Text="监控自检　日志已写入　CPU 温度可用　GPU 温度可用　自启已开启";
        latestIncident.Enabled=true;latestIncident.Set("最近异常 · 自动卡顿线索","2026-12-06 10:00:00");
        action.Text="暂停记录";startup.Text="开机自启 · 已开启";startup.Enabled=true;
        var values=new Dictionary<string,double>{
            {"CPU load %",26},{"示例处理器 | /intelcpu/0/temperature/0 | CPU Package Temperature",57},
            {"示例处理器 | /intelcpu/0/clock/0 | Core #1 Clock",4200},
            {"GPU 0 temperature C",49},{"GPU 0 load %",34},{"GPU 0 power W",52},
            {"示例显卡 | /gpu-nvidia/0/clock/0 | GPU Core Clock",1575},
            {"Memory load %",48},{"Memory available GiB",16.6}
        };
        sensors.Text="最近采样　12-06 10:03:00";
        SetReadings(values);currentReport.Enabled=networkReport.Enabled=true;
        incidents.Items.Clear();incidents.Items.Add("12-05_10-24-16_软件崩溃_ExampleGame.exe");incidents.SelectedIndex=0;
        DrawMetrics();SetRowCount(2);int index=0;
        foreach(var entry in new[]{"10:00:00　自动卡顿 · 公网延迟波动","09:41:12　软件无响应 · ExampleGame.exe"}){
            var cols=entry.Split('　');rows[index++].Bind(cols[0],cols[1],"",null);
        }
        incidents.Enabled=report.Enabled=true;RefreshShell();
        using(var image=new Bitmap(Width,Height)){DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));image.Save(destination);}
    }
}
