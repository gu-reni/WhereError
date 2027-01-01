using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

// A scene is a view of independent facts. It never changes the incident key or recurrence count.
internal sealed class IncidentScene {
    internal const string Pnp="Microsoft-Windows-Kernel-PnP/Configuration";
    const long Second=TimeSpan.TicksPerSecond;
    readonly ProblemFact selected;
    readonly RecentProblems index;
    readonly List<ProblemFact> candidates=new List<ProblemFact>();
    internal string note="";
    internal IncidentScene(RecentProblems index,ProblemFact selected){this.index=index;this.selected=selected;}
    internal static ProblemFact Event(Fact e,DateTime found,bool pnp){
        if(e.provider==null)return null;
        string id=e.provider+"/"+e.id+"/"+e.record;
        string key=ProblemFact.Hash(pnp?Pnp:"System",e.provider,e.id.ToString(),e.time.Ticks.ToString(),e.record.ToString());
        string kind,identity="",signature="",description="",gap="时间接近不能证明原因。";
        var device=DeviceEvidence.Read(e);
        if(pnp){
            if(device.bus=="" || (e.id!=410 && e.id!=411 && e.id!=420 && e.id!=400))return null;
            kind=device.bus+(e.id==411?" 启动失败":e.id==420?" 设备移除":e.id==410?" 设备启动":" 设备配置");
            identity=device.identity;
            if(e.id==411 && identity!="")signature=device.problem;
            if(e.id==420)gap+="移除也可能是正常拔插，不据此报告硬件故障。";
        }else{
            kind=Health.Describe(e).Split('　')[1];
            if(e.provider.Contains("WHEA")){
                description=FaultContext.Hardware(e);
                gap+="桥接设备或共享控制器的位置不能定位下游故障设备。";
            }
            if(FaultContext.Storage(e)){
                description=FaultContext.DiskKind(e.id);
                gap+="全机磁盘读延迟不能指认某个卷或应用。";
            }
        }
        if(device.bus!=""){
            description+=" "+device.label+(device.problem==""?"":"　问题码 "+device.problem);
            gap+=device.hint;
        }
        return new ProblemFact{key=key,incident=key,app="Windows",kind=kind,version="",signature=signature,identity=identity,
            occurred=e.time.Ticks,found=found.Ticks,boot="",links=id,source=e.provider+" / "+e.id+" / 记录号 "+e.record+"　"+description,
            original=RunReports.Stamp(e.time)+"  "+kind+"  "+id+"\r\n"+description+"\r\n"+
                (e.fields==null?"":string.Join("\r\n",e.fields.Select(p=>p.Key+"  "+p.Value))),gap=gap};
    }
    internal void Add(ProblemFact f){
        if(f==null || f.key==selected.key || f.incident==selected.incident || index.Choice(f)=="hide" ||
            Math.Abs(f.occurred-selected.occurred)>90*Second || f.timeBasis=="仅发现时间")return;
        candidates.Add(f);
    }
    internal static bool Referenced(ProblemFact a,ProblemFact b){
        if(string.IsNullOrEmpty(a.links) || string.IsNullOrEmpty(b.links))return false;
        if(a.app=="Windows" && b.app!="Windows")return Referenced(b,a);
        return b.app=="Windows" && a.app!="Windows" && a.occurred>=b.occurred && a.occurred-b.occurred<=60*Second &&
            a.links.Split('|').Contains(b.links);
    }
    static bool Boundary(ProblemFact f){
        return f.kind=="进入睡眠" || f.kind=="系统唤醒" || f.kind=="日志服务停止" || f.kind=="系统启动";
    }
    internal ProblemFact[] Rows(){
        if(selected.timeBasis=="仅发现时间")return new ProblemFact[0];
        long from=candidates.Where(f=>Boundary(f) && f.occurred<=selected.occurred).Select(f=>f.occurred).DefaultIfEmpty(0).Max();
        long to=candidates.Where(f=>Boundary(f) && f.occurred>selected.occurred).Select(f=>f.occurred).DefaultIfEmpty(long.MaxValue).Min();
        var rows=candidates.Where(f=>f.occurred>=from && f.occurred<=to && (f.occurred<to || Boundary(f)))
            .GroupBy(f=>f.incident).Select(g=>g.First()).OrderByDescending(f=>Referenced(selected,f))
            .ThenByDescending(f=>!string.IsNullOrEmpty(f.identity) && f.identity==selected.identity)
            .ThenByDescending(f=>Boundary(f))
            .ThenBy(f=>Math.Abs(f.occurred-selected.occurred)).Take(64).OrderBy(f=>f.occurred).ToArray();
        return rows;
    }
    internal string Relation(ProblemFact f){
        return f==selected?"本次问题":index.Detached(selected,f)?"已拆开":Referenced(selected,f)?"报告引用":Boundary(f)?"时段边界":
            !string.IsNullOrEmpty(selected.identity) && selected.identity==f.identity && selected.app=="Windows"?"同一设备实例":
            f.kind=="软件闪退" || f.kind=="软件无响应"?"独立事件":"同期线索";
    }
    internal string Label(ProblemFact f){
        return f.At.ToString("HH:mm:ss.fff")+"    "+Relation(f)+"    "+f.kind+"    "+f.app;
    }
    void Context(long time,string kind,string text){
        string key=ProblemFact.Hash("context",kind,time.ToString(),text);
        Add(new ProblemFact{key=key,incident=key,kind=kind,app="Windows",occurred=time,found=time,source=text,
            gap="记录只反映采样或发现时刻，不能直接确定原因。",original=text});
    }
    internal void Frames(IEnumerable<FrameScene> scenes){
        var valid=scenes.Where(s=>s.gameStart>0 && s.from>0 && s.to>s.from && s.state!="采集丢失" && s.state!="采集失败").ToArray();
        var prior=valid.Where(s=>s.to<=selected.occurred).OrderByDescending(s=>s.to).FirstOrDefault();
        if(prior==null)return;
        Context(prior.to,"标线前帧提交",prior.app+" · "+prior.state);
        var next=valid.Where(s=>s.from>=selected.occurred && s.gameStart==prior.gameStart && s.app==prior.app &&
            !candidates.Any(f=>Boundary(f) && f.occurred>=prior.to && f.occurred<=s.to)).OrderBy(s=>s.from).FirstOrDefault();
        if(next!=null)Context(next.to,"同进程再次提交帧",next.app+" · "+next.state+"。不代表画面已完全恢复。");
    }
    void ReadLog(Action read,string label){
        try{read();}
        catch(EventLogException){note+=label+"不可用。";}
        catch(UnauthorizedAccessException){note+=label+"读取受限。";}
        catch(IOException){note+=label+"缺失。";}
    }
    void Archived(){
        if(selected.path==null)return;
        string raw=selected.ReadOriginal();
        if(raw==null){note+="原报告已变化。";return;}
        if(selected.kind=="网络波动" || selected.kind=="游戏卡顿"){
            string detail=NetworkScene.Archive(raw);
            var m=Regex.Match(raw,@"(?m)^网络异常首轮　(.+)");
            DateTime when=SymptomReport.Time(m.Groups[1].Value);
            if(detail!="")Context(when==DateTime.MinValue?selected.occurred:when.ToUniversalTime().Ticks,"归档网络对照",detail);
        }
        if(string.IsNullOrEmpty(selected.links))return;
        foreach(Match m in Regex.Matches(raw,@"(?m)^(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)  (.+?)  (Display|Microsoft-Windows-WHEA-Logger|Microsoft-Windows-Resource-Exhaustion-Detector) / (\d+) / #(\d+)\r?$")){
            DateTime at=SymptomReport.Time(m.Groups[1].Value).ToUniversalTime();
            string link=m.Groups[3].Value+"/"+m.Groups[4].Value+"/"+m.Groups[5].Value;
            if(candidates.Concat(index.facts).Any(f=>f.app=="Windows" && f.links==link && Math.Abs(f.occurred-at.Ticks)<Second))continue;
            string key=ProblemFact.Hash("archive",at.Ticks.ToString(),link);
            var saved=new ProblemFact{key=key,incident=key,app="Windows",kind=m.Groups[2].Value,occurred=at.Ticks,
                found=selected.found,links=link,source=m.Value.TrimEnd(),gap="来自原报告的引用，当前未取得完整系统事件。"};
            Add(saved);
        }
    }
    internal void Load(string root,bool live){
        if(selected.timeBasis=="仅发现时间"){note="仅知下次启动发现时间，不把启动后的事件当作中断前现场。";return;}
        foreach(var f in index.facts)Add(f);
        var at=new DateTime(selected.occurred,DateTimeKind.Utc);
        DateTime from=at.AddSeconds(-90),to=at.AddSeconds(90),now=DateTime.UtcNow;
        if(live){
            ReadLog(()=>{
                var events=Analysis.Events(from,to,FaultContext.PowerFilter+" or (Provider[@Name='Microsoft-Windows-Kernel-General'] and EventID=12)",32);
                foreach(var e in events){
                    if(e.id==12)Context(e.time.Ticks,"系统启动","本次启动前后的记录分开显示。");
                    else Add(Event(e,now,false));
                }
            },"电源边界");
            ReadLog(()=>{
                var events=Analysis.Events(from,to,Health.EventFilter,65);
                if(events.Count>64)note+="系统日志已截断。";
                foreach(var e in events.Where(e=>e.id!=7045).Take(64))Add(Event(e,now,false));
            },"系统事件");
            ReadLog(()=>{
                foreach(var e in Analysis.Events(from,to,"EventID=400 or EventID=410 or EventID=411 or EventID=420",48,Pnp))
                    Add(Event(e,now,true));
            },"USB 日志");
        }
        ReadLog(Archived,"归档现场");
        ReadLog(()=>{
            foreach(var row in Health.Load(root,Health.Changes).Split('\n').Take(300)){
                DateTime t=SymptomReport.Time(row);
                if(t!=DateTime.MinValue)Context(t.ToUniversalTime().Ticks,"驱动快照变化",row.Trim()+"。首次观测不等于安装时间。");
            }
        },"驱动快照");
        ReadLog(()=>{
            var rows=Health.Load(root,NetworkMonitor.ReportName).Split('\n').Where(s=>s.Contains("  网关 ") && s.Contains(" / 公网 A "))
                .Select(s=>new{time=SymptomReport.Time(s),text=s}).Where(x=>x.time!=DateTime.MinValue && Math.Abs((x.time.ToUniversalTime()-at).TotalSeconds)<=15)
                .OrderBy(x=>Math.Abs((x.time.ToUniversalTime()-at).TotalSeconds)).Take(3);
            foreach(var row in rows){
                string hint=NetworkScene.Explain(row.text);
                Context(row.time.ToUniversalTime().Ticks,"网关与公网探测",row.text.Trim()+"。"+hint+"公共探测不能确认单个应用或远端服务故障。");
            }
        },"网络探测");
        ReadLog(()=>{
            string dir=SymptomReport.Session(root,at);
            if(dir==null)return;
            var scenes=new List<FrameScene>();
            StutterReports.ReadWindow(from,to,dir,null,scenes);
            Frames(scenes);
        },"帧记录");
    }
}
