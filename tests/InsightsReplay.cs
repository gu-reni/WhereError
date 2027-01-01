using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;

internal static class InsightsReplay {
    static void Check(bool ok,string what){
        if(!ok)throw new Exception(what);
        Console.WriteLine("PASS insights "+what);
    }
    internal static HistoryInsights Demo(DateTime day){
        var model=new HistoryInsights{resources="资源增长",network="网络分段",folder=Path.GetTempPath()};
        var at=day.AddHours(15).ToUniversalTime();
        for(int i=0;i<11;i++)if(i!=3)model.days.Add(day.AddDays(-i));
        model.facts=new[]{0,0,0,2,6,6,10}.Select((d,i)=>new ProblemFact{app=i%2==0?"DeskEdit.exe":"Canvas.exe",
            occurred=at.AddDays(-d).AddMinutes(-12*i).Ticks,kind=i%2==0?"软件闪退":"软件无响应",identity="",version="1",signature="test"}).ToArray();
        model.changes.Add(new HistoryInsights.Change{at=at.AddHours(-4),title="显卡驱动版本变更"});
        model.rounds=Enumerable.Range(0,42).Select(i=>new Tracking.Round{name=i<32?"Skyline Demo":"Forest Lab",session=i<24?"A":i<32?"B":"C",
            at=at.AddDays(i<24?0:i<32?-2:-3).AddMinutes(-i),mode=Tracking.Game,ms=4000,peak=19+i%6,intervals=480,
            medianUs=7910,p99Us=12100+i%7*580,durationUs=4000000,slowUs=Enumerable.Range(0,96).Select(j=>j==0?19000+i%6*1000:j<5?12100+i%7*580:9000).ToArray()}).ToArray();
        model.games=GamePerformance.Sessions(model.rounds);
        return model;
    }
    internal static void Run(bool ui){
        string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WhereError33-"+Guid.NewGuid())).FullName;
        try{
            var at=DateTime.UtcNow;
            var sample=new Sample{utc=at.Ticks,metrics=new Dictionary<string,double>{{"GPU · 频率",99.9}},driveStatus="未提供",traffic=new TrafficWindow{scene=new FrameScene{app="Demo"}}};
            var read=new SensorService.Reader();var data=SensorWire.Pack(sample);
            var copy=read.Decode(data);
            Check(copy.utc==sample.utc && copy.traffic.scene.app=="Demo" && copy.metrics["GPU · 频率"]==99.9 && copy.driveStatus=="未提供","binary sensor values");
            Check(object.ReferenceEquals(read.Decode(data),copy),"duplicate verified packet");
            data[40]^=1;Check(read.Decode(data)==null && read.Decode(new byte[0])==null,"bad sensor packet");
            Check(read.Decode(Recorder.Packet(sample,false)).traffic.scene.app=="Demo","legacy sensor packet");
            using(var map=System.IO.MemoryMappedFiles.MemoryMappedFile.CreateNew(null,SensorService.Capacity))
            using(var view=map.CreateViewAccessor()){
                SensorService.Write(view,sample);SensorService.Read(view,read);
                sample.metrics.Clear();sample.traffic=null;sample.driveStatus=null;
                SensorService.Write(view,sample);
                Check(SensorService.Read(view,read).metrics.Count==0,"short packet after longer snapshot");
            }
            var stamps=Enumerable.Range(0,1001).Select(i=>100000L*i).ToList();
            long begin,end;string reason;ProcessTraffic.IntervalStats stats;
            ProcessTraffic.FrameEvidence(stamps,true,out begin,out end,out reason,out stats);
            var frame=new FrameScene{gameStart=at.AddMinutes(-3).Ticks,app="Demo",from=at.AddSeconds(-10).Ticks,to=at.Ticks,
                mode=Tracking.Game,intervalsUs=new[]{1000,10000,10000}};
            ProcessTraffic.Tail(frame,stamps,stats);Tracking.Record(dir,frame);
            var session=GamePerformance.Sessions(Tracking.Rounds(dir,true)).Single();
            Check(session.Mean==100 && session.Low(100)==100 && session.Low(1000)==100,"real frame summary round trip");
            session.rounds[0].slowUs[0]=20000;
            Check(session.Low(1000)==50 && Math.Abs(session.Low(100).Value-1000/11.0)<.001,"tail mean and worst frame");
            frame.to-=20*TimeSpan.TicksPerSecond;frame.slowUs=null;Tracking.Record(dir,frame);
            session=GamePerformance.Sessions(Tracking.Rounds(dir,true)).Single();
            Check(session.Count==2000 && session.Mean==null && session.Low(100)==null,"mixed records do not invent lows");
            var small=new Tracking.Round{intervals=90};GamePerformance.Parse(small,"800000","1,999");
            Check(small.slowUs==null && new GamePerformance{rounds=new[]{small}}.Low(100)==null,"reject malformed tail and sparse window");
            var baseModel=Demo(at.ToLocalTime().Date);
            Check(baseModel.games.Length==3 && baseModel.games[0].Mean==120 && baseModel.games[0].Low(1000)>0,"separate sessions and pooled rates");
            var longSession=baseModel.games[0];
            longSession.rounds[0].slowUs=Enumerable.Repeat(30000,96).ToArray();
            Check(longSession.Low(100)==null,"truncation bound");
            Check(GuiGrowth.Rising(Enumerable.Range(0,11).Select(x=>x*15+1)) && !GuiGrowth.Rising(Enumerable.Range(0,11).Select(x=>x<6?1:1000)),"GDI sustained vs step");
            Check(LinkReview.Event(new Fact{provider="Microsoft-Windows-DNS-Client",id=1014}).Contains("DNS") &&
                LinkReview.Event(new Fact{provider="other",id=1014})=="","provider bound DNS");
            Check(LinkReview.Event(new Fact{provider="RasClient",id=20226}).Contains("VPN") &&
                LinkReview.Event(new Fact{provider="Microsoft-Windows-WLAN-AutoConfig",id=8003}).Contains("断开"),"wireless and VPN");
            var gpu=new GraphicsGrowth();
            for(int i=0;i<11;i++)gpu.Observe(at.AddMinutes(i).Ticks,new Dictionary<string,double>{{"Demo | GPU Memory Used SmallData",500+80*i}});
            Check(gpu.note.Contains("1300 MiB"),"dedicated graphics growth");
            gpu.Observe(at.AddMinutes(20).Ticks,new Dictionary<string,double>());
            Check(!gpu.note.Contains("1300 MiB"),"GPU gap reset");
            HistoryInsights.Mark(dir,at);
            var loaded=new HistoryInsights();loaded.Load(dir,dir,false);
            Check(loaded.Known(at.ToLocalTime().Date) && !loaded.Known(at.AddDays(-14).ToLocalTime().Date),"day coverage and unknown");
            string impact=HistoryInsights.Impact(baseModel.facts,at.AddHours(-18),new AppUsage.Entry[0]);
            Check(impact.Contains("之后") && impact.Contains("前台已观察 0 秒"),"change exposure gap");
            if(ui)foreach(var theme in new[]{UiTheme.LightMode,UiTheme.DarkMode}){
                DateTime when=new DateTime(2026,12,12);
                using(var page=new Dashboard(false,true){Theme=theme})
                using(var dialog=page.InsightsWindow(dir,dir,Demo(when),when)){
                    dialog.Size=dialog.MinimumSize;dialog.ShowInTaskbar=false;dialog.Opacity=0;dialog.Show(page);Application.DoEvents();
                    Func<int,Button> tab=i=>(Button)dialog.Controls.Find("insightTab"+i,true).Single();
                    var info=dialog.Controls.Find("insightDetails",true).Single();
                    Check(info.Text.Contains("DeskEdit") && tab(4).Right<=tab(4).Parent.Width,"calendar minimum width "+theme.Dark);
                    tab(1).PerformClick();Check(info.Text.Contains("采样") && dialog.Controls.Find("insightList",true).Single().Visible,"game UI "+theme.Dark);
                    tab(2).PerformClick();tab(3).PerformClick();tab(4).PerformClick();Application.DoEvents();
                    Check(info.Text=="网络分段","network UI "+theme.Dark+" "+info.Text);
                    tab(0).PerformClick();
                    ((Button)dialog.Controls.Find("day1",true).Single()).PerformClick();
                    Check(info.Text.Contains("12 月 1 日"),"calendar date click "+theme.Dark);
                    dialog.Close();
                }
            }
        }finally{Directory.Delete(dir,true);}
    }
    internal static void Live(){
        var sample=new Sample{utc=DateTime.UtcNow.Ticks,metrics=Enumerable.Range(0,160).ToDictionary(i=>"GPU | /hardware/"+i+" | GPU Core Load",i=>i*.5)};
        var read=new SensorService.Reader();
        var getter=typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread",Type.EmptyTypes);
        if(getter!=null){
            var bytes=(Func<long>)Delegate.CreateDelegate(typeof(Func<long>),getter);
            foreach(bool binary in new[]{false,true,true,false}){
                Func<byte[]> encode=()=>binary?SensorWire.Pack(sample):Recorder.Packet(sample,false);
                int length=encode().Length;read.Decode(encode());
                long first=bytes();
                for(int n=0;n<100;n++){sample.utc++;if(read.Decode(encode())==null)throw new IOException();}
                long cost=(bytes()-first)/100;
                Console.WriteLine("Wire binary "+binary+" size "+length+" round-trip allocation "+cost);
            }
        }
        var view=new HistoryInsights();
        view.Load(Recorder.DefaultRoot,Tracking.Folder,true);
        Check(view.network.Contains("网关"),"local history with network");
        Console.WriteLine("Game samples available "+view.games.Length);
    }
}
