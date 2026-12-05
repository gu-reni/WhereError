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
        if(args.Length==1 && args[0]=="network-live"){LiveNetwork();return;}
        if(args.Length==1 && args[0]=="network-report"){LiveReport();return;}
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
            using(var window=new Dashboard(false)){
                window.CreateControl();window.ShowInTaskbar=false;window.Opacity=0;window.Show();
                window.SaveDemoPreview(args[0]);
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
    internal void SaveDemoPreview(string destination){
        refresh.Stop();
        status.Text="正在后台记录";status.ForeColor=Color.FromArgb(25,109,78);
        detail.Text="关闭窗口后继续采样。异常重启后可在下方查看分析。";
        action.Text="暂停记录";startup.Text="开机自启 · 已开启";startup.Enabled=true;
        var values=new Dictionary<string,double>{
            {"CPU load %",26},{"示例处理器 | /intelcpu/0/temperature/0 | CPU Package Temperature",57},
            {"示例处理器 | /intelcpu/0/clock/0 | Core #1 Clock",4200},
            {"GPU 0 temperature C",49},{"GPU 0 load %",34},{"GPU 0 power W",52},
            {"示例显卡 | /gpu-nvidia/0/clock/0 | GPU Core Clock",1575},
            {"Memory load %",48},{"Memory available GiB",16.6}
        };
        sensors.Text="最近采样　12-05 10:30:00";cpuValue.Text="57 °C";gpuValue.Text="49 °C";countValue.Text=values.Count.ToString();
        SetReadings(values);currentReport.Enabled=networkReport.Enabled=true;
        incidents.Items.Clear();incidents.Items.Add("12-05_10-24-16_软件崩溃_ExampleGame.exe");incidents.SelectedIndex=0;
        incidents.Enabled=report.Enabled=true;
        using(var image=new Bitmap(Width,Height)){DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));image.Save(destination);}
    }
}
