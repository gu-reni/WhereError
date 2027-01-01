using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

internal static class FrameCost {
    // Mirror revision 16's normal paired path, including the secondary normality check.
    static double Previous(List<long> stamps){
        stamps.Sort();
        stamps.Sort();
        var gaps=stamps.Zip(stamps.Skip(1),(a,b)=>(b-a)/10000.0).ToArray();
        double median=gaps.OrderBy(g=>g).ElementAt(gaps.Length/2);
        for(int i=0;i<gaps.Length;i++)if(gaps[i]>=Math.Max(65,median*3))throw new Exception("unexpected slow frame");
        var sorted=stamps.Zip(stamps.Skip(1),(a,b)=>(b-a)/10000.0).OrderBy(g=>g).ToArray();
        return sorted[sorted.Length/2]+sorted.Last();
    }
    static double Current(List<long> stamps){
        long start,end;string reason;ProcessTraffic.IntervalStats stats;
        ProcessTraffic.FrameEvidence(stamps,true,out start,out end,out reason,out stats);
        return stats.median+stats.peak;
    }
    internal static void Run(){
        foreach(int size in new[]{2049,2048,64,257,44}){
            var batch=new List<long>{0};
            for(int j=0;j<size;j++)batch.Add(batch[j]+(10+j%11)*10000L);
            long first,last;string why;ProcessTraffic.IntervalStats value;
            ProcessTraffic.FrameEvidence(batch,true,out first,out last,out why,out value);
            var ordered=batch.Zip(batch.Skip(1),(a,b)=>(b-a)/10000.0).OrderBy(g=>g).ToArray();
            if(value.p99!=ordered[(size*99-1)/100] || Current(batch)!=Previous(batch))throw new Exception("Stale frame interval");
        }
        if(Current(Enumerable.Range(0,44).Select(i=>i*100000L).ToList())!=0)throw new Exception("Short window");
        var keys=new HashSet<ProcessTraffic.ChainKey>();
        if(!keys.Add(new ProcessTraffic.ChainKey(7,0)) || !keys.Add(new ProcessTraffic.ChainKey(7,0x100000001L))
            || !keys.Add(new ProcessTraffic.ChainKey(8,0)) || keys.Add(new ProcessTraffic.ChainKey(7,0)))
            throw new Exception("Swap chain identity collision");
        Console.WriteLine("PASS swap chains retain PID and full address on hash collision");
        var stamps=new List<long>{0};var random=new Random(192);
        for(int i=0;i<480;i++)stamps.Add(stamps.Last()+random.Next(75000,91000));
        if(Current(stamps)!=Previous(stamps))throw new Exception("changed metrics");
        var read=typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread",Type.EmptyTypes);
        var bytes=read==null?null:(Func<long>)Delegate.CreateDelegate(typeof(Func<long>),read);
        foreach(bool current in new[]{false,true,true,false,false,true}){
            var watch=new Stopwatch();
            long baseline=bytes==null?0:bytes();
            watch.Start();
            for(int i=0;i<1000;i++)if(current)Current(stamps);else Previous(stamps);
            watch.Stop();
            long amount=bytes==null?-1:(bytes()-baseline)/1000;
            Console.WriteLine("Frame analysis "+(current?"new":"old")+" us/window "+watch.Elapsed.TotalMilliseconds.ToString("F2")+" bytes/window "+amount);
        }
        Console.WriteLine("PASS frame analysis control versus revision 16");
    }
}
