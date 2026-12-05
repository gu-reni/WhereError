using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

internal static class Replay {
    static void Check(bool yes,string label){if(!yes)throw new Exception(label);Console.WriteLine("PASS "+label);}
    [System.Runtime.InteropServices.DllImport("kernel32")] static extern uint SetErrorMode(uint mode);
    [STAThread] static int Main(string[] args){
        SetErrorMode(3);
        try{Run(args);return 0;}catch(Exception e){Console.Error.WriteLine(e.GetType().FullName+" "+e.Message);Console.Error.WriteLine(e.StackTrace);return 1;}
    }
    static void Run(string[] args){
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
            Check(File.Exists(current) && !Directory.Exists(Path.Combine(fixture,"reports")),"always-readable report without incidents");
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
        SetReadings(values);currentReport.Enabled=true;
        incidents.Items.Clear();incidents.Items.Add("12-05_10-24-16_软件崩溃_ExampleGame.exe");incidents.SelectedIndex=0;
        incidents.Enabled=report.Enabled=true;
        using(var image=new Bitmap(Width,Height)){DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));image.Save(destination);}
    }
}
