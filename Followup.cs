using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

// Built on demand from the visible incident set. Only explicit user marks are persisted.
internal sealed partial class Followup {
    internal sealed class Change {
        internal DateTime utc;
        internal string label,version;
        internal bool resolved,manual;
        public override string ToString(){return utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")+"　"+label;}
    }
    internal readonly List<Change> items=new List<Change>();
    readonly ProblemFact target;
    readonly ProblemFact[] related;
    readonly bool specific;
    readonly string path,key;
    readonly List<DateTime> starts=new List<DateTime>();
    AppUsage.Entry[] usage=new AppUsage.Entry[0];
    Tracking.Round[] rounds;
    Tracking.Mark[] marks;
    string warning;
    readonly bool incomplete;
    internal static bool Specific(RecentProblems index,ProblemFact f){
        return !string.IsNullOrEmpty(f.identity) && !string.IsNullOrEmpty(f.signature) && index.Choice(f)=="";
    }
    internal static string Key(ProblemFact f,bool strong){
        return strong?ProblemFact.Hash(f.kind,f.identity,f.version,f.signature.ToUpperInvariant()):ProblemFact.Hash("single",f.key);
    }
    internal Followup(RecentProblems index,ProblemFact f,string folder){
        target=f;
        specific=Specific(index,f);
        key=Key(f,specific);
        path=Path.Combine(folder,"followup.tsv");
        var all=index.Groups(false).SelectMany(g=>g).Where(x=>index.Choice(x)=="").ToArray();
        related=specific?all.Where(x=>x.identity==f.identity && x.kind==f.kind &&
            string.Equals(x.signature,f.signature,StringComparison.OrdinalIgnoreCase)).ToArray():new[]{f};
        warning=index.warning+" 未加载报告 "+index.skipped+" 份。";
        incomplete=index.skipped>0 || !string.IsNullOrEmpty(index.warning);
        if(specific && f.version!=""){
            foreach(var group in all.Where(x=>x.identity==f.identity && !string.IsNullOrEmpty(x.version)).GroupBy(x=>x.version)){
                items.Add(new Change{utc=new DateTime(group.Min(x=>x.occurred),DateTimeKind.Utc),
                    label="版本 "+group.Key+" 首次见于已加载故障（非安装时间）",version=group.Key});
            }
        }
        foreach(var m in Tracking.History(path).Where(m=>m.name==key))
            items.Add(new Change{utc=DateTime.SpecifyKind(m.time,DateTimeKind.Utc),label=m.action,resolved=m.status=="closed",manual=true});
    }
    internal void Load(string root,bool system){
        if(specific && !string.IsNullOrEmpty(target.version)){
            try{
                usage=AppUsage.Read(Path.GetDirectoryName(path),target.identity).ToArray();
                foreach(var g in usage.GroupBy(x=>x.version))
                    items.Add(new Change{utc=new DateTime(g.Min(x=>x.from),DateTimeKind.Utc),version=g.Key,
                        label="版本 "+g.Key+" 首次前台观测（非安装时间）"});
            }catch(IOException){warning+=" 前台记录不可读。";}
            catch(UnauthorizedAccessException){warning+=" 前台记录权限不足。";}
        }
        foreach(string line in Health.Load(root,Health.Changes).Split('\n')){
            DateTime at;
            if(line.Length>20 && DateTime.TryParse(line.Substring(0,19),out at))
                items.Add(new Change{utc=at.ToUniversalTime(),label="驱动观察（非安装时间） "+line.Substring(20).Trim()});
        }
        if(target.kind=="游戏卡顿" && target.app!="游戏会话"){
            rounds=Tracking.Rounds(root).Where(r=>r.name==target.app && r.ms>0 && r.mode!=Tracking.Legacy).ToArray();
            marks=Tracking.History(Path.Combine(Path.GetDirectoryName(path),"repairs.tsv")).Where(m=>m.name==target.app).ToArray();
            foreach(var m in marks)
                items.Add(new Change{utc=m.time.ToUniversalTime(),label="同名游戏记录 "+m.action+" "+m.status});
        }
        if(!system)return;
        var now=DateTime.UtcNow;
        try{
            foreach(var e in Analysis.Events(now.AddDays(-30),now,"Provider[@Name='Microsoft-Windows-WindowsUpdateClient'] and EventID=19",64)){
                string title;
                items.Add(new Change{utc=e.time,label="Windows 更新成功 "+(e.fields.TryGetValue("updateTitle",out title)?title:"事件 19")});
            }
        }catch(System.Diagnostics.Eventing.Reader.EventLogException){warning+=" 更新日志不可用。";}
        catch(UnauthorizedAccessException){warning+=" 更新日志权限不足。";}
        if(!specific || target.app!="Windows")return;
        try{
            foreach(var e in Analysis.Events(now.AddDays(-7),now,"EventID=410",128,IncidentScene.Pnp))
                ObserveStart(e);
        }catch(System.Diagnostics.Eventing.Reader.EventLogException){warning+=" 设备日志不可用。";}
        catch(UnauthorizedAccessException){warning+=" 设备日志权限不足。";}
    }
    internal void ObserveStart(Fact e){
        if(e.id==410 && specific && target.app=="Windows" && DeviceEvidence.Read(e).identity==target.identity)starts.Add(e.time);
    }
    internal void Record(DateTime utc,string action,bool resolved){
        Tracking.Repair(key,utc,action,resolved?"closed":"open",path);
        items.Add(new Change{utc=utc,label=action,resolved=resolved,manual=true});
    }
    internal string State(Change pivot){
        if(pivot==null)return "数据不足";
        long cut=pivot.utc.Ticks;
        if(specific && related.Any(f=>f.version==target.version && f.occurred>cut))
            return pivot.resolved?"仍有复发（确认后自动重开）":"仍有复发";
        if(pivot.resolved)return "用户确认解决";
        var active=usage.Where(r=>r.version==target.version && r.from>=cut).ToArray();
        bool tested=active.Any(r=>r.born>=cut) && active.Sum(r=>r.to-r.from)>=30*TimeSpan.TicksPerSecond;
        return tested || starts.Any(t=>t>pivot.utc)?"暂未复现":"数据不足";
    }
    internal string View(Change pivot){
        var b=new StringBuilder();
        b.AppendLine(target.app+"　"+target.kind+"　"+target.version+"　"+target.signature);
        if(!specific)b.AppendLine("仅追踪所选单条记录，身份或签名不足或已拆分，无法自动判断同类复发。");
        if(pivot!=null){
            b.AppendLine("对照点　"+pivot);
            var same=related.Where(f=>f.version==target.version).ToArray();
            int before=same.Count(f=>f.occurred<pivot.utc.Ticks),after=same.Count(f=>f.occurred>pivot.utc.Ticks);
            int used=starts.Count(t=>t>pivot.utc);
            long cut=pivot.utc.Ticks;
            b.AppendLine("相对所选记录　"+State(pivot));
            b.AppendLine("本组故障　之前 "+before+" 次　同刻 "+(same.Length-before-after)+" 次　之后 "+after+" 次");
            if(pivot.version!=null)
                foreach(var g in related.GroupBy(f=>f.version))
                    b.AppendLine("同程序同签名 v"+g.Key+"　之前 "+g.Count(f=>f.occurred<pivot.utc.Ticks)+" 次　从该时刻起 "+g.Count(f=>f.occurred>=pivot.utc.Ticks)+" 次");
            if(used>0)b.AppendLine("此后同设备启动成功 "+used+" 次（近 7 天最多读取 128 条启动事件）。");
            if(specific && target.version!=""){
                foreach(string v in usage.Select(r=>r.version).Concat(new[]{target.version}).Distinct().Where(v=>v==target.version || pivot.version!=null)){
                    var rows=usage.Where(r=>r.version==v).ToArray();
                    b.AppendLine("v"+v+"　之前 "+AppUsage.Stats(rows,cut,false)+"　之后 "+AppUsage.Stats(rows,cut,true));
                }
                b.AppendLine("只计同一前台进程连续核对的短窗口，跨界和空档跳过。按进程创建时间去重，可能漏掉短启动。");
                b.AppendLine("本组变更后需观察到同版本新启动，且累计前台至少 30 秒，才提示暂未复现。");
            }
            if(rounds!=null){
                var limits=marks.Concat(items.Where(x=>x.manual).Select(x=>new Tracking.Mark{name=target.app,time=x.utc})).ToArray();
                var comparable=rounds.Select(r=>r.mode).Distinct().SelectMany(mode=>Tracking.Slice(rounds,limits,target.app,mode,pivot.utc)).ToArray();
                b.AppendLine("同名游戏按相邻改动和采样策略分组，版本及场景请另核对。");
                b.AppendLine(comparable.Length==0?"无有效窗口。":Tracking.Compare(comparable,pivot.utc));
            }
            if(items.Any(x=>x!=pivot && x.utc.ToLocalTime().Date==pivot.utc.ToLocalTime().Date && (x.version==null || x.version!=pivot.version)))
                b.AppendLine("同日有多项记录，无法单独归因。");
        }else b.AppendLine("数据不足，暂无可对照的变更。");
        b.AppendLine("只统计已加载且未排除的记录。前台样本与故障日志覆盖不同，不能据此推算全量故障率或改善。");
        b.AppendLine("时间接近不能证明因果。建议一次只验证一项，按相同场景复测。");
        b.AppendLine("Windows 更新范围为近 30 天最多 64 条成功事件。"+warning);
        return b.ToString();
    }
}
