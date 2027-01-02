using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

// All calculations use the retained tails. Never estimate an unobserved interval.
internal static class GamePulse {
    internal static GamePerformance Group(IEnumerable<Tracking.Round> input){
        return new GamePerformance{rounds=input.Where(x=>x.intervals>0).OrderBy(x=>x.at).ToArray()};
    }
    internal static string Low(IEnumerable<Tracking.Round> input){
        return GamePerformance.Rate(Group(input).Low(100));
    }
    internal static int[] SlowCounts(GamePerformance game){
        if(game.Low(100)==null)return null;
        int n=(game.Count+99)/100;
        var tail=game.rounds.SelectMany((r,i)=>r.slowUs.Select(v=>new{v,i})).OrderByDescending(x=>x.v).Take(n+1).ToArray();
        // A tied boundary or omitted ties can change which window owns the cutoff.
        if(tail.Length>n && tail[n-1].v==tail[n].v ||
            game.rounds.Any(r=>r.intervals>r.slowUs.Length && r.slowUs.Last()==tail[n-1].v))return null;
        var result=new int[game.rounds.Length];
        foreach(var value in tail.Take(n))result[value.i]++;
        return result;
    }
    internal static string Distribution(GamePerformance game){
        var counts=SlowCounts(game);
        if(counts==null)return "尾部样本不足或临界帧并列，无法精确分配慢帧。";
        int index=Array.IndexOf(counts,counts.Max());
        return "最慢 1% 中有 "+counts[index]+" / "+counts.Sum()+" 帧落在第 "+(index+1)+" 个窗口（"+game.rounds[index].at.ToLocalTime().ToString("HH:mm:ss")+"）。";
    }
    internal static string Report(GamePerformance game,Tracking.Round[] history){
        var b=new StringBuilder(Distribution(game)).AppendLine();
        var rows=game.rounds;
        b.AppendLine("1% Low   首窗 "+Low(rows.Take(1))+"    后续 "+Low(rows.Skip(1))+" FPS");
        long birth;
        if(long.TryParse(game.session,out birth) && birth>0 && birth<=rows[0].at.Ticks){
            var seconds=(rows[0].at.Ticks-birth)/1e7;
            b.AppendLine("首窗结束于进程启动后 "+seconds.ToString("0.0")+" 秒。首窗可能已错过加载。");
        }
        if(rows.Length>1){
            double elapsed=(game.Last-rows[0].at).TotalMilliseconds+rows[0].ms;
            if(elapsed>0 && rows.Sum(x=>x.ms)<=elapsed+100)
                b.AppendLine("首末窗口之间的时间覆盖约 "+Math.Min(100,rows.Sum(x=>x.ms)*100/elapsed).ToString("0.#")+"%。未采时段未知。");
        }
        var mode=rows.GroupBy(x=>x.mode).OrderByDescending(x=>x.Count()).First().Key;
        var same=history.Where(x=>x.name==game.name && x.mode==mode && x.session!=game.session && x.intervals>0 && x.at<rows[0].at).ToArray();
        b.AppendLine().AppendLine("历史对照    /    "+mode+" · 同名应用");
        foreach(int days in new[]{7,30}){
            var past=same.Where(x=>(rows[0].at-x.at).TotalDays<=days).ToArray();
            b.AppendLine("前 "+days+" 天   "+past.Length+" 窗口    1% Low   "+Low(past)+" → "+Low(rows.Where(x=>x.mode==mode))+" FPS");
        }
        b.Append("按帧合并。画质、地图和电源状态可能不同。");
        return b.ToString();
    }
    internal static string Impact(Tracking.Round[] before,Tracking.Round[] after){
        var a=Group(before);var z=Group(after);
        if(a.rounds.Length<2 || z.rounds.Length<2)return "可比窗口不足，暂不判断帧率变化。";
        return "平均 FPS   "+GamePerformance.Rate(a.Mean)+" → "+GamePerformance.Rate(z.Mean)+
            "    1% Low   "+GamePerformance.Rate(a.Low(100))+" → "+GamePerformance.Rate(z.Low(100));
    }
    internal static string Context(string root,Tracking.Round r){
        if(r.ms<=0 || r.at.Year<2000 || r.at.Year>9998)return "缺少有效窗口范围。";
        var path=SymptomReport.Session(root,r.at);
        if(path==null)return "该窗口的系统日志未保留。";
        var samples=new List<Sample>();
        var scenes=new List<FrameScene>();
        StutterReports.ReadWindow(r.at.AddMilliseconds(-r.ms),r.at,path,samples,scenes);
        var match=scenes.FirstOrDefault(s=>s.to==r.at.Ticks && s.app==r.name && s.focusSince==r.focus && s.gameStart.ToString()==r.session);
        string timing=FrameBreakdown.Describe(match==null?null:match.spikes);
        try{timing+="同期网络　"+StutterReports.NetworkWindow(r.at.AddMilliseconds(-r.ms),r.at,System.IO.Path.Combine(root,NetworkMonitor.ReportName));}
        catch(System.IO.IOException){timing+="网络记录不可读。\r\n";}
        catch(UnauthorizedAccessException){timing+="网络记录权限不足。\r\n";}
        var points=samples.Where(x=>x.metrics!=null).ToArray();
        if(points.Length==0)return timing+"窗口内没有可用的系统样本。";
        Func<double?,string> percent=n=>n.HasValue?n.Value.ToString("0.#")+"%":"—";
        var temp=points.Select(s=>Metrics.TemperatureValue(s.metrics,false)).Where(x=>x>0 && x<=150).DefaultIfEmpty(0).Max();
        return timing+"窗口内整机峰值   /   "+points.Length+" 个采样点\r\nCPU "+percent(points.Max(s=>Recap.Value(s,Recap.Cpu)))+
            "   GPU "+percent(points.Select(EvidenceReview.Gpu).Max())+"   提交率 "+percent(points.Max(s=>Recap.Value(s,Recap.Memory)))+
            "\r\nDPC "+percent(points.Max(s=>Recap.Value(s,Recap.Dpc)))+"   GPU 温度 "+(temp>0?temp.ToString("0.#")+" °C":"—")+
            "\r\n各项峰值可能出现在不同采样点，不能据此认定阻塞来源。";
    }
    internal static string Selected(Tracking.Round r,int index){
        return "窗口 "+(index+1)+"    /    "+r.at.ToLocalTime().ToString("HH:mm:ss")+"    ·    "+r.mode+"\r\n"+
            r.intervals+" 帧间隔    P50 "+(r.medianUs/1000.0).ToString("0.00")+" ms    P99 "+(r.p99Us/1000.0).ToString("0.00")+" ms\r\n"+
            "最大间隔 "+r.peak+" ms    1% Low "+Low(new[]{r})+" FPS    "+(r.paging==1?"集中换页":r.paging==0?"未见集中换页":"换页未知");
    }
}
