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
    static void Run(string[] args){
        if(args.Length==2 && args[0]=="release-previews"){
            Application.EnableVisualStyles();
            using(var dashboard=new Dashboard(false)){dashboard.ShowInTaskbar=false;dashboard.Show();dashboard.SaveReleasePreviews(args[1]);}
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
        var frozen=new List<long>{0};
        for(int i=1;i<85;i++)frozen.Add(frozen.Last()+(i==45?850:16)*10000L);
        long begin,end;
        Check(ProcessTraffic.FrameEvidence(frozen,true,out begin,out end)!=null && begin==frozen[44] && end==frozen[45],"single foreground freeze uses actual bracketing frames");
        Check(ProcessTraffic.FrameEvidence(frozen,false,out begin,out end)==null && ProcessTraffic.FrameEvidence(frozen.Take(46).ToList(),true,out begin,out end)==null,"unverified focus and missing recovery cannot confirm a freeze");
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
                Check(page.Controls.OfType<ComboBox>().Single().Items.Count==7,"historical report chart renders on demand");
            }
            using(var window=new Dashboard(false)){
                window.CreateControl();window.ShowInTaskbar=false;window.Opacity=0;window.Show();
                window.CheckReportSelection();
                window.SaveDemoPreview(args[0]);
                if(args.Length>=2)window.SaveCurvePreview(args[1],args.Length==4?args[2]:null,args.Length==4?args[3]:null);
                Check(window.Controls.Count>0,"desktop first-run render");
                var scope=(ComboBox)window.Controls.Find("sensorCategory",true).Single();
                var search=(TextBox)window.Controls.Find("sensorSearch",true).Single();
                var list=(ListView)window.Controls.Find("sensorReadings",true).Single();
                var example=new Dictionary<string,double>{{"CPU load %",20},{key,10}};
                window.SetReadings(example);
                Check(list.Groups.Count==2 && list.Items.Count==2,"all sensors grouped");
                scope.SelectedItem="显卡";search.Text="解码 radeON";
                Check(list.Items.Count==1 && list.Items[0].Name==key,"live category and search intersect");
                example[key]=75;window.SetReadings(example);
                Check(list.Items.Count==1 && list.Items[0].SubItems[1].Text.Contains("75"),"refresh preserves filter and updates value");
                scope.SelectedItem="CPU";Check(list.Items.Count==0,"empty filter result");
                search.Clear();Check(list.Items.Count==1 && list.Items[0].Name=="CPU load %","clearing search keeps chosen category");window.Hide();
            }
        }
    }
    static NetRound[] Rounds(int gw,int a,int b){
        var last=DateTime.UtcNow;
        return Enumerable.Range(0,6).Select(i=>new NetRound{at=last.AddSeconds((i-5)*5),hasRoute=true,comparable=true,gateway=gw,first=a,second=b}).ToArray();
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
        using(var image=new Bitmap(view.ClientSize.Width,view.ClientSize.Height)){
            using(var g=Graphics.FromImage(image)){
                IntPtr dc=g.GetHdc();
                try{if(!PrintWindow(view.Handle,dc,3))throw new IOException("窗口截图失败");}finally{g.ReleaseHdc(dc);}
            }
            image.Save(path,System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    internal void SaveReleasePreviews(string destination){
        refresh.Stop();
        var root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WhereError-preview-"+Guid.NewGuid())).FullName;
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
            File.WriteAllText(game,data.ToString());ReadReport(game,false);
            using(var view=OwnedForms.Single()){
                view.Controls.OfType<TabControl>().Single().SelectedIndex=1;
                view.Width=1160;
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
            BeginInvoke(new Action(()=>{
                var archive=OwnedForms.Single();
                try{archive.Controls.OfType<TreeView>().Single().ExpandAll();CaptureRelease(archive,Path.Combine(destination,"WhereError-history.png"));}
                finally{archive.Close();}
            }));
            ShowArchive(root);
        }finally{Directory.Delete(root,true);}
    }
    internal void CheckReportSelection(){
        var file=Path.GetTempFileName();
        try{
            File.WriteAllText(file,"当前报告测试内容");
            ReadReport(file,true);
            using(var view=OwnedForms.Single()){
                var box=view.Controls.OfType<TextBox>().Single();
                if(box.SelectionLength!=0)throw new Exception("live report starts selected");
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
                view.Controls.OfType<TabControl>().Single().SelectedIndex=1;view.Update();
                using(var bitmap=new Bitmap(view.ClientSize.Width,view.ClientSize.Height)){
                    // Render the client controls directly to exclude the desktop.
                    foreach(Control c in view.Controls)c.DrawToBitmap(bitmap,c.Bounds);
                    bitmap.Save(destination,System.Drawing.Imaging.ImageFormat.Png);
                }
            }
        }finally{Directory.Delete(dir,true);}
    }
    internal void SaveDemoPreview(string destination){
        refresh.Stop();
        status.Text="正在后台记录";status.ForeColor=Color.FromArgb(25,109,78);
        detail.Text="监控自检　日志已写入　CPU 温度可用　GPU 温度可用　自启已开启";
        latestIncident.Enabled=true;latestIncident.Text="最近一次异常　2026-12-06 10:00:00　自动卡顿线索　›";
        action.Text="暂停记录";startup.Text="开机自启 · 已开启";startup.Enabled=true;
        var values=new Dictionary<string,double>{
            {"CPU load %",26},{"示例处理器 | /intelcpu/0/temperature/0 | CPU Package Temperature",57},
            {"示例处理器 | /intelcpu/0/clock/0 | Core #1 Clock",4200},
            {"GPU 0 temperature C",49},{"GPU 0 load %",34},{"GPU 0 power W",52},
            {"示例显卡 | /gpu-nvidia/0/clock/0 | GPU Core Clock",1575},
            {"Memory load %",48},{"Memory available GiB",16.6}
        };
        sensors.Text="最近采样　12-06 10:03:00";cpuValue.Text="57 °C";gpuValue.Text="49 °C";countValue.Text=values.Count.ToString();
        SetReadings(values);currentReport.Enabled=networkReport.Enabled=true;
        incidents.Items.Clear();incidents.Items.Add("12-05_10-24-16_软件崩溃_ExampleGame.exe");incidents.SelectedIndex=0;
        historyEmpty.Visible=false;recentList.Items.Clear();
        foreach(var entry in new[]{"10:00:00　自动卡顿 · 公网延迟波动","09:41:12　软件无响应 · ExampleGame.exe"}){
            var cols=entry.Split('　');recentList.Items.Add(new ListViewItem(cols));
        }
        incidents.Enabled=report.Enabled=true;
        using(var image=new Bitmap(Width,Height)){DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));image.Save(destination);}
    }
}
