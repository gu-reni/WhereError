using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Text;
using System.Web.Script.Serialization;

internal static class BootPerformance {
    const string Channel="Microsoft-Windows-Diagnostics-Performance/Operational";
    internal static string Read(DateTime boot){
        var end=boot.AddMinutes(5);
        Fact performance=null;
        try{
            performance=Analysis.Events(boot,end,"EventID=100 and Provider[@Name='Microsoft-Windows-Diagnostics-Performance']",4,Channel)
                .FirstOrDefault(e=>Matches(boot,e));
        }catch(System.Diagnostics.Eventing.Reader.EventLogException){}catch(UnauthorizedAccessException){}
        List<Fact> system=null;
        try{
            system=Analysis.Events(boot,end,"(Provider[@Name='Service Control Manager'] and (EventID=7000 or EventID=7001 or EventID=7009 or EventID=7011 or EventID=7022 or EventID=7023)) or (Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and EventID=1)",32);
        }catch(System.Diagnostics.Eventing.Reader.EventLogException){}catch(UnauthorizedAccessException){}
        return Describe(boot,performance,system);
    }
    static bool Matches(DateTime boot,Fact fact){
        DateTime start;
        return fact!=null && fact.id==100 && DateTime.TryParse(RunReports.Field(fact,"BootStartTime","BootStartTime"),
            CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out start) &&
            Math.Abs((start-boot).TotalSeconds)<=60;
    }
    static string Duration(Fact e,string name){
        int ms;
        return int.TryParse(RunReports.Field(e,name,name),out ms) && ms>0 && ms<=86400000?(ms/1000.0).ToString("0.###")+" 秒":"未知";
    }
    internal static string Describe(DateTime boot,Fact performance,List<Fact> system){
        var text=new StringBuilder("本次开机　"+RunReports.Stamp(boot)).AppendLine();
        if(Matches(boot,performance)){
            text.AppendLine("Windows 启动性能事件 100　总计 "+Duration(performance,"BootTime")+
                "　主路径 "+Duration(performance,"MainPathBootTime")+"　启动后阶段 "+Duration(performance,"BootPostBootTime"));
            text.AppendLine("登录相关分段　用户配置文件 "+Duration(performance,"BootUserProfileProcessingTime")+
                "　桌面初始化 "+Duration(performance,"BootExplorerInitTime")+"。分段可能重叠。");
        }else text.AppendLine("没有匹配本次开机的 Windows 启动性能事件，开机与登录耗时未知。");
        if(system==null)return text.Append("系统服务事件无法读取。").ToString();
        var wake=system.Where(e=>e.provider=="Microsoft-Windows-Power-Troubleshooter" && e.id==1)
            .Select(e=>e.time).DefaultIfEmpty(DateTime.MaxValue).Min();
        if(wake!=DateTime.MaxValue)text.AppendLine("已将 "+RunReports.Stamp(wake)+" 起的唤醒时段排除。");
        var failures=system.Where(e=>e.provider=="Service Control Manager" && e.time>=boot && e.time<boot.AddMinutes(5) &&
            e.time<wake && new[]{7000,7001,7009,7011,7022,7023}.Contains(e.id)).OrderBy(e=>e.time).ToArray();
        text.AppendLine("开机后五分钟内的后台服务异常记录　"+failures.Length+" 条"+(system.Count==32?"（查询已达上限）":""));
        foreach(var f in failures.Take(8)){
            string service=f.id==7009 || f.id==7011?RunReports.Field(f,"param2","1"):RunReports.Field(f,"param1","0");
            text.AppendLine(RunReports.Stamp(f.time)+"　"+(f.id==7009 || f.id==7011?"服务超时":"服务异常")+"　"+service+"　事件 "+f.id);
        }
        return text.Append("事件时间相近不能证明某个服务拖慢开机。").ToString();
    }
}

// One small session history, updated on the report worker. No raw snapshots or new polling.
internal sealed class DesktopHistory {
    readonly string root,path,bootFile;
    readonly DateTime boot;
    readonly Queue<PressureWindow> pending=new Queue<PressureWindow>();
    PressureWindow latest;
    string startup,referenceData;
    bool dropped;
    internal const string Heading="性能观测窗口";
    static string Folder(string root,DateTime boot){return Path.Combine(root,"sessions",Recorder.BootKey(boot));}
    internal static string Startup(string root,DateTime boot){return Path.Combine(Folder(root,boot),"startup.cache");}
    internal DesktopHistory(string root,DateTime boot){
        this.root=root;this.boot=boot;
        path=Path.Combine(Folder(root,boot),"pressure.cache");bootFile=Startup(root,boot);
    }
    internal void Observe(TrafficWindow w,long now){
        if(w==null)return;
        lock(pending){
            if(startup==null && w.bootSummary!=null)startup=w.bootSummary;
            var p=w.pressure;
            if(p==null || p.at>now || now-p.at>45*TimeSpan.TicksPerSecond || (latest!=null && p.at<=latest.at))return;
            latest=p;
            if(w.referenceData!=null && w.referenceData.Length<=128*1024)referenceData=w.referenceData;
            if(string.IsNullOrEmpty(p.kind))return;
            if(pending.Count==8){pending.Dequeue();dropped=true;}
            pending.Enqueue(p);
        }
    }
    internal void Save(){
        string snapshot;
        lock(pending)snapshot=referenceData;
        if(snapshot!=null){
            RunReports.Write(Path.Combine(root,PerformanceBaseline.FileName),snapshot);
            lock(pending)if(referenceData==snapshot)referenceData=null;
        }
        string summary;
        lock(pending)summary=startup;
        if(!string.IsNullOrEmpty(summary)){
            if(!File.Exists(bootFile))RunReports.Write(bootFile,summary);
            lock(pending)startup="";
        }
        lock(pending)if(pending.Count==0)return;
        var rows=Rows();
        PressureWindow[] batch;
        lock(pending)batch=pending.ToArray();
        foreach(var item in batch){
            rows.RemoveAll(p=>p.since==item.since && p.kind==item.kind);
            rows.Insert(0,item);
        }
        RunReports.Write(path,new JavaScriptSerializer().Serialize(rows.Take(32).ToArray()));
        lock(pending)while(pending.Count>0 && pending.Peek().at<=batch.Last().at)pending.Dequeue();
    }
    internal string Current(long now){
        lock(pending){
            if(latest==null || now-latest.at>60*TimeSpan.TicksPerSecond)return "等待有效性能窗口，缺少读数时无法判断。";
            return Describe(latest)+(dropped?"\r\n部分历史窗口因积压未归档。":"");
        }
    }
    static string Describe(PressureWindow w){
        return RunReports.Stamp(new DateTime(w.at,DateTimeKind.Utc))+"　"+
            (string.IsNullOrEmpty(w.kind)?"":w.kind+"　窗口跨度 "+(w.at-w.since)/TimeSpan.TicksPerSecond+" 秒（间歇采样）\r\n")+
            w.readings+"\r\n"+w.context;
    }
    List<PressureWindow> Rows(){
        if(File.Exists(path) && new FileInfo(path).Length<=256*1024)try{
            var rows=new JavaScriptSerializer().Deserialize<List<PressureWindow>>(RunReports.Read(path));
            if(rows!=null)return rows.Where(p=>p!=null && p.since>=boot.Ticks && p.at>=p.since && p.at<=DateTime.MaxValue.Ticks).Take(32).ToList();
        }catch(ArgumentException){}catch(InvalidOperationException){}
        return new List<PressureWindow>();
    }
    static string Hangs(PressureWindow p,IEnumerable<ProblemFact> facts){
        return string.Join("、",facts.Where(f=>f.kind=="软件无响应" && f.occurred>=p.since && f.occurred<=p.at).Select(f=>f.app).Distinct().Take(4));
    }
    internal void Include(RecentProblems index){
        var hangs=index.facts.Where(f=>f.kind=="软件无响应" && index.Choice(f)!="hide").ToArray();
        foreach(var p in Rows()){
            string apps=Hangs(p,hangs);
            if(p.kind==DesktopPressure.Loaded && apps=="")continue;
            string key=ProblemFact.Hash("performance",Recorder.BootKey(boot),p.since.ToString(),p.kind);
            index.facts.Add(new ProblemFact{key=key,incident=key,kind=p.kind,app="Windows",version="",identity="",signature="",
                occurred=p.at,found=p.at,boot=Recorder.BootKey(boot),source="性能观测　"+p.readings,
                original=Describe(p)+(apps==""?"":"\r\n同期无响应　"+apps),
                gap=(apps==""?"":"同期无响应　"+apps+"。")+"窗口间为间歇采样，不能认定单个进程是原因。"});
        }
        ResourceGrowth.Include(root,index);
    }
    internal string View(IEnumerable<ProblemFact> facts){
        var b=new StringBuilder("最近一次观测").AppendLine();
        string current=Path.Combine(root,RunReports.CurrentName);
        if(File.Exists(current)){
            string raw=RunReports.Read(current);
            int at=raw.IndexOf(Heading+"\r\n",StringComparison.Ordinal);
            if(at>=0 && File.GetLastWriteTimeUtc(current)>DateTime.UtcNow.AddSeconds(-75))
                b.AppendLine(raw.Substring(at+Heading.Length+2).Split(new[]{"\r\n\r\n"},StringSplitOptions.None)[0]);
            else b.AppendLine("当前记录未刷新，无法判断此刻的负载。");
        }else b.AppendLine("还没有本次运行报告。");
        string health=Path.Combine(root,Health.FileName);
        if(File.Exists(health) && File.GetLastWriteTimeUtc(health)>=boot){
            var trends=RunReports.Read(health).Split('\n').Skip(1).TakeWhile(s=>s.StartsWith("内存趋势　") || s.StartsWith("资源趋势　") || s.StartsWith("关注　")).Take(6);
            b.AppendLine().AppendLine("资源趋势（最近一次健康检查 "+RunReports.Stamp(File.GetLastWriteTimeUtc(health))+"）").AppendLine(string.Join("\r\n",trends.Select(s=>s.TrimEnd())));
        }
        b.AppendLine().AppendLine("进程资源增长记录（最近 24 条）").AppendLine(ResourceGrowth.LimitText);
        var growth=facts.Where(f=>f.kind==ResourceGrowth.Kind).OrderByDescending(f=>f.occurred).ToArray();
        if(growth.Length==0)b.AppendLine("暂无已归档的持续增长。至少需要 11 个连续的分钟样本。");
        foreach(var entry in growth)b.AppendLine(entry.source);
        b.AppendLine().AppendLine("开机、登录与后台服务").AppendLine(File.Exists(bootFile)?RunReports.Read(bootFile):"等待本次开机五分钟后的日志核对，暂无分段数据。");
        b.AppendLine().AppendLine("本次开机的持续压力记录（最近 32 段）");
        var rows=Rows();
        if(rows.Count==0)b.AppendLine("没有归档的持续压力记录。采样缺口不能证明运行流畅。");
        foreach(var p in rows){
            b.AppendLine().AppendLine(Describe(p));
            string apps=Hangs(p,facts);
            if(apps!="")b.AppendLine("已加载记录中同期无响应　"+apps+"。时间接近不足以确定因果。");
        }
        return b.ToString();
    }
}
