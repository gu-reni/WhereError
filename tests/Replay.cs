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
        string report=Analysis.Report(recovery,history,samples,1,boot);
        Check(report.Contains("具体原因未定")&&!report.Contains("已确认：Kernel-Power"),"hot sample and Event 41 do not prove thermal shutdown");
        history.Add(new Fact{provider="Display",id=4101,time=boot.AddMinutes(-1)});
        report=Analysis.Report(recovery,history,samples,0,boot);
        Check(report.Contains("恢复")&&!report.Contains("已确认：Windows 报告蓝屏"),"recovered display timeout");
        recovery[0].code=0x116;s.metrics["GPU 0 thermal limit"]=1;
        report=Analysis.Report(recovery,history,samples,0,boot);
        Check(report.Contains("显卡超时恢复失败")&&report.Contains("因果关系未确定"),"TDR and concurrent thermal limit");
        s.metrics.Clear();
        Check(Analysis.Report(recovery,history,samples,0,boot).Contains("温度不可用"),"missing sensor");
        Check(Recorder.Boot()<boot,"boot identity available");
        string fixture=Path.Combine(Path.GetTempPath(),"WhereError-fixture-"+Guid.NewGuid());
        DateTime before=boot.AddHours(-2);
        string dir=Directory.CreateDirectory(Path.Combine(fixture,"sessions",Recorder.BootKey(before))).FullName;
        try{
            File.WriteAllText(Path.Combine(dir,"test.log"),encoded+"\n"+encoded.Substring(0,60));
            var prior=new List<Fact>{new Fact{time=before,bootTime=before}};
            Analysis.SaveIncident(fixture,boot,recovery,prior,history);
            Analysis.SaveIncident(fixture,boot,recovery,prior,history);
            var reports=Directory.GetFiles(Path.Combine(fixture,"reports"));
            Check(reports.Length==1 && File.ReadAllText(reports[0]).Contains("已跳过损坏记录 1"),"replayed session survives torn write and repeated boot analysis");
            prior[0].bootTime=before.AddMinutes(10);
            Analysis.SaveIncident(fixture,boot,recovery,prior,history);
            Check(File.ReadAllText(reports[0]).Contains("没有可归入"),"stale session excluded");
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
                using(var image=new Bitmap(window.Width,window.Height)){window.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));image.Save(args[0]);}
                Check(window.Controls.Count>0,"desktop first-run render");window.Hide();
            }
        }
    }
}



