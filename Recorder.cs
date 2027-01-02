using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Security.Cryptography;
using System.Threading;
using System.Web.Script.Serialization;

public sealed class Sample {
    public FrameScene scene {get;set;}
    public TrafficWindow traffic {get;set;}
    public string driveStatus {get;set;}
    public string sensorStatus {get;set;}
    public long sensorUtc {get;set;}
    public long utc {get;set;}
    public Dictionary<string,double> metrics {get;set;}
}
internal static class Recorder {
    internal static readonly string DefaultRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"WhereError","Data");
    internal static readonly Encoding Utf8=new UTF8Encoding(false);
    internal static DateTime Boot(){
        var times=new long[6];
        int returned;
        if(NtQuerySystemInformation(3,times,times.Length*8,out returned)!=0 || times[0]<=0)
            throw new IOException("无法读取 Windows 启动时间。");
        return DateTime.FromFileTimeUtc(times[0]);
    }
    [System.Runtime.InteropServices.DllImport("ntdll")]
    static extern int NtQuerySystemInformation(int kind,[System.Runtime.InteropServices.Out] long[] buffer,int size,out int returned);
    internal static readonly ManualResetEvent Shutdown=new ManualResetEvent(false);
    // Produce the wire format in a single buffer. No duplicate UTF-8 conversion or full line concatenation.
    internal static byte[] Packet(Sample s,bool newline){
        byte[] buffer=null;int length;
        return PacketInto(s,newline,ref buffer,out length,false);
    }
    internal static byte[] PacketInto(Sample s,bool newline,ref byte[] buffer,out int length,bool reuse){
        string json=JournalJson(s);
        int count=Utf8.GetByteCount(json);
        length=45+count+(newline?1:0);
        if(!reuse || buffer==null || buffer.Length<length || buffer.Length>65536)
            buffer=new byte[reuse && length<=65536?Math.Max(length,16384):length];
        var bytes=buffer;
        Utf8.GetBytes(json,0,json.Length,bytes,45);
        using(var sha=SHA256.Create()){
            string key=Convert.ToBase64String(sha.ComputeHash(bytes,45,count));
            Utf8.GetBytes(key,0,44,bytes,0);
        }
        bytes[44]=32;if(newline)bytes[length-1]=10;
        return bytes;
    }
    [ThreadStatic] static Dictionary<string,string> metricNames;
    [ThreadStatic] static StringBuilder scratch;
    // Match the framework's escaping and number format, without reflecting over every metric.
    static string JournalJson(Sample s){
        var js=new JavaScriptSerializer();
        if(s==null || s.metrics==null || s.metrics.Count>512 || s.traffic!=null)return js.Serialize(s);
        var culture=System.Globalization.CultureInfo.InvariantCulture;
        if(metricNames==null)metricNames=new Dictionary<string,string>();
        var b=scratch??new StringBuilder(16384);
        scratch=null;b.Clear();
        b.Append("{\"scene\":").Append(js.Serialize(s.scene)).Append(",\"traffic\":null,\"driveStatus\":").Append(js.Serialize(s.driveStatus))
            .Append(",\"sensorStatus\":").Append(js.Serialize(s.sensorStatus)).Append(",\"sensorUtc\":").Append(s.sensorUtc.ToString(culture))
            .Append(",\"utc\":").Append(s.utc.ToString(culture)).Append(",\"metrics\":{");
        bool comma=false;
        foreach(var pair in s.metrics){
            if(comma)b.Append(',');
            string k;
            if(!metricNames.TryGetValue(pair.Key,out k)){
                if(metricNames.Count>=512)metricNames.Clear();
                metricNames[pair.Key]=k=js.Serialize(pair.Key);
            }
            b.Append(k).Append(':').Append(pair.Value.ToString("R",culture));comma=true;
        }
        string json=b.Append("}}").ToString();
        if(b.Capacity<=32768)scratch=b;
        return json;
    }
    internal static string Encode(Sample s){
        string json=new JavaScriptSerializer().Serialize(s);
        using(var sha=SHA256.Create())return Convert.ToBase64String(sha.ComputeHash(Utf8.GetBytes(json)))+" "+json;
    }
    internal static Sample Decode(string line){
        if(line.Length<46 || line[44]!=' ')return null;
        string json=line.Substring(45);
        using(var sha=SHA256.Create())if(Convert.ToBase64String(sha.ComputeHash(Utf8.GetBytes(json)))!=line.Substring(0,44))return null;
        return ParseSample(json);
    }
    internal static Sample ParseSample(string json){
        try{return new JavaScriptSerializer().Deserialize<Sample>(json);}
        catch(ArgumentException){return null;}catch(InvalidOperationException){return null;}catch(FormatException){return null;}catch(OverflowException){return null;}
    }
    internal static string BootKey(DateTime boot){return boot.ToString("yyyyMMddTHHmmss",System.Globalization.CultureInfo.InvariantCulture);}
    internal static void WriteQueue(string dir,BlockingCollection<Sample> queue){
        FileStream file=null;
        var clock=new Stopwatch();
        var trend=new DeviceTrend();byte[] packet=null;
        try{
            while(!queue.IsCompleted)try{
                Sample s;
                int wait=clock.IsRunning ? Math.Max(0,3000-(int)Math.Min(3000,clock.ElapsedMilliseconds)) : Timeout.Infinite;
                if(queue.TryTake(out s,wait)){
                    if(s.scene!=null)try{Tracking.Record(Directory.GetParent(dir).Parent.FullName,s.scene);}catch(IOException){CaptureHealth.WriteFailure();}catch(UnauthorizedAccessException){CaptureHealth.WriteFailure();}
                    if(file==null || file.Length>=1024*1024){
                        if(file!=null){file.Flush(true);file.Dispose();}
                        string path=Path.Combine(dir,s.utc.ToString("D19")+"-"+Guid.NewGuid().ToString("N").Substring(0,8)+".log");
                        file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read);
                        foreach(var old in Directory.GetFiles(dir,"*.log").OrderByDescending(x=>x).Skip(8))File.Delete(old);
                    }
                    int used;var bytes=PacketInto(s,true,ref packet,out used,true);file.Write(bytes,0,used);if(used>65536)packet=null;if(!clock.IsRunning)clock.Start();
                    if(s.sensorUtc>0)trend.Observe(Directory.GetParent(dir).Parent.FullName,s);
                }
                if(file!=null && clock.ElapsedMilliseconds>=3000){
                    file.Flush(true);clock.Reset();
                }
            }catch(IOException){ResetWriter(ref file,clock);}
            catch(UnauthorizedAccessException){ResetWriter(ref file,clock);}
        }finally{
            try{if(file!=null)using(file)file.Flush(true);}
            catch(IOException){CaptureHealth.WriteFailure();}catch(UnauthorizedAccessException){CaptureHealth.WriteFailure();}
        }
    }
    static void ResetWriter(ref FileStream file,Stopwatch clock){
        CaptureHealth.WriteFailure();
        try{if(file!=null)file.Dispose();}catch(IOException){}catch(UnauthorizedAccessException){}
        file=null;clock.Reset();
    }

    internal static int Run(string[] args){
        try{
            if(args.Length<1 || !new[]{"record","analyze","status","probe"}.Contains(args[0])){
                Console.WriteLine("WhereError record|analyze|status|probe [data-directory]");return 2;
            }
            if(args[0]=="probe"){
                Hardware.Sample(new Dictionary<string,double>());Thread.Sleep(200);
                var data=new Dictionary<string,double>();Hardware.Sample(data);
                Console.WriteLine(new JavaScriptSerializer().Serialize(data));return 0;
            }
            string root=args.Length>1?Path.GetFullPath(args[1]):DefaultRoot;
            if(args[0]=="status"){
                Console.WriteLine(root);
                if(Directory.Exists(root))foreach(var f in Directory.GetFiles(root,"*.*",SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).Take(10))Console.WriteLine(File.GetLastWriteTime(f)+" "+f);
                return 0;
            }
            DateTime boot=Boot();
            if(args[0]=="analyze"){Analysis.Run(root,boot);return 0;}
            Directory.CreateDirectory(root);
            using(var single=new FileStream(Path.Combine(root,"recorder.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))
            
            using(var queue=new BlockingCollection<Sample>(32)){
                var dir=Directory.CreateDirectory(Path.Combine(root,"sessions",BootKey(boot))).FullName;
                long lastScene=0;
                var reports=new RunReports(root,boot);reports.Start();
                Analysis.Schedule(root,boot);
                new Health(root).Start();

                var writer=new Thread(()=>WriteQueue(dir,queue)){Priority=ThreadPriority.BelowNormal,Name="Journal writer"};writer.Start();
                if(Environment.UserInteractive)Console.CancelKeyPress+=(o,e)=>{e.Cancel=true;Shutdown.Set();};
                try{
                    // Hardware driver calls and journal collection yield to foreground work.
                    Thread.CurrentThread.Priority=ThreadPriority.BelowNormal;
                    DateTime fastUntil=DateTime.MinValue;
                    do{
                        var data=new Dictionary<string,double>(32); Hardware.Sample(data,!Environment.UserInteractive);
                        string sensorStatus;long sensorUtc;
                        bool busy=Hardware.Extra(data,out sensorStatus,out sensorUtc)||data.Any(p=>p.Key.EndsWith("load %") && !p.Key.StartsWith("Memory") && p.Value>=50);
                        if(busy)fastUntil=DateTime.UtcNow.AddSeconds(10);
                        var sample=new Sample{utc=DateTime.UtcNow.Ticks,metrics=data,sensorStatus=sensorStatus,sensorUtc=sensorUtc};
                        var traffic=Hardware.LastTraffic;
                        if(traffic!=null && AutoMonitor.Active(traffic.scene,sample.utc) && fastUntil.Ticks<sample.utc+2*TimeSpan.TicksPerSecond)
                            fastUntil=DateTime.UtcNow.AddSeconds(2);
                        if(traffic!=null && traffic.scene!=null && traffic.scene.to>lastScene && traffic.scene.to<=sample.utc){
                            sample.scene=traffic.scene;
                        }
                        CaptureHealth.Observe(sample);
                        reports.Observe(sample);
                        if(!queue.TryAdd(sample))CaptureHealth.QueueFull();
                        else if(sample.scene!=null)lastScene=sample.scene.to;
                    }while(!Shutdown.WaitOne(DateTime.UtcNow<fastUntil?1000:5000));
                }finally{Shutdown.Set();queue.CompleteAdding();writer.Join();reports.Join();}
            }
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e.Message);if(args.Length>0 && args[0]=="record"){try{File.WriteAllText(Path.Combine(args.Length>1?args[1]:DefaultRoot,"recorder-error.txt"),DateTime.Now+" "+e);}catch(IOException){}catch(UnauthorizedAccessException){}}return 1;}
    }
}



