using System;
using System.IO;
using System.IO.Pipes;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
#if BASELINE
using Key=System.Tuple<int,long>;
#else
using Key=ProcessTraffic.ChainKey;
#endif

public static class VersionWorkload {
    public static string Storage(string root,string version){
        var dir=Directory.CreateDirectory(Path.Combine(root,version)).FullName;
        long t=new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc).Ticks;
        var s=new FrameScene{app="Demo",gameStart=t,focusSince=t,mode=Tracking.Game,peakMs=11};
#if CANDIDATE
        s.intervalsUs=new[]{480,8333,10200};
#endif
        var sample=new Sample{scene=s,metrics=new Dictionary<string,double>{{"CPU",12.5}}};
        string log=Path.Combine(dir,"sample.log");
        using(var writer=new StreamWriter(log,false,Recorder.Utf8)){
            for(int i=0;i<100;i++){
                s.from=t+i*4*TimeSpan.TicksPerSecond;
                sample.utc=s.to=s.from+4*TimeSpan.TicksPerSecond;
                writer.WriteLine(Recorder.Encode(sample));
                Tracking.Record(dir,s);
            }
        }
        if(Tracking.Rounds(dir).Count()!=100 || File.ReadLines(log).Count(line=>Recorder.Decode(line)!=null)!=100)throw new Exception("Lost records");
        return "100 samples "+new FileInfo(log).Length+" history "+new FileInfo(Path.Combine(dir,"games.tsv")).Length;
    }
    public static void Package(string root,bool write){
        string path=Path.Combine(root,"旧版 试验.zip");
        var files=new Dictionary<string,byte[]>();
        files.Add("诊断报告.txt",Encoding.UTF8.GetBytes("仅示范\r\n"));
        files.Add("曲线采样.csv",Encoding.UTF8.GetBytes("时间,值\r\n0,1.25\r\n"));
        using(var bitmap=new Bitmap(12,8))
        using(var stream=new MemoryStream()){
            bitmap.SetPixel(2,3,Color.Red);
            bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
            files.Add("故障曲线.png",stream.ToArray());
        }
        if(write){FaultPackage.Save(path,files);return;}
        var received=FaultPackage.Import(path);
        if(received.Count!=files.Count || files.Any(p=>!received[p.Key].SequenceEqual(p.Value)))throw new Exception("Changed package");
        File.Delete(path);
    }
    public static string Frames(){
        var list=new List<long>{0};var random=new Random(192);
        for(int i=0;i<480;i++)list.Add(list.Last()+random.Next(75000,91000));
        var bytes=(Func<long>)Delegate.CreateDelegate(typeof(Func<long>),typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread",Type.EmptyTypes));
        var groups=new Dictionary<Key,List<long>>();
        var watch=new Stopwatch();long start=bytes();watch.Start();
        for(int i=0;i<2000;i++){
            groups.Clear();
            foreach(long stamp in list){
                var key=new Key(42,0x100000001L);
                List<long> chain;
                if(!groups.TryGetValue(key,out chain))groups[key]=chain=new List<long>();
                chain.Add(stamp);
            }
            long a,b;string reason;
            if(ProcessTraffic.FrameEvidence(groups[new Key(42,0x100000001L)],true,out a,out b,out reason)!=null)throw new Exception("false alarm");
        }
        watch.Stop();
        return String.Format("{0:F2} us {1} bytes/window",watch.Elapsed.TotalMilliseconds/2,(bytes()-start)/2000);
    }
    static void Collect(){GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();}
#if CANDIDATE
    // Match two focus reads four seconds apart every 30s. Use this host's identity only.
    static void ReadSync(string name){
        using(var pipe=new NamedPipeClientStream(".",name,PipeDirection.In,PipeOptions.None,System.Security.Principal.TokenImpersonationLevel.Anonymous)){
            pipe.Connect(1000);
            if(pipe.Read(new byte[12],0,12)!=12)throw new Exception("Incomplete sample");
        }
    }
    public static void Idle(string root,int cycles,bool queue,bool sync){
        var name="WhereError.Idle."+Guid.NewGuid().ToString("N");
        var usage=new AppUsage(root);
        using(var proc=Process.GetCurrentProcess()){
            int id=proc.Id;long epoch=DateTime.UtcNow.Ticks;
            using(var tracker=new ForegroundTracker(name,(pid,since,at)=>{
                Action write=usage.Prepare(id,epoch,at);
                if(!queue || write==null)return write;
                System.Threading.ThreadPool.QueueUserWorkItem(delegate{write();});
                return null;
            })){
                var clock=Stopwatch.StartNew();
                Action<int> until=ms=>System.Threading.Thread.Sleep(Math.Max(0,ms-(int)clock.ElapsedMilliseconds));
                for(int i=0;i<cycles;i++){
                    until(i*30000);
                    if(sync)ReadSync(name);else if(ForegroundTracker.Read(name)==null)throw new Exception("first read failed");
                    until(i*30000+4000);
                    if(sync)ReadSync(name);else if(ForegroundTracker.Read(name)==null)throw new Exception("second read failed");
                    until(i*30000+29000);
                    proc.Refresh();
                    Console.WriteLine("queue {0} cycle {1} handles {2} threads {3} MiB {4:F2} gen0 {5}",
                        queue,i+1,proc.HandleCount,proc.Threads.Count,proc.PrivateMemorySize64/1048576.0,GC.CollectionCount(0));
                }
                if(File.ReadAllLines(Path.Combine(root,"foreground.tsv")).Length!=cycles)throw new Exception("Lost intervals");
            }
        }
    }
    public static string Usage(string root){
        using(var proc=Process.GetCurrentProcess()){
            var usage=new AppUsage(root);
            Func<int> count=()=>{proc.Refresh();return proc.HandleCount;};
            long now=DateTime.UtcNow.Ticks;
            usage.Prepare(proc.Id,now,now);
            int first=0,peak=0;
            for(int i=1;i<=620;i++){
                usage.Prepare(proc.Id,now,now+i*4*TimeSpan.TicksPerSecond)();
                if(i==20){Collect();first=peak=count();}
                if(i%20==0)peak=Math.Max(peak,count());
            }
            int end=count();Collect();
            if(File.ReadAllLines(Path.Combine(root,"foreground.tsv")).Length!=620)throw new Exception("Missing usage");
            return String.Format("usage handles start {0} peak {1} end {2} collected {3}",first,peak,end,count());
        }
    }
#endif
    public static string Handles(){
        string name="WhereError.Test."+Guid.NewGuid().ToString("N");
        using(var tracker=new ForegroundTracker(name))
        using(var proc=Process.GetCurrentProcess()){
            Func<int> count=()=>{proc.Refresh();return proc.HandleCount;};
            int first=0,peak=0;
            var buffer=new byte[12];
            for(int i=-20;i<600;i++){
                if(i==0){Collect();first=peak=count();}
                if(i%20==0)System.Threading.Thread.Sleep(5);
                using(var client=new NamedPipeClientStream(".",name,PipeDirection.In,PipeOptions.None,System.Security.Principal.TokenImpersonationLevel.Anonymous)){
                    client.Connect(1000);
                    if(client.Read(buffer,0,12)!=12)throw new Exception("Incomplete sample");
                }
                if(i%20==19)peak=Math.Max(peak,count());
            }
            int end=count();Collect();
            return String.Format("server handles start {0} peak {1} end {2} collected {3}",first,peak,end,count());
        }
    }
}
