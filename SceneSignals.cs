using System;
using System.Linq;
using System.Collections.Generic;

internal static class SceneSignals {
    internal sealed class Mark {
        internal double seconds;
        internal string title;
        public override string ToString(){return seconds.ToString("+0.0;-0.0;0")+" 秒    "+title;}
    }
    internal static Mark[] Timeline(Recap r){
        var result=new List<Mark>();
        if(r.target.timeBasis=="仅发现时间")return result.ToArray();
        long at=r.target.occurred;
        Action<long,string> add=(t,s)=>{
            double offset=(t-at)/1e7;
            if(offset>=-300 && offset<=60)result.Add(new Mark{seconds=offset,title=s});
        };
        add(at,r.target.kind+" · 故障点");
        long last=0;bool cpu=false,mem=false,gpu=false;
        foreach(var p in r.points.OrderBy(s=>s.utc)){
            if(last!=0 && p.utc-last>8e7){
                add(p.utc,"采样恢复 · 此前缺口 "+((p.utc-last)/1e7).ToString("0.#")+" 秒");
                cpu=mem=gpu=false;
            }
            last=p.utc;
            cpu=Edge(add,p.utc,Recap.Value(p,Recap.Cpu),90,"CPU",cpu);
            mem=Edge(add,p.utc,Recap.Value(p,Recap.Memory),90,"内存提交率",mem);
            gpu=Edge(add,p.utc,EvidenceReview.Gpu(p),95,"GPU",gpu);
        }
        foreach(var s in r.scenes.Where(x=>x.to>x.from).GroupBy(x=>x.to).Select(g=>g.First())){
            if(s.peakMs>=50)add(s.to,(s.app??"前台")+" · 窗口结束，最大提交间隔 "+s.peakMs.ToString("0.#")+" ms");
            if(s.pagingState==1 && s.concentrated)add(s.to,"窗口结束 · 集中换页");
        }
        return result.OrderBy(x=>x.seconds).ToArray();
    }
    static bool Edge(Action<long,string> add,long at,double? value,int threshold,string label,bool high){
        if(!value.HasValue)return false;
        if(!high && value>=threshold)add(at,label+" 达到 "+value.Value.ToString("0.#")+"%");
        if(high && value<threshold-5)add(at,label+" 回落至 "+value.Value.ToString("0.#")+"%");
        return value>=(high?threshold-5:threshold);
    }
    internal static IEnumerable<EvidenceReview.Clue> Correlate(Recap r){
        if(r.target.timeBasis=="仅发现时间")yield break;
        long at=r.target.occurred;
        var near=r.points.Where(x=>x.utc<=at && at-x.utc<=15e7).GroupBy(x=>x.utc).Select(g=>g.First()).ToArray();
        var old=r.points.Where(x=>x.utc<at-30e7 && x.utc>=at-300e7).ToArray();
        foreach(var w in r.scenes.Where(x=>x.to>x.from && x.to-x.from<=12e7 && x.from<=at &&
            x.to>=at-15e7 && x.to<=at+5e7 && x.pagingState==1 && x.concentrated).OrderBy(x=>Math.Abs(x.to-at))){
            var hit=near.Where(x=>x.utc>=w.from-2e7 && x.utc<=w.to && Recap.Value(x,Recap.Memory)>=90).ToArray();
            if(hit.Length==0)continue;
            bool common=old.Count(x=>Recap.Value(x,Recap.Memory)>=90)>=2;
            yield return new EvidenceReview.Clue{name="提交压力与集中换页",rank=!common && hit.Length>=2 && old.Count(x=>Recap.Value(x,Recap.Memory).HasValue)>=3?3:2,
                why="事发附近的换页窗口与 "+hit.Length+" 个高提交率采样重叠或相邻，峰值 "+hit.Max(x=>Recap.Value(x,Recap.Memory)).Value.ToString("0.#")+"%。",
                limit=(common?"较早样本也存在高提交，可能是持续负载。":"较早样本未显示反复高提交，仍需确认覆盖。")+"换页窗口覆盖整机，无法确认由目标进程引发。",
                next="保存工作后减少一个内存密集型任务，用相同操作复测提交率、换页与卡顿。"};
            break;
        }
        if(r.target.kind!="游戏卡顿")yield break;
        var frames=r.scenes.Where(x=>x.app==r.target.app && x.from<=at && x.to>=at && x.peakMs>=50 && x.to-x.from<=12e7).ToArray();
        if(frames.Length==0)yield break;
        var valid=near.Where(x=>frames.Any(w=>w.from<=x.utc && w.to>=x.utc)).ToArray();
        int busy=valid.Count(x=>EvidenceReview.Gpu(x)>=95);
        if(busy==0)yield break;
        bool familiar=old.Count(x=>EvidenceReview.Gpu(x)>=95)>=2;
        yield return new EvidenceReview.Clue{name="长帧与图形高负载",rank=familiar?1:2,
            why="同应用提交窗口峰值 "+frames.Max(x=>x.peakMs).ToString("0.#")+" ms，窗口内 "+busy+" 个整机 GPU 样本达到 95%。",
            limit=(familiar?"较早现场也有高负载，削弱了关联。":"缺少足够的高负载反例。")+"整机利用率不代表该应用的独占负载。",
            next="相同视角只调整渲染分辨率，复测长帧和 1% Low。"};
    }
}
