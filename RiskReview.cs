using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;

internal static class RiskReview {
    internal static string Reliability(string disk,int? wear,ulong? read,ulong? write){
        bool risk=(wear>=90 && wear<=100) || read>0 || write>0;
        var parts=new List<string>();
        if(wear>=0 && wear<=100)parts.Add("报告磨损 "+wear+"%");
        if(read.HasValue)parts.Add("累计不可纠正读取 "+read);
        if(write.HasValue)parts.Add("累计不可纠正写入 "+write);
        if(parts.Count==0)return "数据不足　"+disk+" 未提供磨损与不可纠正错误计数。";
        return (risk?"关注　":"介质计数　")+disk+" · "+string.Join("，",parts)+(risk?"。先备份，再核对厂商检测结果。累计值不代表本次新增。":"");
    }
    internal static string Reliability(ManagementObject disk,string name){
        try{
            var options=new EnumerationOptions{Timeout=TimeSpan.FromSeconds(5),ReturnImmediately=true};
            using(var rows=disk.GetRelated("MSFT_StorageReliabilityCounter","MSFT_PhysicalDiskToStorageReliabilityCounter",null,null,null,null,false,options)){
                foreach(ManagementObject r in rows)using(r){
                    int wear;ulong read,write;
                    return Reliability(name,int.TryParse(Convert.ToString(r["Wear"]),out wear)?wear:(int?)null,
                        ulong.TryParse(Convert.ToString(r["ReadErrorsUncorrected"]),out read)?read:(ulong?)null,
                        ulong.TryParse(Convert.ToString(r["WriteErrorsUncorrected"]),out write)?write:(ulong?)null);
                }
            }
        }catch(Exception){}
        return Reliability(name,null,null,null);
    }
    internal static string[] DiskEvents(IEnumerable<Fact> rows,DateTime now){
        var events=rows.Where(e=>FaultContext.Storage(e) && e.time>=now.AddDays(-7) && e.time<=now)
            .GroupBy(e=>new{e.provider,e.record,e.time,e.id}).Select(g=>g.First()).ToArray();
        var result=new List<string>();
        foreach(var g in events.GroupBy(e=>e.id)){
            int recent=g.Count(e=>e.time>now.AddDays(-1));
            bool risk=g.Key==7 || recent>=3;
            result.Add((risk?"关注　":"记录　")+FaultContext.DiskKind(g.Key)+" · 7 天 "+g.Count()+" 次，近 24 小时 "+recent+" 次"+
                (risk?"。请备份并核对磁盘和连接，事件可能来自不同设备。":"。"));
        }
        return result.ToArray();
    }
    internal static string[] Trends(IEnumerable<ProblemFact> facts,DateTime now){
        long end=now.Ticks,mid=now.AddDays(-3).Ticks,start=now.AddDays(-6).Ticks;
        var list=new List<string>();
        var groups=facts.Where(f=>f.occurred>start && f.occurred<=end && f.timeBasis!="仅发现时间" &&
            (f.kind=="软件闪退" || f.kind=="软件无响应" || f.kind=="游戏卡顿" || f.kind=="启动失败" || f.kind=="网络波动" || f.kind=="显卡驱动恢复" || f.kind==ResourceGrowth.Kind))
            .GroupBy(f=>new{f.kind,app=f.app??"",id=f.identity??""});
        foreach(var group in groups){
            var distinct=group.GroupBy(f=>string.IsNullOrEmpty(f.incident)?f.key:f.incident).Select(x=>x.First()).ToArray();
            int current=distinct.Count(x=>x.occurred>mid),before=distinct.Length-current;
            if(current<3 || current<before*2 || current-before<3)continue;
            var last=distinct.OrderByDescending(x=>x.occurred).First();
            list.Add("关注　"+last.app+" · "+last.kind+"　前 3 天 "+before+" 次 → 近 3 天 "+current+" 次。"+last.Next);
        }
        return list.Take(12).ToArray();
    }
    internal static string[] Storage(string root){
        var path=Path.Combine(root,Health.FileName);
        try{
            if(!File.Exists(path) || File.GetLastWriteTimeUtc(path)<DateTime.UtcNow.AddMinutes(-4))
                return new[]{"数据不足　健康检查尚未更新。"};
            return Health.Load(root,Health.FileName).Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
                .Where(x=>new[]{"存储状态","SMART","介质计数","数据不足","关注","异常","系统盘","记录","设备与事件检查时间"}.Any(x.StartsWith)).Take(48).ToArray();
        }catch(Exception){return new[]{"数据不足　健康缓存暂不可读。"};}
    }
    internal static bool Alert(string s){return s.StartsWith("关注　") || s.StartsWith("异常　");}
    internal const string Quiet="review-quiet.until";
    internal static bool Muted(string folder){
        long t;var now=DateTime.UtcNow;
        try{return long.TryParse(Health.Load(folder,Quiet),out t) && t>now.Ticks && t<=now.AddDays(8).Ticks;}
        catch(Exception){return false;}
    }
    internal static void Toggle(string folder){
        Directory.CreateDirectory(folder);
        RunReports.Write(Path.Combine(folder,Quiet),Muted(folder)?"0":DateTime.UtcNow.AddDays(7).Ticks.ToString());
    }
}
