using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Windows.Forms;
using System.Drawing;

internal static class Review36Replay {
    static void Check(bool ok,string what){
        if(!ok)throw new Exception("3.6 "+what);
        Console.WriteLine("PASS 3.6 "+what);
    }
    internal static void Run(bool ui){
        var stamps=new List<long>{0};
        foreach(int us in new[]{16699,16700,33300,50000,100000})stamps.Add(stamps.Last()+10L*us);
        var a=FrameBreakdown.Measure(stamps);
        Check(a.Take(4).SequenceEqual(new[]{4,3,2,1}) && a[4]==33399,"exact thresholds");
        Check(FrameBreakdown.Describe(a).Contains("100.00 ms"),"duration");
        Check(FrameBreakdown.Describe(null).Contains("没有完整"),"legacy");
        a=FrameBreakdown.Measure(Enumerable.Range(0,15).Select(x=>x*400000L).ToList());
        Check(a.Length==20 && a[1]==14 && FrameBreakdown.Describe(a).Contains("近似等距"),"bounded offsets");
        a[3]=20;Check(FrameBreakdown.Describe(a).Contains("没有完整"),"invalid counts");
        var reader=new SensorService.Reader();
        foreach(string key in new[]{"CPU 温度","CPU 温度","GPU 温度",new string('x',300),"CPU"}){
            var s=new Sample{utc=DateTime.UtcNow.Ticks,metrics=new Dictionary<string,double>{{key,15},{"z",12}}};
            var bytes=SensorWire.Pack(s);
            Check(reader.Decode(bytes).metrics[key]==15,"key replacement "+key.Length);
            bytes[bytes.Length-2]^=1;Check(reader.Decode(bytes)==null,"damaged metric rejected");
        }
        var now=DateTime.UtcNow;
        string root=Path.Combine(Path.GetTempPath(),"WE36-"+Guid.NewGuid().ToString("N"));
        try{
            var scene=new FrameScene{app="demo",gameStart=7,focusSince=123,from=now.AddSeconds(-4).Ticks,to=now.Ticks,spikes=FrameBreakdown.Measure(stamps)};
            var s=new Sample{utc=now.AddSeconds(1).Ticks,scene=scene,metrics=new Dictionary<string,double>()};
            string dir=Directory.CreateDirectory(Path.Combine(root,"sessions",Recorder.BootKey(now.AddMinutes(-1)))).FullName;
            File.WriteAllBytes(Path.Combine(dir,s.utc.ToString("D19")+"-demo.log"),Recorder.Packet(s,true));
            var round=new Tracking.Round{at=now,name="demo",session="7",focus=123,ms=4000};
            Check(GamePulse.Context(root,round).Contains("累计次数"),"delayed journal");
            round.session="8";
            Check(!GamePulse.Context(root,round).Contains("累计次数"),"other process excluded");
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
        var m=new HistoryInsights();
        var f=new ProblemFact{kind="蓝屏",key="one",occurred=now.Ticks,errorCode="0xA",app="Windows"};
        m.facts=new[]{f,new ProblemFact{kind="显卡驱动恢复",key="two",occurred=now.AddSeconds(-20).Ticks,app="Windows"}};
        m.fixes.Add(new Tracking.Mark{name=Followup.Key(f,false),time=now.AddDays(-1),action="示例"});
        var model=new CheckCenter(m,"检查完成",new string[0],"示例",now);
        Check(model.pages[1].Contains("显卡驱动恢复"),"alert");
        Check(model.pages[2].Contains("前后两分钟 显卡驱动恢复") && model.pages[2].Contains("无法单独证明"),"machine context");
        Check(model.pages[4].Contains("仍出现 1 次"),"verification");
        Check(CheckCenter.Alerts(m.facts,new string[0],now.AddDays(4)).Length==0,"expiry");
        if(ui)using(var dashboard=new Dashboard(false,true)){
            foreach(var theme in new[]{UiTheme.DarkMode,UiTheme.LightMode}){
                dashboard.Theme=theme;
                using(var win=dashboard.CheckWindow(model)){
                    win.Owner=dashboard;win.Opacity=0;win.Show();Application.DoEvents();
                    var pane=(ReportPane)win.Controls.Find("checkResult",true).Single();
                    var tabs=win.Controls.OfType<FlowLayoutPanel>().Single(x=>x.Dock==DockStyle.Top);
                    for(int i=0;i<5;i++){
                        ((Button)tabs.Controls[i]).PerformClick();Application.DoEvents();
                        Check(pane.Text==model.pages[i] && pane.Controls.Find("reportCards",true).Single().Visible,"visible center "+i);
                    }
                    pane.Text=new string('数',4097)+"\r\n尾部";
                    var toggle=pane.Controls.OfType<Button>().Single();
                    toggle.PerformClick();Application.DoEvents();
                    Check(pane.Controls.OfType<TextBox>().Single().Visible && pane.Text.EndsWith("尾部"),"raw preserved");
                    toggle.PerformClick();Application.DoEvents();
                    using(var shot=new Bitmap(win.Width,win.Height))win.DrawToBitmap(shot,win.ClientRectangle);
                }
            }
        }
    }
    internal static void Live(){
        var data=CheckCenter.Read("本机");
        Check(data.pages.All(x=>!string.IsNullOrEmpty(x)),"live checks");
        var games=Tracking.Rounds(Recorder.DefaultRoot,true).Where(r=>r.name=="TrashJet-Win64-Shipping").OrderByDescending(r=>r.at).Take(4).ToArray();
        Console.WriteLine("36 live game detail windows "+games.Count(r=>GamePulse.Context(Recorder.DefaultRoot,r).Contains("累计次数")));
    }
}
