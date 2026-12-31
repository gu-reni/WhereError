using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using Counter=ProcessComparison.Counter;

internal static class ResourceGrowthReplay {
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
    static Counter Row(int i){
        return new Counter{born=22,name="Editor.exe",privateBytes=(long)(60+32*i)*1048576,threads=5+4*i,handles=90+16*i};
    }
    internal static void Run(bool ui){
        long start=DateTime.UtcNow.AddHours(-6).Ticks;
        var root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE-growth-"+Guid.NewGuid())).FullName;
        try{
            var monitor=new ResourceGrowth();
            Func<int,long> at=i=>start+i*TimeSpan.TicksPerMinute;
            var rows=new Dictionary<int,Counter>();
            for(int i=0;i<=10;i++){
                rows[1]=Row(i);
                rows[2]=Row(i%4);
                rows[3]=Row(i>=6?18:0);
                rows[4]=Row(i);rows[4].born=i/6+10;
                rows[5]=Row(i);if(i==6)rows.Remove(5);
                monitor.Update(root,at(i),rows);
                if(i==9)Check(!monitor.Events.Any() && Directory.GetFiles(root).Length==0,"no writes or warnings during growth warmup");
            }
            Check(monitor.Events.Count()==3 && monitor.Events.Select(e=>e.metric).Distinct().Count()==3,
                "growth separates memory, handles, threads and excludes cache, spikes, PID reuse and gaps");
            var first=new RecentProblems(root);ResourceGrowth.Include(root,first);
            Check(first.facts.Count==3 && first.facts.All(f=>ProblemCard.Category(f)==3 && f.ReadOriginal().Contains("同一进程")),"growth history and performance category");
            first.Set(first.facts[0],"hide");
            var next=new RecentProblems(root);
            rows.Clear();rows[1]=Row(0);
            monitor.Update(root,at(11),rows);
            Check(monitor.Events.All(e=>e.state==0),"one falling sample is not recovery");
            monitor.Update(root,at(12),rows);
            ResourceGrowth.Include(root,next);
            Check(next.Groups(false).Length==2 && next.Groups(true).Length==1 && next.facts.All(f=>f.source.Contains("已连续两次回落")),
                "recovery updates original growth event and preserves exclusion");
            var reset=new ResourceGrowth();
            for(int i=0;i<=10;i++){rows[1]=Row(i);reset.Update(root,at(i+16),rows);}
            reset.Update(root,at(27),null);
            Check(reset.Events.Count(e=>e.state==2)==3,"missing snapshot cannot claim resource recovery");
            var gap=new ResourceGrowth();
            for(int i=0;i<=10;i++){rows[1]=Row(i);gap.Observe(at(i+(i>=5?30:0)),rows);}
            Check(!gap.Events.Any(),"sleep gap breaks growth continuity");
            for(int j=1;j<2000;j++)rows[j]=Row(0);
            Check(gap.Observe(at(41),rows).Contains("上限") && gap.Count==ResourceGrowth.Limit,"bounded resource tracking");
            File.WriteAllText(Path.Combine(root,"resource-growth.cache"),"not JSON");
            var index=new RecentProblems(root);ResourceGrowth.Include(root,index);
            Check(index.facts.Count==0,"unreadable growth cache isolated");
        }finally{Directory.Delete(root,true);}
    }
    internal static void Live(){
        using(var proc=Process.GetCurrentProcess()){
            int pid=proc.Id;
            var baseline=ProcessComparison.Snapshot()[pid];
            var held=new List<ManualResetEvent>();
            try{
                for(int i=0;i<160;i++)held.Add(new ManualResetEvent(false));
                var sample=ProcessComparison.Snapshot()[pid];
                proc.Refresh();
                Console.WriteLine("Real handle counters "+baseline.handles+" -> "+sample.handles+" vs "+proc.HandleCount+" threads "+sample.threads+" vs "+proc.Threads.Count);
                Check(sample.born==baseline.born && sample.handles>=baseline.handles+130 &&
                    Math.Abs(sample.handles-proc.HandleCount)<32 && Math.Abs(sample.threads-proc.Threads.Count)<5,
                    "live handle and thread counts agree with test host");
            }finally{foreach(var item in held)item.Dispose();}
            Check(ProcessComparison.Snapshot()[pid].handles<baseline.handles+40,"live test handles released");
        }
    }
}
