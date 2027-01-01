using System;
using System.IO;
using System.Collections.Generic;

internal static class ReproductionReplay {
    const long Sec=TimeSpan.TicksPerSecond;
    static void Check(bool ok,string hint){
        if(!ok)throw new Exception("复现追踪 "+hint);
    }
    static ProblemFact Fault(string root,long at,int id,string app="Editor"){
        return new ProblemFact{identity=ProblemFact.Hash(app),version="1.2.3.4",app=app+".exe",kind="软件闪退",
            path=Path.Combine(root,"reports",app+id+".txt"),signature="c0000005 · m.dll",occurred=at,incident=ProblemFact.Hash(id.ToString())};
    }
    static FrameScene Scene(long t,string app="Editor"){
        return new FrameScene{candidatePid=1,candidateStart=t-30*Sec,app=app,focusEpoch=t-12*Sec,from=t-4*Sec,to=t};
    }
    static bool Attempt(string root,FrameScene scene,string version="1.2.3.4",string exe=null,long delta=0){
        return new Reproduction().Start(root,scene,scene.to,(id,since)=>
            new AppUsage.Entry{identity=ProblemFact.Hash(exe??scene.app),version=version,born=scene.candidateStart+delta});
    }
    static void Pair(string root,long t,string app){
        var w=new Reproduction();
        w.Register(root,Fault(root,t-90*Sec,1,app),false,t);
        w.Register(root,Fault(root,t-50*Sec,2,app),false,t);
        w.Save(root);
    }
    static void Archive(string root,long t){
        var boot=new DateTime(t-600*Sec,DateTimeKind.Utc);
        var reports=new RunReports(root,boot);
        reports.Initialize();
        Action<int> add=i=>reports.Add(new Fact{provider="Application Error",id=1000,record=i+1,
            time=new DateTime(t-(2-i)*60*Sec,DateTimeKind.Utc),fields=new Dictionary<string,string>{
                {"AppName","Editor.exe"},{"AppVersion","1.2.3.4"},{"ModuleName","m.dll"},{"ExceptionCode","c0000005"},{"AppPath",@"C:\Test\Editor.exe"}}},new List<Fact>());
        add(0);add(1);reports.Render(DateTime.UtcNow,"");
        Check(Reproduction.Status(root).Contains("1 项待观察"),"实际归档");
        var full=new Sample{utc=t-2*Sec,sensorUtc=t-3*Sec,metrics=new Dictionary<string,double>{
            {"CPU DPC %",0},{"CPU ISR %",0},{"CPU load %",5},{"Memory load %",28}}};
        var latest=new Sample{utc=t-Sec,metrics=new Dictionary<string,double>{{"CPU load %",6}}};
        File.WriteAllLines(Path.Combine(root,"sessions",Recorder.BootKey(boot),full.utc+"-sample.log"),
            new[]{Recorder.Encode(full),Recorder.Encode(latest)});
        add(2);reports.Render(DateTime.UtcNow,"");
        Check(Reproduction.Status(root).Contains("暂无待追踪"),"后续普通采样不遮盖完整现场");
    }
    internal static void Live(){
        string root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WhereError-repro-live-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            using(var p=System.Diagnostics.Process.GetCurrentProcess()){
                long now=DateTime.UtcNow.Ticks;
                var entry=AppUsage.Resolve(p.Id,now);
                Check(entry!=null,"宿主进程身份");
                var w=new Reproduction();
                for(int i=0;i<2;i++){
                    var f=Fault(root,entry.born-(2-i)*10*Sec,i,p.ProcessName);
                    f.identity=entry.identity;f.version=entry.version;
                    w.Register(root,f,false,now);
                }
                w.Save(root);
                var s=Scene(now,p.ProcessName);
                s.candidatePid=p.Id;s.candidateStart=s.focusEpoch=s.from=entry.born;
                Check(new Reproduction().Start(root,s,now,AppUsage.Resolve),"真实 PID 与版本匹配");
                var metrics=new Dictionary<string,double>();
                Hardware.ResetInterrupts();
                Hardware.Sample(metrics);Hardware.Interrupts(metrics);
                System.Threading.Thread.Sleep(2000);
                Hardware.Sample(metrics);Hardware.Interrupts(metrics);
                long at=DateTime.UtcNow.Ticks;
                Check(Reproduction.Covered(new Sample{utc=at,sensorUtc=at,metrics=metrics},at),"真实中断与系统采样");
                Hardware.ResetInterrupts();
            }
        }finally{Directory.Delete(root,true);}
    }
    internal static void Run(bool ui){
        var root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WhereError-repro-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            Directory.CreateDirectory(Path.Combine(root,"reports"));
            long t=DateTime.UtcNow.AddHours(-2).Ticks;
            var f=Fault(root,t-90*Sec,1);
            var w=new Reproduction();
            w.Register(root,f,false,t);
            w.Register(root,Fault(root,t-80*Sec,1),false,t);
            w.Save(root);
            Check(!Attempt(root,Scene(t)),"单次或重复报告");
            var b=Fault(root,t-50*Sec,2);
            w.Register(root,b,false,t);
            w.Register(root,Fault(root,t-48*Sec,3),false,t);
            w.Save(root);
            Check(Reproduction.Status(root,b).Contains("1 项待观察"),"待观察");
            string data=RunReports.Read(Path.Combine(root,"reproduce.cache"));
            Check(!data.Contains("Editor") && !data.Contains("1.2.3.4") && !data.Contains("m.dll"),"请求脱敏");
            var s=Scene(t);s.gameStart=t;Check(!Attempt(root,s),"游戏");
            s=Scene(t);s.deep=true;Check(!Attempt(root,s),"手动");
            s=Scene(t);s.rendering=true;Check(!Attempt(root,s),"渲染");
            s=Scene(t);s.automatic=AutoMonitor.Burst;Check(!Attempt(root,s),"异常增强优先");
            s=Scene(t);s.focusEpoch=0;Check(!Attempt(root,s),"前台不明");
            s=Scene(t);s.candidateStart=b.occurred;Check(!Attempt(root,s),"启动先后");
            Check(!Attempt(root,Scene(t),"1.2.3.5") && !Attempt(root,Scene(t),exe:"different") && !Attempt(root,Scene(t),delta:1),"版本、路径和 PID 复用");
            Check(!Attempt(root,Scene(t+TimeSpan.TicksPerDay)),"过期");
            s=Scene(t);
            Check(Attempt(root,s) && s.automatic==Reproduction.Mode && AutoMonitor.Active(s,t+19*Sec) && !AutoMonitor.Active(s,t+20*Sec),"增强期限");
            Check(!Attempt(root,Scene(t+119*Sec)),"跨重启冷却");
            s=Scene(t+121*Sec);s.candidateStart=t-30*Sec;Check(!Attempt(root,s),"同进程限一次");
            Check(Attempt(root,Scene(t+121*Sec)) && Attempt(root,Scene(t+242*Sec)) && !Attempt(root,Scene(t+363*Sec)),"每轮限三次");
            var a=new Sample{utc=t,sensorUtc=t,metrics=new Dictionary<string,double>{
                {"CPU DPC %",0},{"CPU ISR %",0},{"CPU load %",5},{"Memory load %",28}}};
            Check(Reproduction.Covered(a,t),"补齐现场");
            a.sensorUtc=t-6*Sec;Check(!Reproduction.Covered(a,t),"旧传感器样本");
            a.sensorUtc=t;a.metrics.Remove("CPU ISR %");Check(!Reproduction.Covered(a,t),"中断缺失");
            w.Register(root,Fault(root,t+400*Sec,4),true,t+400*Sec);w.Save(root);
            Check(!Attempt(root,Scene(t+500*Sec)) && Reproduction.Status(root,b).Contains("无需追加"),"证据齐全退出");
            Pair(root,t,"Other");
            File.WriteAllText(Path.Combine(root,"reports",ReportFiles.Id(root,Fault(root,t,1,"Other").path)+".deleted"),"");
            Check(!Attempt(root,Scene(t+500*Sec,"Other")),"删除撤销");
            string other=Directory.CreateDirectory(Path.Combine(root,"rate")).FullName;
            for(int i=0;i<9;i++){
                string name="Test"+i;
                Pair(other,t,name);
                Check(Attempt(other,Scene(t+i*121*Sec,name))==(i<8),"小时预算 "+i);
            }
            Check(Attempt(other,Scene(t+3601*Sec,"Test8")),"滚动恢复");
            File.WriteAllText(Path.Combine(other,"reproduce-budget.cache"),"[null]");
            Check(!Attempt(other,Scene(t+3800*Sec,"Test8")),"损坏预算");
            Archive(Path.Combine(root,"archive"),t);
        }finally{Directory.Delete(root,true);}
    }
}
