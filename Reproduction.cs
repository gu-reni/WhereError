using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

// Recorder owns the request file. Sensor worker owns a separate bounded reservation log.
// No raw paths, executable names, PIDs, exception messages or version strings are persisted here.
internal sealed class Reproduction {
    internal const string Mode="复现追踪";
    const string Requests="reproduce.cache",Budget="reproduce-budget.cache";
    const long Second=TimeSpan.TicksPerSecond,Day=TimeSpan.TicksPerDay;
    internal sealed class Ticket {
        public string key,image,incident,file,prior,identity;
        public long at;
        public bool repeated,covered;
    }
    internal sealed class Turn {
        public string key,process;
        public long at;
    }
    static bool Digest(string s){
        return s!=null && s.Length==64 && s.All(c=>c>='0' && c<='9' || c>='A' && c<='F');
    }
    static List<T> Load<T>(string path) where T:class {
        if(!File.Exists(path))return new List<T>();
        if(new FileInfo(path).Length>65536)throw new InvalidDataException();
        var items=new JavaScriptSerializer{RecursionLimit=5,MaxJsonLength=65536}.Deserialize<List<T>>(RunReports.Read(path));
        if(items==null || items.Count>64 || items.Any(x=>x==null))throw new InvalidDataException();
        return items;
    }
    static string Key(ProblemFact f){
        if(f==null || !Digest(f.identity) || string.IsNullOrWhiteSpace(f.signature) ||
           (f.kind!="软件闪退" && f.kind!="软件无响应") || string.IsNullOrEmpty(f.version) || f.version=="0.0.0.0")return null;
        return ProblemFact.Hash(f.identity,f.version,f.kind,f.signature.ToUpperInvariant());
    }
    static bool Deleted(string root,string file){
        return !Digest(file) || File.Exists(Path.Combine(root,"reports",file+".deleted"));
    }
    static List<Ticket> Read(string root,long now){
        var items=Load<Ticket>(Path.Combine(root,Requests));
        items.RemoveAll(t=>t.at>now || t.at<=now-Day || !Digest(t.key) || !Digest(t.image) || !Digest(t.incident) || !Digest(t.file));
        return items;
    }
    static bool Wanted(string root,Ticket t){
        return t.repeated && !t.covered && !Deleted(root,t.file) && !Deleted(root,t.prior);
    }
    static string Image(string app){return ProblemFact.Hash(app.ToUpperInvariant());}
    internal static bool Covered(Sample s,long when){
        return s!=null && s.metrics!=null && s.utc<=when && s.utc>=when-5*Second &&
            s.sensorUtc<=s.utc && s.sensorUtc>=when-5*Second &&
            s.metrics.ContainsKey("CPU DPC %") && s.metrics.ContainsKey("CPU ISR %") &&
            s.metrics.ContainsKey("CPU load %") && s.metrics.ContainsKey("Memory load %");
    }
    // The common case needs no journal read beyond the report already being written.
    List<Ticket> tickets;
    bool changed;
    internal void Register(string root,ProblemFact f,bool covered,long now){
        string key=Key(f);
        if(key==null || !Digest(f.incident) || f.occurred<=now-Day || f.occurred>now || !f.app.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return;
        if(tickets==null)tickets=Read(root,now);
        var previous=tickets.FirstOrDefault(x=>x.key==key);
        if(previous!=null && (f.occurred-previous.at<5*Second || previous.incident==f.incident))return;
        bool repeat=previous!=null && previous.at>now-Day && !Deleted(root,previous.file);
        if(previous!=null)tickets.Remove(previous);
        tickets.Insert(0,new Ticket{key=key,identity=ProblemFact.Hash(f.identity,f.version),image=Image(f.app),incident=f.incident,at=f.occurred,covered=covered,
            file=ReportFiles.Id(root,f.path),prior=repeat?previous.file:null,repeated=repeat});
        if(tickets.Count>64)tickets.RemoveAt(64);
        changed=true;
    }
    internal void Save(string root){
        if(changed){
            RunReports.Write(Path.Combine(root,Requests),new JavaScriptSerializer().Serialize(tickets));
            changed=false;
        }
    }
    static List<Turn> ReadBudget(string root,long now){
        var list=Load<Turn>(Path.Combine(root,Budget));
        if(list.Any(x=>!Digest(x.key) || !Digest(x.process) || x.at<=0 || x.at>now))throw new InvalidDataException();
        list.RemoveAll(x=>now-x.at>=Day);
        return list;
    }
    // Each reservation lasts at most 20 s. A 2 min global cooldown and eight starts per
    // rolling hour leave margin under the shared 180 s/hour ceiling, including restarts.
    static bool Limited(List<Turn> turns,long now){
        return turns.Count(x=>now-x.at<TimeSpan.TicksPerHour)>=8 || turns.Any(x=>now-x.at<120*Second);
    }
    internal static string Status(string root,ProblemFact target=null){
        try{
            long now=DateTime.UtcNow.Ticks;
            string key=Key(target);
            if(target!=null && key==null)return "复现追踪　需要同程序、版本与故障签名的明确记录。";
            var list=Read(root,now).Where(x=>key==null || x.key==key).ToArray();
            var pending=list.Where(x=>Wanted(root,x)).ToArray();
            if(pending.Length==0){
                if(target!=null && list.Any(x=>x.repeated && x.covered))return "复现追踪　最近一次已覆盖系统负载和中断采样，无需追加。";
                return "复现追踪　暂无待追踪问题。24 小时内重复闪退或无响应且现场不全时自动启用。";
            }
            var turns=ReadBudget(root,now);
            var matching=turns.Where(x=>pending.Any(t=>t.key==x.key && t.at<=x.at)).ToArray();
            if(matching.Any(x=>now-x.at<20*Second))return "复现追踪　已触发短时增强，最长 20 秒，补采系统负载和中断占用。";
            if(pending.All(t=>matching.Count(x=>x.key==t.key)>=3))return "复现追踪　已达到本轮尝试上限，等待新的故障记录。";
            if(Limited(turns,now))return "复现追踪　处于冷却或本小时已达限额，保留常规记录。";
            return "复现追踪　"+pending.Length+" 项待观察，等待再次启动并切到前台。游戏和手动诊断优先。";
        }catch(Exception){return "复现追踪　状态暂不可用。";}
    }
    long checkedAt;
    DateTime revision;
    internal bool Start(string root,FrameScene scene,long now,Func<int,long,AppUsage.Entry> resolve){
        if(scene==null || scene.candidatePid<=0 || scene.candidateStart<=0 || scene.focusEpoch<scene.candidateStart ||
            scene.focusEpoch>scene.from || scene.from>=scene.to || now<scene.to || now-scene.to>Second*3 ||
            scene.deep || scene.automatic!=null || scene.rendering || scene.gameStart>0 || string.IsNullOrEmpty(scene.app))return false;
        try{
            var stamp=File.GetLastWriteTimeUtc(Path.Combine(root,Requests));
            if(tickets==null || stamp!=revision || now<checkedAt || now-checkedAt>Day){
                tickets=Read(root,now);revision=stamp;checkedAt=now;
            }
            if(!tickets.Any(x=>x.repeated && !x.covered && now-x.at<Day))return false;
            string image=Image(scene.app+".exe");
            var requests=tickets.Where(x=>x.image==image && x.at<scene.candidateStart && x.at>now-Day && Wanted(root,x)).ToList();
            if(requests.Count==0)return false;
            var turns=ReadBudget(root,now);
            if(Limited(turns,now))return false;
            string process=ProblemFact.Hash(image,scene.candidateStart.ToString(),scene.candidatePid.ToString());
            if(turns.Any(x=>x.process==process))return false;
            var active=resolve(scene.candidatePid,scene.focusEpoch);
            if(active==null || active.born!=scene.candidateStart)return false;
            foreach(var x in requests){
                if(x.identity!=ProblemFact.Hash(active.identity,active.version))continue;
                if(turns.Count(t=>t.key==x.key && t.at>=x.at)>=3)continue;
                turns.Add(new Turn{at=now,key=x.key,process=process});
                if(turns.Count>64)turns.RemoveAt(0);
                RunReports.Write(Path.Combine(root,Budget),new JavaScriptSerializer().Serialize(turns));
                scene.automatic=Mode;
                return true;
            }
        }catch(Exception){/* If identity, storage or budget cannot be verified, retain normal cadence. */}
        return false;
    }
}
