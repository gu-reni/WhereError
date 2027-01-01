using System;
using System.Collections.Generic;
using System.Linq;

internal sealed class GraphicsGrowth {
    readonly Dictionary<string,Queue<int>> series=new Dictionary<string,Queue<int>>();
    long last;
    internal volatile string note="显存趋势　等待显存采样。";
    internal void Observe(long now,Dictionary<string,double> values){
        if(now>last && now-last<TimeSpan.TicksPerMinute)return;
        if(now<=last || now-last>90*TimeSpan.TicksPerSecond)series.Clear();
        last=now;
        var seen=new HashSet<string>();
        var lines=new List<string>();
        foreach(var p in values){
            if(!p.Key.EndsWith(" | GPU Memory Used SmallData",StringComparison.Ordinal) &&
                !p.Key.EndsWith(" | D3D Dedicated Memory Used SmallData",StringComparison.Ordinal))continue;
            if(!(p.Value>=0 && p.Value<1048576) || seen.Count>=16)continue;
            seen.Add(p.Key);
            Queue<int> q;
            if(!series.TryGetValue(p.Key,out q))series[p.Key]=q=new Queue<int>(12);
            q.Enqueue((int)p.Value+1);if(q.Count>11)q.Dequeue();
            if(q.Count>=11 && q.Last()-q.First()>=512 && GuiGrowth.Rising(q))
                lines.Add("显存趋势　"+p.Key.Split('|')[0].Trim()+" · "+(p.Key.Contains("D3D")?"D3D 专用":"硬件读数")+"  "+(q.First()-1)+" → "+(q.Last()-1)+" MiB。整卡读数无法归因于单个进程。");
        }
        foreach(var key in series.Keys.Where(k=>!seen.Contains(k)).ToArray())series.Remove(key);
        note=lines.Count>0?string.Join("\r\n",lines):seen.Count==0?"显存趋势　硬件未提供支持的显存读数。":
            series.Values.Any(q=>q.Count>=11)?"显存趋势　未见达到条件的持续增长。":"显存趋势　正在积累样本。";
    }
}
