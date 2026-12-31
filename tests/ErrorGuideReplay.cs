using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
using D=ErrorGuide.Domain;

internal static class ErrorGuideReplay {
    static void Check(bool ok,string test){if(!ok)throw new Exception(test);Console.WriteLine("PASS "+test);}
    internal static void Run(bool ui){
        uint n;
        Check(ErrorGuide.Parse(" -2147024891 ",out n) && n==0x80070005 && ErrorGuide.Parse("c000007b",out n) &&
            n==0xc000007b && ErrorGuide.Parse("0X116",out n) && n==278 && ErrorGuide.Parse("116",out n) && n==116,
            "signed HRESULT, bare hex, prefixed hex and decimal stay distinct");
        Check(new[]{"","0x","0x123456789","-2147483649","4294967296","2x5","123\n5","5 6","　—5","event 1000","0x-123","0x12.dll","0000000000005"}.
            All(x=>!ErrorGuide.Parse(x,out n)),"reject invalid or embedded codes");
        Check(ErrorGuide.Find(D.Auto,0x50)==null && ErrorGuide.Find(D.Stop,0x50).title.Contains("内存") &&
            ErrorGuide.Find(D.Win32,0x50)==null && ErrorGuide.Find(D.Exception,0x116)==null,"small codes require explicit domain");
        Check(ErrorGuide.Find(D.HResult,0x80070005).title==ErrorGuide.Find(D.Win32,5).title &&
            ErrorGuide.Find(D.HResult,0x80040005)==null && ErrorGuide.Find(D.HResult,0x80070000)==null,"wrapped Win32 requires facility and failure");
        Check(ErrorGuide.Find(D.Exception,0xc000007b).title.Contains("格式") && ErrorGuide.Find(D.Stop,0x7b).title.Contains("启动设备") &&
            ErrorGuide.Find(D.Auto,0xdeadbeef)==null && ErrorGuide.Find(D.Auto,0xe0434352).title.Contains(".NET"),"distinguish program and stop codes");
        string value;
        Check(ErrorGuide.From(new ProblemFact{kind="启动失败",startup="0xc0000135"},out value)==D.Exception && value=="0xC0000135" &&
            ErrorGuide.From(new ProblemFact{kind="启动失败",startup="DLL"},out value)==D.Auto &&
            ErrorGuide.From(new ProblemFact{kind="设备驱动异常",source="事件 219"},out value)==D.Auto,"startup code from explicit field only");
        var folder=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE-code-"+Guid.NewGuid())).FullName;
        try{
            var start=new DateTime(2026,1,2,3,4,5,DateTimeKind.Utc);
            var sink=new RunReports(folder,start);sink.Initialize();
            sink.Add(new Fact{provider="Application Error",id=1000,time=start.AddMinutes(1),record=42,
                fields=new Dictionary<string,string>{{"AppName","Editor.exe"},{"ExceptionCode","c0000005"}}},new List<Fact>());
            var index=new RecentProblems(folder);index.Load(folder,16,false);
            var row=index.facts.Single();
            Check(row.signature=="" && ErrorGuide.Summary(row).Contains("0xC0000005"),"weak crash identity keeps code without grouping");
            index.Set(row,"hide");
            var file=Directory.GetFiles(Path.Combine(folder,"problem-index"),"*.json").Single();
            var old=File.ReadAllText(file).Substring(64).Replace("0xc0000005","0xdeadbeef");
            File.WriteAllText(file,ProblemFact.Hash("scene1",Path.GetFileName(file),old)+old);
            var fresh=new RecentProblems(folder);fresh.Load(folder,16,false);
            Check(fresh.Groups(true).Single().Single().errorCode=="0xc0000005" && fresh.facts.Single().key==row.key &&
                File.ReadAllText(file).StartsWith(ProblemFact.Hash("scene2",Path.GetFileName(file),File.ReadAllText(file).Substring(64))),
                "rebuild old index preserving exclusions and incident keys");
            string machine=Path.Combine(folder,"Test_整机诊断报告_20260102T030405.txt");
            string oldCode="近期异常重启对比\r\n已确认：Windows 报告蓝屏，停止码 0x124。";
            File.WriteAllText(machine,"已确认：Windows 报告蓝屏，停止码 0x116（显卡超时恢复失败）。\r\n"+oldCode);
            var stop=ProblemFact.Parse(machine,File.ReadAllText(machine),0,start.Ticks);
            Check(ErrorGuide.Summary(stop).Contains("显卡超时") && ErrorGuide.Summary(ProblemFact.Parse(machine,oldCode,0,start.Ticks))=="",
                "blue screen code isolated from previous report comparison");
            if(ui)foreach(var theme in new[]{UiTheme.LightMode,UiTheme.DarkMode}){
                using(var page=new Dashboard(false,true){Theme=theme})
                using(var dialog=page.ErrorWindow(stop)){
                    dialog.Opacity=0;dialog.ShowInTaskbar=false;dialog.Size=dialog.MinimumSize;dialog.Show(page);Application.DoEvents();
                    var input=(TextBox)dialog.Controls.Find("codeValue",true).Single();
                    var title=dialog.Controls.Find("codeTitle",true).Single();
                    var domain=(ComboBox)dialog.Controls.Find("codeDomain",true).Single();
                    Check(domain.SelectedIndex==4 && input.Text=="0x00000116" && title.Text.Contains("显卡") &&
                        title.Width>460 && title.Height>=34 && title.ForeColor==theme.TextPrimary,"stop code at minimum size dark="+theme.Dark);
                    domain.SelectedIndex=2;input.Text="-2147024891";
                    Check(title.Text.Contains("拒绝") && dialog.Controls.Find("codeLabel",true).Single().Text.Contains("Win32 5"),"manual signed HRESULT");
                    input.Text="0xdeadbeef";
                    Check(title.Text.Contains("未收录"),"unknown replaces previous result");
                    dialog.Close();
                }
            }
        }finally{Directory.Delete(folder,true);}
    }
}
