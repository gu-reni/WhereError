using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

// Numerical references only. One local hardware profile, separated by power and observation mode.
internal sealed class PerformanceBaseline {
    internal const string FileName="performance-baseline.tsv";
    const long Hour=TimeSpan.TicksPerHour;
    const int Limit=120;
    static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
    internal sealed class Point {
        internal long time;
        internal double cpu,free,latency;
    }
    sealed class Series {
        internal readonly Queue<Point> recent=new Queue<Point>();
        internal readonly Queue<Point> older=new Queue<Point>();
        internal void Add(Point p){
            if(recent.Count>0 && p.time<=recent.Last().time)return;
            if(recent.Count==Limit)recent.Dequeue();
            recent.Enqueue(p);
            if(older.Count==0 || p.time/(Hour/4)>older.Last().time/(Hour/4)){
                if(older.Count==96)older.Dequeue();
                older.Enqueue(p);
            }
        }
        internal void Trim(long now){
            while(recent.Count>0 && (now-recent.Peek().time>Hour || now<recent.Peek().time))recent.Dequeue();
            while(older.Count>0 && (now-older.Peek().time>24*Hour || now<older.Peek().time))older.Dequeue();
        }
    }
    internal sealed class Stats {
        internal readonly int count;
        internal readonly double median,p90;
        internal Stats(IEnumerable<double> source){
            var values=source.Where(v=>v>=0 && !double.IsInfinity(v)).OrderBy(v=>v).ToArray();
            count=values.Length;
            median=p90=-1;
            if(count<10)return;
            median=(values[count/2]+values[(count-1)/2])/2;
            p90=values[(count*9-1)/10];
        }
        internal string Display(string unit,double current){
            if(count<10)return "样本不足（"+count+"/10）";
            string delta=current<0?"":"，差值 "+(current-median).ToString("+0.#;-0.#;0")+unit;
            return median.ToString("0.#")+unit+delta;
        }
    }
    internal sealed class Reference {
        internal Stats cpu,free,latency;
        internal string range;
        internal Reference(IEnumerable<Point> points,string range){
            this.range=range;
            cpu=new Stats(points.Select(p=>p.cpu));free=new Stats(points.Select(p=>p.free));latency=new Stats(points.Select(p=>p.latency));
        }
    }
    readonly Dictionary<int,Series> groups=new Dictionary<int,Series>();
    readonly string profile;
    long saved;
    int additions;
    internal PerformanceBaseline(string device=null){
        profile=device??ProblemFact.Hash(Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER")??"",
            Environment.ProcessorCount.ToString(Invariant),Environment.MachineName);
    }
    internal static int Group(string power,string mode){
        int m=Array.IndexOf(Tracking.Modes,mode);
        return m<0 || m>=4?-1:power=="外接电源"?m:power=="电池"?4+m:-1;
    }
    Series Get(int id){
        Series s;
        if(!groups.TryGetValue(id,out s))groups[id]=s=new Series();
        return s;
    }
    internal Reference Read(int id,long now){
        var s=Get(id);s.Trim(now);
        if(s.recent.Count>=10 || s.older.Count<10)return new Reference(s.recent,"近一小时 "+s.recent.Count+" 窗");
        return new Reference(s.older,"近 24 小时分时参考 "+s.older.Count+" 窗");
    }
    internal void Learn(int id,long time,double cpu,double free,double latency){
        if(id<0 || id>7 || time<=0 || !(cpu>=0 && cpu<=100) || !(free>=0 && free<1e9))return;
        var s=Get(id);
        s.Add(new Point{time=time,cpu=cpu,free=free,latency=latency>=0 && latency<1e6?latency:-1});
        additions++;
    }
    internal string Checkpoint(long now){
        if(additions<10 || now-saved<TimeSpan.TicksPerMinute*5)return null;
        var result=new StringBuilder("WE1\t"+profile+"\n");
        foreach(var pair in groups){
            if(pair.Key<0)continue;
            var s=pair.Value;s.Trim(now);
            foreach(var p in s.older.Concat(s.recent).Distinct().OrderBy(p=>p.time))
                result.AppendFormat(Invariant,"{0}\t{1}\t{2:0.##}\t{3:0.#}\t{4:0.###}\n",pair.Key,p.time,p.cpu,p.free,p.latency);
        }
        saved=now;additions=0;
        return result.ToString();
    }
    internal void Restore(string root,long now){
        string file=Path.Combine(root,FileName);
        try{
            if(!File.Exists(file) || new FileInfo(file).Length>128*1024 || (File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)return;
            var lines=File.ReadLines(file).Take(1730).ToArray();
            if(lines.Length==0 || lines[0]!="WE1\t"+profile)return;
            foreach(string line in lines.Skip(1)){
                string[] v=line.Split('\t');int id;long at;double cpu,free,latency;
                if(v.Length!=5 || !int.TryParse(v[0],out id) || !long.TryParse(v[1],out at) || at<=0 || at>now || now-at>24*Hour ||
                    !double.TryParse(v[2],NumberStyles.Float,Invariant,out cpu) || !double.TryParse(v[3],NumberStyles.Float,Invariant,out free) ||
                    !double.TryParse(v[4],NumberStyles.Float,Invariant,out latency))continue;
                Learn(id,at,cpu,free,latency);
            }
            additions=0;
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
