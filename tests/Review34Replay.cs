using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Security.Principal;
using System.Threading;

internal static class Review34Replay {
    static void Check(bool ok,string label){
        if(!ok)throw new Exception("3.4 "+label);
        Console.WriteLine("PASS 3.4 "+label);
    }
    internal static Recap Demo(){
        var t=new DateTime(2027,1,1,13,40,0,DateTimeKind.Local).ToUniversalTime();
        var r=new Recap(new ProblemFact{kind="游戏卡顿",app="Orbit.exe",occurred=t.Ticks,source="演示数据"});
        for(int i=-300;i<=60;i+=3){
            bool hot=i>=-15 && i<=0;
            r.points.Add(new Sample{utc=t.AddSeconds(i).Ticks,metrics=new Dictionary<string,double>{
                {Recap.Cpu,hot?97:Math.Round(35+14*Math.Sin(i*.23)+8*Math.Cos(i*.68))},
                {Recap.Memory,Math.Round(54+5*Math.Cos(i*.14)+(i>0?-7:5))},
                {"GPU 0 temperature C",hot?76:62},{"GPU 0 load %",hot?96:57},{Recap.Dpc,1}}});
        }
        r.scenes.Add(new FrameScene{from=t.AddSeconds(-2).Ticks,to=t.AddSeconds(2).Ticks,app="Orbit.exe",intervalsUs=new[]{360,8100,41300}});
        r.notes.Add("演示数据    ·    前后 90 秒内未发现显示驱动恢复记录。");
        return r;
    }
    static void Channel(bool live){
        string name="WhereError.Test."+Guid.NewGuid().ToString("N");
        using(var stop=new ManualResetEvent(false))
        using(var ready=new ManualResetEvent(false))
        using(var id=WindowsIdentity.GetCurrent()){
            var sid=id.User;
            int calls=0;
            var thread=new Thread(()=>GraphicsChannel.Serve(name,stop,ready,sid,sid,data=>{
                calls++;
                if(live)Hardware.Nvidia.Read(data);
                else if(calls==1){data["GPU 1 load %"]=45;data["GPU 0 power W"]=29.5;}
            })){IsBackground=true};
            thread.Start();
            try{
                Check(ready.WaitOne(2000),"ready");
                var data=new Dictionary<string,double>();
                Check(GraphicsChannel.Read(name,data) && calls==1,"request");
                if(live)Console.WriteLine("34 live channel GPU keys "+data.Count);
                else Check(data.Count==2 && data["GPU 1 load %"]==45 && data["GPU 0 power W"]==29.5,"separate cards");
                data.Clear();
                Check(GraphicsChannel.Read(name,data) && calls==2 && (live || data.Count==0),"fresh on demand");
            }finally{stop.Set();thread.Join(3000);}
            Check(!GraphicsChannel.Read(name,new Dictionary<string,double>()),"offline fallback");
        }
    }
    internal static void Run(bool ui){
        Channel(false);
        var r=Demo();var clues=EvidenceReview.Rank(r);
        Check(clues.Length==3 && clues.All(c=>c.rank==2),"cpu gpu pacing");
        r.scenes[0].app="Another.exe";
        foreach(var s in r.points)if(s.utc<r.target.occurred-30e7)s.metrics[Recap.Cpu]=96;
        clues=EvidenceReview.Rank(r);
        Check(clues.Length==2 && clues.Last().rank==1 && clues.Last().limit.Contains("此前"),"negative control and focus");
        r.points.RemoveAll(s=>s.utc<=r.target.occurred);
        Check(EvidenceReview.Rank(r).Single().rank==0,"no after-only attribution");
        r.episode="本次判断　网络波动发生在公网方向。";
        Check(EvidenceReview.Rank(r).Single().name=="网络路径","network route");
        r.episode="初判　较强关联｜显存压力｜同卡对照｜限制｜复测";
        Check(EvidenceReview.Rank(r).Single().rank==3,"archived evidence");
        Check(EvidenceReview.Battery(40000,50000).Contains("80%") && EvidenceReview.Battery(10,0).Contains("不可比"),"battery");
        Check(ErrorGuide.Find(ErrorGuide.Domain.HResult,0x887a0006)!=null && ErrorGuide.Find(ErrorGuide.Domain.Stop,0x119)!=null,"offline families");
        var sample=new Sample{scene=r.scenes[0],sensorStatus="文本'\\",metrics=new Dictionary<string,double>{{"A\"&\n",.00000005123},{"B",-376.42}}};
        Check(Recorder.Utf8.GetString(Recorder.Packet(sample,true))==Recorder.Encode(sample)+"\n","escaped journal");
        sample.scene=null;
        var writer=new SensorWire.Publisher();
        for(int i=0;i<4;i++){
            if(i==0 || i==2)sample.traffic=new TrafficWindow{start=i+5};
            if(i==3)sample.traffic=null;
            sample.utc++;
            int n;var bytes=SensorWire.Encode(sample,writer,out n);
            Check(bytes.Take(n).SequenceEqual(SensorWire.Pack(sample)),"publisher "+i);
        }
        string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WhereError34-"+Guid.NewGuid())).FullName;
        try{
            var now=new DateTime(r.target.occurred,DateTimeKind.Utc);
            string session=Directory.CreateDirectory(Path.Combine(dir,"sessions",Recorder.BootKey(now.AddHours(-1)))).FullName;
            File.WriteAllLines(Path.Combine(session,now.AddMinutes(-6).Ticks+"-a.log"),new[]{-301,-300,-65,60,61}.Select(i=>Recorder.Encode(new Sample{utc=now.AddSeconds(i).Ticks,metrics=sample.metrics})));
            var loaded=new Recap(r.target);loaded.Load(dir,false);
            Check(loaded.points.Count==3 && loaded.points[0].utc==now.AddMinutes(-5).Ticks,"six minute journal");
        }finally{Directory.Delete(dir,true);}
        if(ui)foreach(var theme in new[]{UiTheme.LightMode,UiTheme.DarkMode})
            using(var page=new Dashboard(false,true){Theme=theme})
            using(var book=page.Handbook(null)){
                book.Show();Application.DoEvents();
                book.Controls.Find("manualQuery",true).Single().Text="WHEA";
                Check(book.Controls.Find("reportReader",true).Single().Visible,"handbook "+theme.Dark);
            }
    }
    internal static void Live(){
        Channel(true);
        Console.WriteLine("34 live "+EvidenceReview.Power());
    }
}
