using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Windows.Forms;

internal static class Review35Replay {
    static void Check(bool value,string text){
        if(!value)throw new Exception("3.5 "+text);
        Console.WriteLine("PASS 3.5 "+text);
    }
    internal static void Run(bool ui){
        var day=DateTime.Today;
        var m=InsightsReplay.Demo(day);
        var game=m.games[0];
        var top=GamePulse.SlowCounts(game);
        Check(top==null || top.Sum()==(game.Count+99)/100,"boundary ties");
        var sample=new GamePerformance{rounds=new[]{new Tracking.Round{at=day,intervals=200,slowUs=new[]{15000,12000,8000}},
            new Tracking.Round{at=day.AddSeconds(5),intervals=100,slowUs=new[]{11000,8000}}}};
        Check(GamePulse.SlowCounts(sample).SequenceEqual(new[]{2,1}),"slow window ownership");
        sample.rounds[1].slowUs=null;
        Check(GamePulse.SlowCounts(sample)==null,"missing tails");
        Check(GamePulse.Report(game,m.rounds).Contains("前 30 天"),"same mode comparison");
        var f=new ProblemFact{app="demo",kind="软件闪退",signature="X",identity="A",occurred=day.Ticks};
        Check(CaseReview.Compatibility(new[]{f,new ProblemFact{app="demo",kind=f.kind,signature=f.signature,identity=f.identity,occurred=day.AddDays(-1).Ticks}},day).Contains("此前已出现"),"not new after change");
        var cases=Enumerable.Range(0,3).Select(i=>Review34Replay.Demo()).ToArray();
        Check(CaseReview.Combine(cases[0],cases.Skip(1)).First().rank==3,"repeat support");
        foreach(var c in cases)foreach(var p in c.points)p.metrics[Recap.Cpu]=95;
        Check(CaseReview.Combine(cases[0],cases.Skip(1)).First(x=>x.name.StartsWith("CPU")).rank==1,"control lowers priority");
        var dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE35-"+Guid.NewGuid())).FullName;
        try{
            var t=DateTime.UtcNow;
            var trend=new DeviceTrend();
            for(int k=12;k>=0;k--)for(int h=3;h>=0;h--){
                var stamp=t.AddDays(-k).AddHours(-h).Ticks;
                var s=new Sample{sensorUtc=stamp,utc=stamp,metrics=new Dictionary<string,double>{
                    {"Private | /gpu-test/0/load/0 | GPU Core Load",90},
                    {"Private | /gpu-test/1/load/0 | GPU Core Load",20},
                    {"Private | /gpu-test/0/temperature/0 | GPU Core Temperature",k>=7?61:73}}};
                trend.Observe(dir,s);trend.Observe(dir,s);
            }
            var rows=DeviceTrend.Read(dir).ToArray();
            Check(rows.Length==52 && rows.All(x=>x.load==90 && !x.device.Contains("Private")),"bounded device cadence and identity");
            Check(DeviceTrend.Report(rows,t).Contains("温度升高"),"load matched temperature");
            foreach(var x in rows.Where(x=>x.value>70))x.load=55;
            Check(!DeviceTrend.Report(rows,t).Contains("温度升高"),"different load rejected");
        }finally{Directory.Delete(dir,true);}
        var counts=WeekStrip.Counts(m.facts,day);
        Check(counts[0].Sum()==6 && counts[1].Sum()==0,"week counts");
        if(ui)using(var page=new Dashboard(false,true)){
            var data=Review34Replay.Demo();
            using(var view=page.RecapWindow("",data.target,false,data)){
                view.Opacity=0;view.Show();Application.DoEvents();
                var btn=(Button)view.Controls.Find("zoomReview",true).Single();btn.PerformClick();
                Check(btn.Text.Contains("六分钟"),"zoom review");
            }
            using(var view=page.InsightsWindow("","",m,day,5)){
                view.Opacity=0;view.Show();Application.DoEvents();
                Check(view.Controls.Find("insightDetails",true).Single().Text.Contains("趋势"),"hardware tab");
            }
        }
    }
    internal static void Live(){
        int n=0;
        foreach(var g in GamePerformance.Sessions(Tracking.Rounds(Recorder.DefaultRoot,true)).Take(8)){
            if(g.Low(100)==null)continue;
            var counts=GamePulse.SlowCounts(g);
            if(counts!=null && counts.Sum()!=(g.Count+99)/100)throw new Exception("Live tails");
            n++;
        }
        Console.WriteLine("35 live games checked "+n);
    }
}
