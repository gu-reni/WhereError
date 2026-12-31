using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal static class RecurringPatternsReplay {
    static void Check(bool pass,string label){
        if(!pass)throw new Exception("Patterns: "+label);
        Console.WriteLine("PASS patterns "+label);
    }
    static readonly DateTime Boot=new DateTime(2026,1,2,8,0,0,DateTimeKind.Utc);
    static readonly string Identity=ProblemFact.Identity(@"C:\Apps\Demo.exe","Demo.exe");
    static ProblemFact Fact(string id,DateTime at,string game=null){
        var key=ProblemFact.Hash(id);
        return new ProblemFact{key=key,incident=key,kind=game==null?"软件闪退":"游戏卡顿",
            path=game,app=game==null?"Demo.exe":"Demo",boot=Recorder.BootKey(Boot),identity=Identity,version="1.0.0.0",
            signature="0x1234 · Demo",occurred=at.Ticks};
    }
    static FrameScene Scene(DateTime at){
        return new FrameScene{app="Demo",from=at.AddSeconds(-4).Ticks,to=at.Ticks,focusSince=Boot.Ticks,
            state="桌面程序，未判定游戏帧间隔",mode=Tracking.Normal};
    }
    static void Desktop(string dir){
        string path=Path.Combine(Directory.CreateDirectory(Path.Combine(dir,"sessions",Recorder.BootKey(Boot))).FullName,"test.log");
        var data=new RecentProblems(dir);
        var usage=new AppUsage.Entry{identity=Identity,version="1.0.0.0",born=Boot.Ticks};
        using(var writer=new StreamWriter(path,false,Recorder.Utf8)){
            writer.WriteLine("invalid");
            for(int i=1;i<=20;i++){
                bool fail=i>=15;
                DateTime at=Boot.AddSeconds(i*30);
                var scene=Scene(at);
                var values=new Dictionary<string,double>{{"Memory load %",fail?97:10},{"CPU load %",99}};
                if(i>=15 && i%2==1)data.facts.Add(Fact(i.ToString(),at.AddSeconds(4)));
                if(i==14)scene.mode=Tracking.Deep;
                if(i==13)scene.state="采集丢失";
                if(i==18)values["Memory commit %"]=99;
                var sample=new Sample{utc=at.AddSeconds(2).Ticks,metrics=values,scene=scene};
                AppUsage.Append(dir,usage,scene.from,scene.to);
                writer.WriteLine(Recorder.Encode(sample));
                if(i==19)writer.WriteLine(Recorder.Encode(sample));
            }
        }
        var target=data.facts.Last();
        data.facts.Add(Fact("near",new DateTime(target.occurred+TimeSpan.TicksPerSecond,DateTimeKind.Utc)));
        var mismatch=Fact("wrong",Boot.AddSeconds(18*30+3));mismatch.version="2.0";
        data.facts.Add(mismatch);
        var duplicate=Fact("duplicate",Boot.AddSeconds(17*30+4));
        duplicate.incident=data.facts[1].incident;
        data.facts.Add(duplicate);
        Func<string> view=()=>RecurringPatterns.View(dir,dir,data,target);
        string text=view();
        Check(text.Contains("独立故障 3 次") && text.Contains("故障 3/3　对照 0/11"),"software deduplication, valid foreground coverage and separate capture modes");
        Check(text.Contains("优先核对　物理内存") && !text.Contains("优先核对　CPU"),"common baseline suppresses false attribution");
        Check(text.Contains("内存提交率 ≥ 90%　故障 未知") && text.Contains("不能证明因果"),"missing metric excluded");
        data.skipped=1;
        Check(!view().Contains("优先核对"),"partially loaded report set blocks advice");
        data.skipped=0;
        string changes=Path.Combine(dir,"followup.tsv");
        Tracking.Repair(Followup.Key(target,true),Boot.AddSeconds(480),"调整设置","open",changes);
        Check(view().Contains("手动变更") && view().Contains("独立故障 2 次") && !view().Contains("优先核对"),"software change separates samples");
        File.Delete(changes);
        data.Set(data.facts[0],"split");
        Check(view().Contains("数据不足") && !view().Contains("优先核对"),"split event not counted");
        data.Set(data.facts[1],"hide");data.Set(duplicate,"hide");
        Check(view().Contains("独立故障 1 次"),"hidden evidence excluded");
        target.signature="";
        Check(view().Contains("签名或开机标识不足"),"weak signature not joined");
        target.signature=mismatch.signature;target.version="9.0";
        Check(view().Contains("没有同程序同版本"),"version mismatch excludes baseline");
    }
    static void Game(string dir){
        string game="2026-01-02_08-00-00_游戏会话_128_"+Boot.Ticks+"_自动卡顿线索.txt";
        var data=new RecentProblems(dir);
        for(int i=1;i<=25;i++){
            DateTime at=Boot.AddSeconds(i*90);
            var scene=Scene(at);
            scene.gameStart=Boot.Ticks;scene.mode=Tracking.Game;scene.pagingState=1;
            scene.state=i>=16?"已采样，发现帧异常":"已采样，未发现帧异常";
            if(i>=16)data.facts.Add(Fact("game"+i,at.AddSeconds(-2),game));
            scene.peakMs=i>=16?200:15;scene.concentrated=i>=16;
            scene.intervalsUs=new[]{480,8333,9748};
            if(i==1)scene.gameStart--;
            if(i==2)scene.mode=Tracking.Burst;
            if(i==3)scene.state=ProcessTraffic.Short;
            if(i==4)scene.pagingState=2;
            if(i==5)scene.intervalsUs=null;
            Tracking.Record(dir,scene);
            if(i==16)Tracking.Record(dir,scene);
        }
        var target=data.facts.Last();
        Func<string> view=()=>RecurringPatterns.View(dir,dir,data,target);
        var text=view();
        Check(text.Contains("优先核对　集中缺页") && text.Contains("故障 10/10　对照 0/10"),"same game process and mode, short pauses and absent paging excluded");
        string changes=Path.Combine(dir,"repairs.tsv");
        Tracking.Repair("Demo",Boot.AddSeconds(24*90+10).ToLocalTime(),"画质","待验证",changes);
        Check(view().Contains("同一变更阶段") && !view().Contains("优先核对"),"game repair time separates sessions");
        File.Delete(changes);
        data.Set(data.facts.First(),"hide");
        Check(view().Contains("独立故障 9 次") && !view().Contains("优先核对"),"minimum ten game cases");
        target.path="Demo.txt";
        Check(view().Contains("会话缺少可靠"),"same name alone is insufficient");
    }
    internal static void Run(bool ui){
        var dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE-pattern-"+Guid.NewGuid())).FullName;
        try{
            Desktop(dir);
            Game(Directory.CreateDirectory(Path.Combine(dir,"game")).FullName);
        }finally{Directory.Delete(dir,true);}
    }
}
