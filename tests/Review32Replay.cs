using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;

internal static class Review32Replay {
    static void Check(bool ok,string what){
        if(!ok)throw new Exception("v3.2 "+what);
        Console.WriteLine("PASS v3.2 "+what);
    }
    internal static void Run(bool ui){
        string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WhereError32-"+Guid.NewGuid())).FullName;
        try{
            var now=DateTime.UtcNow;
            var s=new Sample{utc=now.Ticks,metrics=new Dictionary<string,double>{{"GPU · 温度",63.5},{Recap.Cpu,62},{Recap.Memory,58},{Recap.Dpc,.5}}};
            var packet=Recorder.Packet(s,false);
            Check(Recorder.Utf8.GetString(packet)==Recorder.Encode(s) && Recorder.Utf8.GetString(Recorder.Packet(s,true))==Recorder.Encode(s)+"\n","wire and journal compatible");
            var reader=new SensorService.Reader();
            Check(reader.Decode(packet).utc==s.utc,"packet read");
            packet[48]^=1;Check(reader.Decode(packet)==null,"packet corruption rejected");
            var traffic=new TrafficWindow{scene=new FrameScene{to=now.Ticks,automatic=AutoMonitor.Game}};
            Check(!Health.InventoryDue(0,traffic,now.Ticks) && Health.InventoryDue(15,traffic,now.Ticks),"bounded inventory deferral");
            Check(Health.InventoryDue(0,traffic,now.AddSeconds(21).Ticks),"stale game does not defer");
            var display=new Fact{provider="Display",id=4101,time=now,fields=new Dictionary<string,string>{{"0","sampledisp"}}};
            Check(SystemReview.Describe(display).Contains("sampledisp"),"display module");
            var live=new Fact{provider="Windows Error Reporting",id=1001,time=now,fields=new Dictionary<string,string>{{"EventName","LiveKernelEvent"},{"P1","141"}}};
            Check(SystemReview.Describe(live).Contains("图形"),"live kernel graphics");
            live.fields["Bucket"]="LKD_0x141_IMAGE_driver123.sys";
            Check(SystemReview.Describe(live).Contains("driver123.sys"),"explicit WER driver bucket");
            live.provider="Other";Check(SystemReview.Describe(live)=="","unrelated provider");
            var power=new Fact{provider="Microsoft-Windows-Kernel-Power",id=41,time=now.AddSeconds(-91),fields=new Dictionary<string,string>{{"SleepInProgress","1"}}};
            Check(SystemReview.Describe(power).Contains("无法区分") && SystemReview.Describe(power).Contains("睡眠"),"power and sleep uncertainty");
            Check(SystemReview.Nearby(now,new[]{power,display}).Count()==1,"90 second boundary");
            Check(SystemReview.Stop("0x133").Contains("DPC") && SystemReview.Stop("0x9F").Contains("唤醒"),"watchdog and power");
            string path=Path.Combine(dir,"sample.dmp");File.WriteAllText(path,"fixture");
            Check(SystemReview.Mini(dir,now)==path && SystemReview.Mini(dir,now.AddMinutes(10))==null,"minidump bounded");
            Check(RiskReview.Reliability("X",null,null,null).Contains("数据不足"),"no fake wear");
            Check(!RiskReview.Alert(RiskReview.Reliability("X",20,0,0)) && RiskReview.Alert(RiskReview.Reliability("X",95,0,0)) &&
                RiskReview.Alert(RiskReview.Reliability("X",null,1,null)),"reliability counters");
            var disks=Enumerable.Range(0,3).Select(i=>new Fact{provider="disk",id=153,time=now.AddHours(-i),record=i}).ToArray();
            Check(RiskReview.Alert(RiskReview.DiskEvents(disks,now).Single()) && !RiskReview.Alert(RiskReview.DiskEvents(Enumerable.Repeat(disks[0],4),now).Single()),"storage dedup");
            Check(RiskReview.DiskEvents(disks,now.AddDays(8)).Length==0,"old disk events");
            var rows=Enumerable.Range(0,4).Select(i=>new ProblemFact{key="K"+i,incident="I"+i,kind="软件闪退",app="secretName.exe",source="PRIVATE",
                timeBasis="发生时间",occurred=now.AddHours(-i).Ticks,found=now.Ticks,identity="secret-id",signature="sig",version="1"}).ToArray();
            Check(RiskReview.Trends(rows,now).Length==1 && RiskReview.Trends(Enumerable.Repeat(rows[0],10),now).Length==0,"trends and duplicates");
            rows[3].occurred=now.AddDays(-5).Ticks;
            Check(RiskReview.Trends(rows,now).Length==0,"historical control");
            RiskReview.Toggle(dir);Check(RiskReview.Muted(dir),"quiet");RiskReview.Toggle(dir);Check(!RiskReview.Muted(dir),"restore");
            var session=Directory.CreateDirectory(Path.Combine(dir,"sessions",Recorder.BootKey(now.AddHours(-1)))).FullName;
            string before=Recorder.Encode(s);s.utc=now.AddSeconds(5).Ticks;s.metrics[Recap.Cpu]=42;
            File.WriteAllLines(Path.Combine(session,now.Ticks+"-a.log"),new[]{before,"corrupt",Recorder.Encode(s)});
            var recap=new Recap(rows[0]);recap.Load(dir,false);
            Check(recap.points.Count==2 && recap.Compare(Recap.Cpu)=="62%  →  42%","journal comparison");
            recap.notes.Add("<script>secretName.exe</script>");
            string html=recap.Html();
            Check(html.Contains("data:image/png") && html.Contains("62%") && !html.Contains("secret") && !html.Contains("PRIVATE") && !html.Contains("<script"),"anonymous offline HTML");
            rows[1].timeBasis="仅发现时间";
            var unknown=new Recap(rows[1]);unknown.Load(dir,false);
            Check(unknown.points.Count==0 && unknown.Peak(Recap.Cpu)=="—","unknown time");
            if(ui)foreach(var theme in new[]{UiTheme.LightMode,UiTheme.DarkMode}){
                using(var page=new Dashboard(false,true){Theme=theme})
                using(var view=page.RecapWindow(dir,rows[0],false,recap))
                using(var risk=page.RiskWindow(dir,new[]{"关注　同一程序"},new[]{"数据不足　示例"})){
                    foreach(var win in new[]{view,risk}){
                        win.Size=win.MinimumSize;win.ShowInTaskbar=false;win.Opacity=0;win.Show(page);Application.DoEvents();
                    }
                    Check(view.Controls.Find("exportRecap",true).Single().Enabled && view.Controls.Find("recapDetails",true).Single().Text.Contains("DPC"),"recap UI "+theme.Dark);
                    var mute=(Button)risk.Controls.Find("muteRisk",true).Single();mute.PerformClick();
                    Check(RiskReview.Muted(dir),"quiet UI "+theme.Dark);mute.PerformClick();
                }
            }
        }finally{Directory.Delete(dir,true);}
    }
    internal static void Live(){
        var now=DateTime.UtcNow;
        var sample=new Sample{utc=now.Ticks,metrics=Enumerable.Range(1,160).ToDictionary(i=>"测试硬件 | /sensors/"+i+" | Metric Load",i=>i*.5)};
        var getter=typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread",Type.EmptyTypes);
        if(getter!=null){
            var bytes=(Func<long>)Delegate.CreateDelegate(typeof(Func<long>),getter);
            Func<bool,byte[]> emit=old=>old?Recorder.Utf8.GetBytes(Recorder.Encode(sample)+"\n"):Recorder.Packet(sample,true);
            Check(emit(true).SequenceEqual(emit(false)),"full packet equivalence");
            foreach(bool old in new[]{true,false,false,true}){
                long first=bytes();
                for(int i=0;i<120;i++)emit(old);
                long cost=(bytes()-first)/120;
                Console.WriteLine("Review packet "+(old?"previous ":"current ")+cost);
            }
        }
        var events=SystemReview.Read(now.AddSeconds(-90));
        Check(events.Count>0,"bounded event log query");
        Console.WriteLine("Review logs unavailable "+events.Count(x=>x.Contains("日志不可用")));
        Console.WriteLine("Review disk counters "+Health.DriveChecks().Split('\n').Count(x=>x.Contains("报告磨损") || x.Contains("累计不可纠正")));
    }
}
