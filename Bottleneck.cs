using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Text.RegularExpressions;

internal static class Bottleneck {
    internal const string Prefix="初判　";
    internal static string[] Candidates(string text){
        return text.Split('\n').Where(l=>l.StartsWith(Prefix,StringComparison.Ordinal))
            .Select(l=>l.TrimEnd().Substring(Prefix.Length)).Where(l=>l.Split('｜').Length==5)
            .OrderByDescending(l=>l.StartsWith("较强关联")).Take(2).ToArray();
    }
    internal static string Summary(string text){
        return string.Join("　",Candidates(text).Select(c=>{
            var p=c.Split('｜');return p[1]+"（"+p[0]+"）";
        }));
    }
    sealed class Card {
        internal long at;
        internal double used=-1,total=-1,shared=-1,load=-1,mhz=-1,limit=-1,temp=-1;
    }
    static string N(double x){return x<0?"未知":x.ToString("0.#",CultureInfo.InvariantCulture);}
    // Keep NVML channels independent from LibreHardwareMonitor, even for matching adapter numbers.
    internal static string Graphics(IEnumerable<Sample> samples,FrameScene scene,long at){
        const string absent="显卡对照　缺少同一前台、同一模式的近期显卡数据。";
        if(scene==null || scene.gameStart<=0 || scene.baselineFrom<=0)return absent;
        var cards=new Dictionary<string,SortedDictionary<long,Card>>();
        long from=Math.Max(Math.Max(scene.gameStart,scene.baselineFrom),at-20*TimeSpan.TicksPerSecond);
        foreach(var s in samples){
            if(s.metrics==null || s.utc<from || s.utc>at)continue;
            foreach(var pair in s.metrics){
                string k=pair.Key,id,metric;long time;
                if(k.StartsWith("GPU ",StringComparison.Ordinal)){
                    int sep=k.IndexOf(' ',4);if(sep<5)continue;
                    id=k.Substring(0,sep);metric=k.Substring(sep+1);time=s.utc;
                }else{
                    int start=k.IndexOf(" | /gpu-",StringComparison.OrdinalIgnoreCase);
                    if(start<0)continue;
                    int end=k.IndexOf(" | ",start+3);if(end<0)continue;
                    string[] parts=k.Substring(start+3,end-start-3).Split('/');
                    if(parts.Length<5)continue;
                    id=k.Substring(0,start)+"|"+parts[1]+"/"+parts[2];metric=k.Substring(end+3);time=s.sensorUtc;
                }
                double n=pair.Value;
                if(time<from || time>at || n<0 || double.IsInfinity(n) || double.IsNaN(n))continue;
                SortedDictionary<long,Card> series;
                if(!cards.TryGetValue(id,out series))cards[id]=series=new SortedDictionary<long,Card>();
                Card c;if(!series.TryGetValue(time,out c))series[time]=c=new Card{at=time};
                switch(metric){
                    case "GPU Memory Used SmallData": c.used=n;break;
                    case "GPU Memory Total SmallData": c.total=n;break;
                    case "D3D Dedicated Memory Used SmallData": if(c.used<0)c.used=n;break;
                    case "D3D Dedicated Memory Total SmallData": if(c.total<0)c.total=n;break;
                    case "D3D Shared Memory Used SmallData": c.shared=n;break;
                    case "load %":case "GPU Core Load":c.load=n;break;
                    case "clock MHz":case "GPU Core Clock":c.mhz=n;break;
                    case "temperature C":case "GPU Core Temperature":c.temp=n;break;
                    case "thermal limit":c.limit=n;break;
                }
            }
        }
        var notes=new List<string>();string memory=null,heat=null;
        int channel=0;
        foreach(var series in cards.Values){
            Card now=series.Values.Last();
            if(at-now.at>6*TimeSpan.TicksPerSecond)continue;
            var prior=series.Values.Where(c=>now.at-c.at>=2*TimeSpan.TicksPerSecond).LastOrDefault();
            string id="整卡通道 "+(++channel);
            if(now.used>=0){
                double growth=prior==null || prior.shared<0 || now.shared<0?-1:now.shared-prior.shared;
                notes.Add(id+"　显存 "+N(now.used)+" / "+N(now.total)+" MiB，共享 "+N(now.shared)+" MiB，负载 "+N(now.load)+"%。");
                if(memory==null && prior!=null && prior.used>=0 && now.total>0 && now.used>=now.total*.9 &&
                    now.used<=now.total*1.05 && now.used>prior.used && growth>=128 && now.load>=40)
                    memory=Prefix+"线索｜显存压力｜"+id+" 显存 "+N(now.used)+" / "+N(now.total)+" MiB，共享增加 "+N(growth)+" MiB｜缺少进程预算，不能确认溢出｜降低纹理质量";
            }
            if(now.limit>=0){
                notes.Add(id+"　热限制 "+N(now.limit)+"，温度 "+N(now.temp)+" °C，频率 "+N(now.mhz)+" MHz，负载 "+N(now.load)+"%。");
                if(heat==null && now.limit==1 && prior!=null && prior.mhz>0 && now.mhz>0 && now.mhz<=prior.mhz*.85 && now.load>=50 && prior.load>=50)
                    heat=Prefix+"线索｜GPU 热限制｜"+id+" 热限制 1，频率 "+N(prior.mhz)+" → "+N(now.mhz)+" MHz｜仅有整卡读数，不能证明游戏受限｜改善散热后对照频率";
            }
        }
        if(notes.Count==0)return absent;
        return string.Join("\r\n",new[]{heat,memory}.Where(c=>c!=null).Concat(notes))+
            "\r\n显卡对照　按数据源分通道，容量不是实时预算。未提供的热限制或共享读数无法判断，不跨通道合并。";
    }
    // Only fixed vocabulary and numeric readings enter a redacted package.
    internal static IEnumerable<string> Safe(string text){
        const string n=@"(?:\d+(?:\.\d+)?|未知)";
        foreach(string row in Candidates(text)){
            var p=row.Split('｜');
            if(!new[]{"较强关联","线索"}.Contains(p[0]) ||
               !new[]{PagingEvidence.Pressure,PagingEvidence.Storage,PagingEvidence.Loading,"显存压力","GPU 热限制"}.Contains(p[1]))continue;
            string template=@"^(?:可用 # MiB，硬缺页 # 次，读取延迟 # ms|整卡通道 \d+ 显存 # / # MiB，共享增加 # MiB|整卡通道 \d+ 热限制 1，频率 # → # MHz)$";
            if(!Regex.IsMatch(p[2],template.Replace("#",n)))continue;
            if(!new[]{"后台读写较多","流畅时也有相近读页","可比窗口不足","全机读写不能确认阻塞游戏","缺少进程预算，不能确认溢出","仅有整卡读数，不能证明游戏受限"}.Contains(p[3]) ||
               !new[]{"关闭高内存后台应用","暂停后台下载","重复进入同一地图","降低纹理质量","改善散热后对照频率"}.Contains(p[4]))continue;
            yield return Prefix+row;
        }
    }
}
