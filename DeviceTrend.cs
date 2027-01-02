using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

internal sealed class DeviceTrend {
    const string FileName="device-trend.tsv";
    const int Limit=1024*1024;
    long next;
    internal sealed class Reading {
        internal long at;
        internal string device,kind;
        internal int load,value;
    }
    internal static IEnumerable<Reading> Extract(Sample s){
        if(s.metrics==null || s.sensorUtc<=0 || Math.Abs(s.utc-s.sensorUtc)>20e7)yield break;
        var loads=new Dictionary<string,int>();
        var selected=new List<Tuple<string,string,int>>();
        foreach(var pair in s.metrics){
            string k=pair.Key;
            int i=k.IndexOf(" | /",StringComparison.Ordinal);
            if(i<0 || !(pair.Value>=0 && pair.Value<=20000))continue;
            int j=k.IndexOf('/',i+4);
            if(j<0)continue;
            j=k.IndexOf('/',j+1);if(j<0)continue;
            int suffix=k.LastIndexOf(" | ",StringComparison.Ordinal);
            if(suffix<=j)continue;
            string key=k.Substring(0,j),field=k.Substring(suffix+3);
            int v=(int)Math.Round(pair.Value);
            string kind=null;
            if(field=="CPU Total Load" || field=="GPU Core Load"){if(v<=100)loads[key]=v;continue;}
            if((field=="CPU Package Temperature" || field.Contains("Tctl")) && field.EndsWith(" Temperature"))kind="CPU";
            if(field=="GPU Core Temperature")kind="GPU";
            if(field=="Degradation Level Level" && v<=100)kind="Battery";
            if(field=="GPU Core Clock")kind="Clock";
            if(field.EndsWith(" Fan")){kind="Fan";key=k;}
            if(kind!=null && selected.Count<32)selected.Add(Tuple.Create(key,kind,v));
        }
        foreach(var p in selected){
            int load;
            if(!loads.TryGetValue(p.Item1,out load))load=-1;
            if((p.Item2=="CPU" || p.Item2=="GPU") && (p.Item3==0 || p.Item3>150))continue;
            yield return new Reading{at=s.sensorUtc,device=ProblemFact.Hash(p.Item1,p.Item2).Substring(0,16),kind=p.Item2,value=p.Item3,load=load};
        }
        double commit;
        if(s.metrics.TryGetValue(Recap.Memory,out commit) && commit>=0 && commit<=100)
            yield return new Reading{at=s.utc,device="system",kind="Commit",load=-1,value=(int)Math.Round(commit)};
    }
    internal void Observe(string root,Sample s){
        if(s.sensorUtc<=0 || s.utc<next && next-s.utc<=10*TimeSpan.TicksPerMinute)return;
        next=s.utc+10*TimeSpan.TicksPerMinute;
        try{
            var lines=Extract(s).Select(v=>string.Join("\t",v.at,v.device,v.kind,v.load,v.value)).ToArray();
            if(lines.Length==0)return;
            string path=Path.Combine(root,FileName);
            var file=new FileInfo(path);
            if(file.Exists && file.Length>=Limit){
                if(File.Exists(path+".previous"))File.Replace(path,path+".previous",null);else File.Move(path,path+".previous");
            }
            File.AppendAllLines(path,lines,Recorder.Utf8);
        }catch(Exception e){System.Diagnostics.Trace.WriteLine(e.GetType().Name);}
    }
    internal static IEnumerable<Reading> Read(string root){
        foreach(string suffix in new[]{".previous",""}){
            string path=Path.Combine(root,FileName+suffix);
            var info=new FileInfo(path);if(!info.Exists || info.Length>Limit+8192)continue;
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var input=new StreamReader(stream)){
                string line;
                while((line=input.ReadLine())!=null){
                    string[] p=line.Split('\t');long t;int l,v;
                    if(p.Length==5 && long.TryParse(p[0],out t) && p[1].Length<=16 && int.TryParse(p[3],out l) && l>=-1 && l<=100 &&
                        int.TryParse(p[4],out v) && v>=0 && v<=20000)
                        yield return new Reading{at=t,device=p[1],kind=p[2],load=l,value=v};
                }
            }
        }
    }
    static int Median(Reading[] rows){return rows.Select(x=>x.value).OrderBy(x=>x).ElementAt(rows.Length/2);}
    internal static string Report(IEnumerable<Reading> input,DateTime now,List<string> warnings=null){
        var units=new Dictionary<string,string>{{"CPU","CPU 温度| °C"},{"GPU","GPU 温度| °C"},{"Battery","电池损耗|%"},{"Commit","内存提交率|%"},{"Fan","风扇| RPM"},{"Clock","显卡频率| MHz"}};
        var rows=input.Where(x=>x.at<=now.Ticks && x.at>=now.AddDays(-14).Ticks && units.ContainsKey(x.kind)).ToArray();
        var b=new StringBuilder("硬件趋势   /   前七天 → 最近七天\r\n");
        if(rows.Length==0)b.AppendLine("尚无趋势样本，请等待硬件读数。");
        int id=0;
        foreach(var g in rows.GroupBy(x=>new{x.device,x.kind}).Take(18)){
            var label=units[g.Key.kind].Split('|');
            bool paired=new[]{"GPU","CPU","Clock"}.Contains(g.Key.kind);
            var band=g.Where(x=>!paired || x.load>=0).GroupBy(x=>paired?Math.Min(4,x.load/20):0)
                .OrderByDescending(x=>Math.Min(x.Count(v=>v.at<now.AddDays(-7).Ticks),x.Count(v=>v.at>=now.AddDays(-7).Ticks))).ThenByDescending(x=>x.Count()).FirstOrDefault();
            b.AppendLine().Append((++id).ToString("00")+"   "+label[0]);
            if(band==null){b.AppendLine("   缺少同设备负载");continue;}
            if(paired)b.Append("    负载 "+band.Key*20+"–"+(band.Key==4?100:band.Key*20+19)+"%");
            var a=band.Where(x=>x.at<now.AddDays(-7).Ticks).ToArray();
            var z=band.Where(x=>x.at>=now.AddDays(-7).Ticks).ToArray();
            b.AppendLine().AppendLine("中位读数   "+(a.Length==0?"—":Median(a)+label[1])+" → "+(z.Length==0?"—":Median(z)+label[1])+"    样本 "+a.Length+" / "+z.Length);
            string signal=null;
            if(new[]{a,z}.Any(part=>part.Length<6 || part.Select(x=>x.at/TimeSpan.TicksPerDay).Distinct().Count()<2))b.AppendLine("覆盖不足，暂不判断变化。");
            else if((g.Key.kind=="CPU" || g.Key.kind=="GPU") && Median(z)-Median(a)>=8)signal="同负载区间温度升高，复测时核对环境、通风和频率。";
            else if(g.Key.kind=="Clock" && Median(z)<Median(a)*.85)signal="频率下降，核对电源模式与热限制。";
            else if(g.Key.kind=="Battery" && Median(z)>Median(a)+2)signal="固件报告的损耗升高，请核对满充容量及校准状态。";
            else if(g.Key.kind=="Commit" && Median(z)>=85 && Median(z)-Median(a)>=10)signal="内存提交率上升，请核对后台进程和分页压力。";
            if(signal!=null){
                b.AppendLine(signal);
                if(warnings!=null)warnings.Add("关注　"+id.ToString("00")+" "+label[0]+" · "+signal);
            }
        }
        return b.AppendLine().Append("约每十分钟复用一次现场读数。按通道分组，优先显示两周覆盖较好的负载区间。固件或传感器变化会影响结果，不能单凭读数判断损坏。").ToString();
    }
}
