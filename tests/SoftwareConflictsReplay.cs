using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Counter=ProcessComparison.Counter;

internal static class SoftwareConflictsReplay {
    static readonly DateTime Boot=new DateTime(2026,1,2,8,0,0,DateTimeKind.Utc);
    static readonly string Identity=ProblemFact.Identity(@"C:\Apps\Demo.exe","Demo.exe");
    const string Cache="coactivity.cache";
    static void Check(bool pass,string label){
        if(!pass)throw new Exception("Conflict: "+label);
        Console.WriteLine("PASS conflict "+label);
    }
    static Counter ProcessRow(string name,int session){
        return new Counter{name=name,born=Boot.ToFileTimeUtc(),session=session};
    }
    static ProblemFact Fact(DateTime at,string name){
        var key=ProblemFact.Hash(at.Ticks.ToString(),name);
        return new ProblemFact{app=name,incident=key,key=key,occurred=at.Ticks,kind="软件闪退",signature="DemoModule",
            boot=Recorder.BootKey(Boot),identity=Identity,version="1.0.0.0"};
    }
    static void Probe(string dir,int session){
        var facts=new RecentProblems(dir);
        var usage=new AppUsage.Entry{born=Boot.Ticks,identity=Identity,version="1.0.0.0"};
        var sessionDir=Directory.CreateDirectory(Path.Combine(dir,"sessions",Recorder.BootKey(Boot)));
        var path=Path.Combine(dir,Cache);
        var rows=new Dictionary<int,Counter>{
            {1,ProcessRow("Demo.exe",session)},{2,ProcessRow("Baseline.exe",session)},
            {3,ProcessRow("Service.exe",0)},{4,ProcessRow("Other.exe",session+1)}
        };
        int latest=0;
        using(var writer=new StreamWriter(Path.Combine(sessionDir.FullName,"samples.log"),false,Recorder.Utf8)){
            for(int i=1;i<=22;i++){
                DateTime t=Boot.AddMinutes(i);
                bool bad=i==16 || i==19 || i==22;
                if(bad){
                    rows[5]=ProcessRow("Overlay.exe",session);
                    rows[6]=ProcessRow("Overlay.exe",session);
                    latest=facts.facts.Count;facts.facts.Add(Fact(t.AddSeconds(4),"Demo.exe"));
                }else{rows.Remove(5);rows.Remove(6);}
                if(i==2)rows[1].born=Boot.AddSeconds(1).ToFileTimeUtc();
                else rows[1].born=Boot.ToFileTimeUtc();
                if(i!=4)SoftwareConflicts.Observe(dir,t.AddSeconds(-5).Ticks,rows);
                var scene=new FrameScene{app="Demo",mode=Tracking.Normal,from=t.AddSeconds(-4).Ticks,to=t.Ticks,
                    focusSince=Boot.Ticks,state="桌面程序，未判定游戏帧间隔"};
                writer.WriteLine(Recorder.Encode(new Sample{utc=t.AddSeconds(2).Ticks,scene=scene}));
                AppUsage.Append(dir,usage,scene.from,scene.to);
                if(!bad){
                    scene.from+=30*TimeSpan.TicksPerSecond;scene.to+=30*TimeSpan.TicksPerSecond;
                    writer.WriteLine(Recorder.Encode(new Sample{utc=t.AddSeconds(32).Ticks,scene=scene}));
                    AppUsage.Append(dir,usage,scene.from,scene.to);
                }
            }
        }
        var target=facts.facts[latest];
        foreach(var name in new[]{"Baseline.exe","Overlay.exe","Other.exe","Service.exe"}){
            var candidate=Fact(Boot,name);candidate.identity=ProblemFact.Hash(name);facts.facts.Add(candidate);
        }
        var bytes=File.ReadAllBytes(path);
        Check(!Recorder.Utf8.GetString(bytes).Contains("Overlay.exe") && bytes.Length<8192,"local bounded digest without process names");
        Func<string> read=()=>SoftwareConflicts.View(dir,dir,facts,target);
        var text=read();
        Check(text.Contains("Overlay.exe　故障 3/3　对照 0/17"),"same session, no birth mismatch or gap, multi-process app counted once");
        Check(text.Contains("不能证明软件冲突") && !text.Contains("Baseline.exe") && !text.Contains("Other.exe") && !text.Contains("Service.exe"),
            "common controls, system and other session suppressed");
        facts.skipped=1;
        Check(!read().Contains("Overlay.exe"),"partial load blocks recommendation");
        facts.skipped=0;
        facts.Set(facts.facts[0],"hide");
        Check(!read().Contains("Overlay.exe"),"excluded incident withheld");
        facts.Set(facts.facts[0],"");
        facts.Set(facts.facts[0],"split");
        Check(!read().Contains("Overlay.exe"),"split incident withheld");
        facts.Set(facts.facts[0],"");
        target.signature="";
        Check(read().Contains("数据不足"),"weak identity excluded");
        target.signature="DemoModule";
        bytes[bytes.Length-1]^=1;
        File.WriteAllBytes(path,bytes);
        Check(!read().Contains("Overlay.exe"),"damaged minute not counted");
        File.WriteAllBytes(path,new byte[1024*1024]);
        SoftwareConflicts.Observe(dir,Boot.AddHours(1).Ticks,rows);
        Check(new FileInfo(path).Length<8192 && new FileInfo(path+".previous").Length==1024*1024,"rotate at byte cap");
    }
    static void Game(string dir,int session){
        var data=new RecentProblems(dir);
        string path="2026-01-02_08-00-00_游戏会话_128_"+Boot.Ticks+"_自动卡顿线索.txt";
        var rows=new Dictionary<int,Counter>{{1,ProcessRow("Demo.exe",session)}};
        data.facts.Add(Fact(Boot,"Auxiliary.exe"));
        for(int i=1;i<=20;i++){
            DateTime t=Boot.AddMinutes(i*2);
            if(i>10){
                rows[2]=ProcessRow("Auxiliary.exe",session);
                var fact=Fact(t.AddSeconds(-2),"Demo");
                fact.path=path;fact.kind="游戏卡顿";data.facts.Add(fact);
            }
            Tracking.Record(dir,new FrameScene{app="Demo",from=t.AddSeconds(-4).Ticks,to=t.Ticks,focusSince=Boot.Ticks,
                gameStart=Boot.Ticks,mode=Tracking.Game,peakMs=i>10?160:15,intervalsUs=new[]{480,8333,9748},
                state=i>10?"已采样，发现帧异常":"已采样，未发现帧异常"});
            SoftwareConflicts.Observe(dir,t.AddSeconds(-10).Ticks,rows);
        }
        var target=data.facts.Last();
        Func<string> read=()=>SoftwareConflicts.View(dir,dir,data,target);
        Check(read().Contains("Auxiliary.exe　故障 10/10　对照 0/10"),"game process creation time and common sampling mode");
        Tracking.Repair("Demo",Boot.AddMinutes(28).ToLocalTime(),"画质","待验证",Path.Combine(dir,"repairs.tsv"));
        Check(!read().Contains("Auxiliary.exe"),"do not cross a manual game repair");
    }
    internal static void Live(){
        string root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE-coactive-"+Guid.NewGuid())).FullName;
        try{
            using(var self=Process.GetCurrentProcess()){
                var counters=ProcessComparison.Snapshot();
                var row=counters[self.Id];
                Check(row.session==self.SessionId && DateTime.FromFileTimeUtc(row.born)==self.StartTime.ToUniversalTime(),
                    "live process creation time and session");
                SoftwareConflicts.Observe(root,DateTime.UtcNow.Ticks,counters);
                long size=new FileInfo(Path.Combine(root,Cache)).Length;
                Console.WriteLine("Real co-activity bytes/minute "+size);
                Check(size>48 && size<=8240,"real one-minute append bounded");
            }
        }finally{Directory.Delete(root,true);}
    }
    internal static void Run(bool ui){
        var root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE-conflict-"+Guid.NewGuid())).FullName;
        try{
            using(var self=Process.GetCurrentProcess()){
                Probe(root,self.SessionId);
                Game(Directory.CreateDirectory(Path.Combine(root,"game")).FullName,self.SessionId);
            }
        }finally{Directory.Delete(root,true);}
    }
}
