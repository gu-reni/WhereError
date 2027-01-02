using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

internal static class CaseReview {
    internal static ProblemFact[] Earlier(RecentProblems data,ProblemFact f){
        if(data==null || f.timeBasis=="仅发现时间" || string.IsNullOrEmpty(f.signature))return new ProblemFact[0];
        var group=data.Groups(false).FirstOrDefault(g=>g.Any(x=>x.key==f.key));
        if(group==null)return new ProblemFact[0];
        var result=new List<ProblemFact>();
        long bound=f.occurred;
        foreach(var prior in group.Where(x=>x.timeBasis!="仅发现时间" && x.app==f.app && x.occurred>0 && x.occurred<f.occurred).OrderByDescending(x=>x.occurred)){
            if(bound-prior.occurred<6*TimeSpan.TicksPerMinute)continue;
            result.Add(prior);bound=prior.occurred;
            if(result.Count==4)break;
        }
        return result.ToArray();
    }
    internal static EvidenceReview.Clue[] Combine(Recap current,IEnumerable<Recap> earlier){
        var clues=EvidenceReview.Rank(current);
        var old=earlier.ToArray();
        var rules=new Dictionary<string,Tuple<Func<Sample,double?>,double>>();
        Action<string,Func<Sample,double?>,double> set=(name,read,threshold)=>rules[name]=Tuple.Create(read,threshold);
        set("CPU 高负载",s=>Recap.Value(s,Recap.Cpu),90);
        set("GPU 高负载",EvidenceReview.Gpu,95);
        set("内存提交压力",s=>Recap.Value(s,Recap.Memory),90);
        set("中断占用",s=>Recap.Value(s,Recap.Isr),3);
        set("DPC 占用",s=>Recap.Value(s,Recap.Dpc),5);
        foreach(var clue in clues){
            Tuple<Func<Sample,double?>,double> rule;
            if(!rules.TryGetValue(clue.name,out rule))continue;
            int hits=0,controls=0,total=0;
            foreach(var r in old.Concat(new[]{current})){
                long t=r.target.occurred;
                var rows=r.points.GroupBy(s=>s.utc).Select(g=>g.First()).Where(s=>s.utc<=t && s.utc>=t-300e7 && rule.Item1(s).HasValue).ToArray();
                var near=rows.Where(s=>s.utc>=t-15e7).ToArray();
                var far=rows.Where(s=>s.utc<t-30e7).ToArray();
                if(near.Length<2 || far.Length<3)continue;
                total++;
                if(near.Count(s=>rule.Item1(s)>=rule.Item2)>=2)hits++;
                if(far.Count(s=>rule.Item1(s)>=rule.Item2)*2>=far.Length)controls++;
            }
            if(total>=2){
                clue.why+="\r\n含本次的 "+total+" 次可比现场，"+hits+" 次事发前反复达到阈值。";
                clue.limit+="较早时段也经常达到阈值的有 "+controls+" 次。";
                if(hits==total && controls==0 && total>=3 && clue.rank==2)clue.rank=3;
                if(controls*2>=total || hits*2<total)clue.rank=1;
            }else clue.limit+="同组可比现场不足，暂不提高优先级。";
            var first=current.points.Where(s=>s.utc>=current.target.occurred-15e7 && s.utc<=current.target.occurred && rule.Item1(s)>=rule.Item2).OrderBy(s=>s.utc).FirstOrDefault();
            if(first!=null)clue.why+="\r\n该时段首次观测于故障前 "+((current.target.occurred-first.utc)/1e7).ToString("0.#")+" 秒。";
        }
        return SceneSignals.Correlate(current).Concat(clues).OrderByDescending(c=>c.rank).ToArray();
    }
    internal static EvidenceReview.Clue[] Load(string root,Recap current,ProblemFact[] earlier){
        var records=new List<Recap>();
        foreach(var fact in earlier??new ProblemFact[0]){
            var r=new Recap(fact);r.Load(root,false);
            records.Add(r);
        }
        return Combine(current,records);
    }
    internal static string Compatibility(ProblemFact[] facts,DateTime pivot){
        var b=new StringBuilder();
        foreach(var g in facts.Where(f=>!string.IsNullOrEmpty(f.identity) && ProblemCard.Category(f)==1 && !string.IsNullOrEmpty(f.signature))
            .GroupBy(f=>new{f.identity,f.kind,f.signature}).OrderByDescending(g=>g.Count()).Take(6)){
            var a=g.Where(f=>f.occurred<pivot.Ticks).ToArray();
            var z=g.Where(f=>f.occurred>=pivot.Ticks).ToArray();
            if(z.Length<2 && (a.Length==0 || z.Length==0))continue;
            var versions=g.Select(f=>f.version).Where(v=>!string.IsNullOrEmpty(v)).Distinct().Take(4);
            b.AppendLine().AppendLine(g.First().app+"   /   "+g.Key.kind+"   "+string.Join(" · ",versions))
                .AppendLine("同签名   "+a.Length+" → "+z.Length+" 次    "+(a.Length>0?"此前已出现，请检查持续因素。":"此前未见同签名，需核对使用时长和其他变更。"));
        }
        return b.Length==0?"暂无可核对的重复软件故障。":b.ToString();
    }
}
