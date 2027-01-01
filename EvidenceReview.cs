using System;
using System.Linq;
using System.Collections.Generic;
using System.Management;

// Only called while a local review is open. Rankings describe observations, not probabilities.
internal static class EvidenceReview {
    internal sealed class Clue {
        internal string name,why,limit,next;
        internal int rank;
        internal string Caption{get{return (rank>=3?"优先核对":rank==2?"同期线索":rank==1?"弱线索":"待复测")+"   /   "+name;}}
        internal string Body{get{return why+"\r\n\r\n限制与反证\r\n"+limit+"\r\n\r\n如何验证\r\n"+next;}}
    }
    internal static double? Gpu(Sample s){
        if(s.metrics==null)return null;
        return s.metrics.Where(p=>p.Key.StartsWith("GPU ",StringComparison.Ordinal) && p.Key.EndsWith(" load %",StringComparison.Ordinal) ||
            s.sensorUtc>0 && Math.Abs(s.utc-s.sensorUtc)<=6e7 && p.Key.Contains(" | /gpu-") && p.Key.EndsWith(" | GPU Core Load",StringComparison.Ordinal))
            .Select(p=>Recap.Value(s,p.Key)).Max();
    }
    internal static Clue[] Rank(Recap r){
        var list=new List<Clue>();
        long at=r.target.occurred;
        Action<string,string,string,string,int> add=(name,why,limit,next,rank)=>{
            if(!list.Any(x=>x.name==name))list.Add(new Clue{name=name,why=why,limit=limit,next=next,rank=rank});
        };
        var near=r.points.Where(p=>p.utc>=at-15e7 && p.utc<=at).GroupBy(p=>p.utc).Select(g=>g.First()).ToArray();
        var before=r.points.Where(p=>p.utc<at-30e7 && p.utc>=at-300e7).ToArray();
        Action<string,Func<Sample,double?>,double,string> pressure=(name,get,threshold,next)=>{
            var values=near.Select(get).Where(v=>v.HasValue).ToArray();
            int n=values.Count(v=>v>=threshold);
            if(n==0)return;
            var baseline=before.Select(get).Where(v=>v.HasValue).ToArray();
            bool common=baseline.Length>=3 && baseline.Count(v=>v>=threshold)*2>=baseline.Length;
            string limit=common?"此前至少一半样本也达到该水平，难以解释突发变化。":baseline.Length<3?"较早的对照样本不足。":"较早时段峰值 "+baseline.Max().Value.ToString("0.#")+"%，负载也可能来自其他程序。";
            add(name,"事发前 15 秒内，"+values.Length+" 个有效样本中 "+n+" 个达到 "+threshold+"%，峰值 "+values.Max().Value.ToString("0.#")+"%。",limit,next,common || n<2?1:2);
        };
        pressure("CPU 高负载",s=>Recap.Value(s,Recap.Cpu),90,"查看进程对照，在相同场景复测后台任务结束后的帧时间。");
        pressure("GPU 高负载",Gpu,95,"对照相同视角降低渲染分辨率后的帧时间。满载本身也可能正常。");
        pressure("内存提交压力",s=>Recap.Value(s,Recap.Memory),90,"对照可用内存、硬缺页和读取延迟，核对是否同时发生。");
        pressure("DPC 占用",s=>Recap.Value(s,Recap.Dpc),5,"对照驱动事件和复测结果，只有调用栈才能进一步定位。");
        pressure("中断占用",s=>Recap.Value(s,Recap.Isr),3,"核对设备重连与中断时间，避免仅凭全机均值归因。");
        bool game=r.target.kind=="游戏卡顿" || r.target.kind=="桌面帧间隔";
        string text=r.episode??"";
        if(game){
            foreach(var line in Bottleneck.Candidates(text)){
                var p=line.Split('｜');
                add(p[1],p[2],p[3],p[4],p[0]=="较强关联"?3:2);
            }
            if(text.Contains("升高，卡顿 ") && text.Contains("平稳中位 "))
                add("后台进程争用","进程对照记录了卡顿窗口与平稳窗口的资源差异。","同一进程也可能在响应卡顿。","查看原文中的进程名与命中次数，待任务完成再复测。",2);
            foreach(var s in r.scenes){
                var x=s.intervalsUs;
                if(s.from>at || s.to<at || x==null || x.Length<3 || x[0]<45 || x[1]<=0 || x[2]<2L*x[1] ||
                    string.IsNullOrEmpty(s.app) || !string.Equals(s.app,r.target.app,StringComparison.OrdinalIgnoreCase))continue;
                add("帧间隔不均","同一前台窗口 P50 "+(x[1]/1000.0).ToString("0.00")+" ms，P99 "+(x[2]/1000.0).ToString("0.00")+" ms。","提交间隔不能说明屏幕实际呈现时间。","固定画质、帧率上限和视角，重复同一路线。",2);
            }
        }
        if(r.notes.Any(x=>x.Contains("显示驱动超时后恢复") || x.Contains("LiveKernelEvent 141") || x.Contains("LiveKernelEvent 117")))
            add("显示驱动与图形超时","前后 90 秒内有显示恢复或图形超时记录。","事件也可能晚于故障，不能确定是驱动还是硬件。","核对事件先后、驱动版本与显卡温度。",2);
        if(r.notes.Any(x=>x.Contains("WHEA　")))
            add("硬件错误报告","附近有 WHEA 记录。","已纠正错误也可能同时出现。","核对设备标识和严重程度，再比较复发时是否指向同一设备。",2);
        if(r.target.kind=="网络波动" || game)foreach(var line in text.Split('\n')){
            if(!line.StartsWith("本次判断　",StringComparison.Ordinal))continue;
            var finding=line.Trim();
            int pos=finding.IndexOf('　');
            if(pos>=0)finding=finding.Substring(pos+1);
            string type=ReportBrief.NetworkType(ref finding);
            if(type!="原因未定")add("网络路径",type,"网络往返时间与本地帧时间要分开判断。","分别复测网关、外网与目标服务。",2);
        }
        if(list.Count==0)add("证据不足",near.Length==0?"没有事发前 15 秒的有效现场。":"现有读数未达到筛查阈值。","采样间隙可能漏掉短时尖峰。",r.target.Next,0);
        return list.OrderByDescending(c=>c.rank).ToArray();
    }
    internal static string Battery(double full,double design){
        if(!(full>0 && design>0 && full<4294967295d && design<4294967295d && full/design<=1.5))return "容量读数不可比";
        return "满充容量约为设计容量的 "+(100*full/design).ToString("0.#")+"%（"+full+" / "+design+"，固件报告值）";
    }
    static Dictionary<string,double> Capacities(string type,string field){
        var map=new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
        using(var q=new ManagementObjectSearcher(@"root\wmi","SELECT InstanceName,"+field+" FROM "+type)){
            q.Options.Timeout=TimeSpan.FromSeconds(3);
            using(var rows=q.Get())foreach(ManagementObject row in rows)using(row){
                string id=row["InstanceName"] as string;
                if(!string.IsNullOrEmpty(id))map[id]=map.ContainsKey(id)?0:Convert.ToDouble(row[field]);
            }
        }
        return map;
    }
    internal static string Power(){
        try{
            var design=Capacities("BatteryStaticData","DesignedCapacity");
            var full=Capacities("BatteryFullChargedCapacity","FullChargedCapacity");
            if(design.Count!=0)return string.Join("\r\n",design.Select((p,i)=>"电池 "+(i+1)+"   "+Battery(full.ContainsKey(p.Key)?full[p.Key]:0,p.Value)));
        }catch(Exception){}
        return "没有匹配的电池容量，可能是台式机或固件未提供读数。";
    }
    internal static string Devices(Recap r){
        var lines=new List<string>();
        foreach(var group in r.points.Where(s=>s.utc<=r.target.occurred).SelectMany(s=>s.metrics)
            .Where(p=>p.Key.EndsWith(" Temperature") || p.Key.EndsWith(" temperature C"))
            .Where(p=>p.Value>0 && p.Value<150).GroupBy(p=>p.Key).OrderByDescending(g=>g.Max(x=>x.Value)).Take(8))
            lines.Add(SensorLabels.Name(group.Key)+"    "+group.Min(p=>p.Value).ToString("0.#")+" – "+group.Max(p=>p.Value).ToString("0.#")+" °C");
        if(lines.Count==0)lines.Add("未保留可用温度读数。");
        int limit=r.points.Count(s=>s.utc<=r.target.occurred && s.metrics.Any(p=>p.Key.StartsWith("GPU ") && p.Key.EndsWith(" thermal limit") && p.Value==1));
        return "事发前温度范围   /   最多八个通道\r\n"+string.Join("\r\n",lines)+"\r\n\r\n"+
            (limit>0?limit+" 个样本出现 GPU 热限制。请结合频率与负载变化复核。":"温度本身不足以判断降频。")+"\r\n\r\n"+r.Summary();
    }
}
