using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

internal sealed class GamePerformance {
    internal string name,session;
    internal Tracking.Round[] rounds;
    internal DateTime Last {get{return rounds[rounds.Length-1].at;}}
    internal static void Parse(Tracking.Round r,string raw,string tail){
        long duration;
        if(!long.TryParse(raw,out duration) || duration<=0 || duration>12000000 || tail.Length>960)return;
        string[] parts=tail.Split(',');
        if(parts.Length!=Math.Min(r.intervals,96))return;
        var data=new int[parts.Length];long sum=0;
        for(int i=0;i<parts.Length;i++){
            if(!int.TryParse(parts[i],out data[i]) || data[i]<0 || data[i]>duration || (i>0 && data[i]>data[i-1]))return;
            sum+=data[i];
        }
        if(sum>duration+data.Length || sum+(long)(r.intervals-data.Length)*data.Last()+r.intervals<duration)return;
        r.durationUs=duration;r.slowUs=data;
    }
    internal static GamePerformance[] Sessions(IEnumerable<Tracking.Round> rows){
        return rows.Where(x=>x.intervals>0).GroupBy(x=>new{x.name,x.session})
            .Select(g=>new GamePerformance{name=g.Key.name,session=g.Key.session,rounds=g.OrderBy(x=>x.at).ToArray()})
            .OrderByDescending(x=>x.Last).ToArray();
    }
    internal int Count {get{return rounds.Sum(x=>x.intervals);}}
    internal double? Mean {
        get{
            long total=rounds.Sum(x=>x.durationUs);
            return total<=0 || rounds.Any(x=>x.durationUs<=0)?(double?)null:Count*1000000.0/total;
        }
    }
    internal double? Low(int divisor){
        int count=Count;
        if(count<divisor || rounds.Any(x=>x.slowUs==null))return null;
        int n=(count+divisor-1)/divisor;
        var top=rounds.SelectMany(x=>x.slowUs).OrderByDescending(x=>x).Take(n).ToArray();
        // Omitted gaps cannot be larger than the last retained gap in their own window.
        if(top.Length<n || rounds.Any(x=>x.intervals>x.slowUs.Length && x.slowUs.Last()>top[n-1]))return null;
        var mean=top.Average();
        return mean<=0?(double?)null:1000000/mean;
    }
    internal static string Rate(double? value){return value.HasValue?value.Value.ToString("0.0"):"—";}
    public override string ToString(){return name+"   ·   "+RunReports.Stamp(Last);}
    internal string Describe(GamePerformance previous){
        var b=new StringBuilder();
        b.AppendLine("采样概览");
        b.AppendLine("样本　"+Count+" 个帧间隔，"+rounds.Length+" 个窗口，覆盖约 "+(rounds.Sum(r=>r.ms)/1000.0).ToString("0.0")+" 秒。");
        b.AppendLine("异常　"+rounds.Count(x=>x.bad || x.brief)+" 个窗口报告停顿，最大间隔 "+rounds.Max(x=>x.peak)+" ms。");
        b.AppendLine("内存线索　"+rounds.Count(r=>r.paging==1)+" 个窗口出现集中换页，"+rounds.Count(r=>r.paging<0)+" 个窗口缺少换页对照。");
        if(previous!=null && previous.name==name){
            b.AppendLine().AppendLine("上次运行　"+RunReports.Stamp(previous.Last)+"   ·   "+previous.Count+" 个帧间隔");
            b.AppendLine("平均 "+Rate(previous.Mean)+" FPS    ·    1% "+Rate(previous.Low(100))+"    ·    0.1% "+Rate(previous.Low(1000)));
            b.AppendLine("场景、分辨率、限帧与采样模式可能不同，无法仅根据变化确认驱动影响。");
        }
        b.AppendLine().AppendLine("窗口明细　时间 / 模式 / 间隔数 / P50 / P99");
        foreach(var x in rounds.Reverse().Take(120))b.AppendLine(x.at.ToLocalTime().ToString("HH:mm:ss")+"    "+x.mode+"    "+x.intervals+
            "    "+(x.medianUs/1000.0).ToString("0.00")+" ms    "+(x.p99Us/1000.0).ToString("0.00")+" ms");
        return b.AppendLine().Append("按前台 DXGI 提交间隔抽样，渲染应用也可能入列。Low 为最慢一部分帧间隔均值的倒数。横线表示旧记录、样本或尾部覆盖不足。").ToString();
    }
}
