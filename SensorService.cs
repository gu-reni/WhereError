using System.Diagnostics;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Threading;
using LibreHardwareMonitor.Hardware;

internal sealed class SensorService : ServiceBase {
    internal const string NameOnSystem="WhereErrorSensors";
    internal const string Channel=@"Global\WhereError.Sensors.v2";
    internal const int Capacity=512*1024;
    readonly ManualResetEvent stop=new ManualResetEvent(false);
    Thread worker,rates,storage,graphics;
    readonly ManualResetEvent graphicsReady=new ManualResetEvent(false);
    volatile string driveStatus;
    volatile TrafficWindow lastTraffic;
    static long cpuAt;
    static double cpuLoad=-1;
    internal static double TotalLoad(){
        long age=DateTime.UtcNow.Ticks-Interlocked.Read(ref cpuAt);
        return age>=0 && age<=12*TimeSpan.TicksPerSecond?Volatile.Read(ref cpuLoad):-1;
    }

    internal SensorService(){ServiceName=NameOnSystem;AutoLog=false;CanShutdown=true;}
    protected override void OnStart(string[] args){
        stop.Reset();graphicsReady.Reset();
        graphics=new Thread(()=>GraphicsChannel.Serve(GraphicsChannel.Name,stop,graphicsReady,
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null),new SecurityIdentifier(WellKnownSidType.LocalServiceSid,null),
            ReadGraphics)){IsBackground=true,Priority=ThreadPriority.BelowNormal,Name="Graphics requests"};
        graphics.Start();graphicsReady.WaitOne(1000);
        worker=new Thread(Publish){IsBackground=true,Priority=ThreadPriority.BelowNormal,Name="Hardware sensors"};worker.Start();
        storage=new Thread(delegate(){
            do{
                try{
                    if(driveStatus!=null && lastTraffic!=null && AutoMonitor.Active(lastTraffic.scene,DateTime.UtcNow.Ticks)){
                        // Move nonessential storage queries out of short game bursts, with a hard deadline.
                        for(int n=0;n<5 && AutoMonitor.Active(lastTraffic.scene,DateTime.UtcNow.Ticks);n++)
                            if(stop.WaitOne(60000))return;
                    }
                    driveStatus=Health.DriveChecks();
                }
                catch(Exception error){Trace.WriteLine(error.Message);}
            }while(!stop.WaitOne(900000));
        }){IsBackground=true,Priority=ThreadPriority.BelowNormal,Name="Storage health"};
        storage.Start();
        rates=new Thread(MeasureTraffic){IsBackground=true,Priority=ThreadPriority.BelowNormal,Name="Network process rates"};rates.Start();
    }
    protected override void OnStop(){stop.Set();if(graphics!=null)graphics.Join(2000);if(worker!=null)worker.Join(7000);if(rates!=null)rates.Join(5000);}
    protected override void OnShutdown(){OnStop();}

    void MeasureTraffic(){
        using(var probe=new PagingProbe())MeasureTraffic(probe);
    }
    void MeasureTraffic(PagingProbe probe){
        int pause;
        var automatic=new AutoMonitor();
        var reproduction=new Reproduction();
        var desktop=new DesktopPressure();
        desktop.baseline.Restore(Recorder.DefaultRoot,DateTime.UtcNow.Ticks);
        DateTime boot=Recorder.Boot();
        string startup=null;
        bool checkedBoot=File.Exists(DesktopHistory.Startup(Recorder.DefaultRoot,boot));
        string next=Tracking.Normal,previous=null;long since=DateTime.UtcNow.Ticks;
        do{

            TrafficWindow window;
            try{window=ProcessTraffic.Measure(stop,"WhereError.NetworkRates");}
            catch(Exception e){
                long now=DateTime.UtcNow.Ticks;
                window=new TrafficWindow{start=now,end=now,status="进程流量统计暂不可用。"+e.Message};
            }
            string mode=next;
            bool deep=Tracking.DeepUntil()>DateTime.UtcNow;
            if(mode!=previous){since=DateTime.UtcNow.Ticks;previous=mode;}
            if(!stop.WaitOne(0))try{ProcessTraffic.MeasureFrames(stop,window,probe,mode==Tracking.Deep,since,mode,desktop);}catch(Exception e){Trace.WriteLine("帧采样暂不可用。"+e.Message);}
            pause=automatic.Update(window.scene);
            if(!deep && mode==Tracking.Normal && pause==22000 && !stop.WaitOne(0))
                reproduction.Start(Recorder.DefaultRoot,window.scene,DateTime.UtcNow.Ticks,AppUsage.Resolve);
            if(deep)pause=1000;
            next=deep?Tracking.Deep:pause==1000?Tracking.Burst:pause==7000?Tracking.Game:Tracking.Normal;
            if(window.scene!=null){
                if(window.scene.to==0)window.scene.to=DateTime.UtcNow.Ticks;
                window.scene.pauseFrom=DateTime.UtcNow.Ticks;
                window.scene.mode=mode;window.scene.nextMode=next;window.scene.deep=mode==Tracking.Deep;
                window.scene.pauseUntil=window.scene.pauseFrom+pause*TimeSpan.TicksPerMillisecond;
            }
            if(!checkedBoot && DateTime.UtcNow>=boot.AddMinutes(5)){
                checkedBoot=true;
                try{startup=BootPerformance.Read(boot);}
                catch(Exception){startup="启动性能日志不可用。";}
            }
            window.bootSummary=startup;
            window.referenceData=desktop.baseline.Checkpoint(DateTime.UtcNow.Ticks);
            lastTraffic=window;
        }while(!stop.WaitOne(pause));
    }

    internal static Computer Open(){
        var computer=new Computer{IsCpuEnabled=true,IsGpuEnabled=true,IsMemoryEnabled=true,
            IsMotherboardEnabled=true,IsStorageEnabled=true,IsBatteryEnabled=true,IsNetworkEnabled=true};
        try{computer.Open();return computer;}catch{computer.Close();throw;}
    }
    internal static int Probe(bool temperatures){
        var computer=Open();
        try{
            var sample=Capture(computer);
            if(temperatures){
                Thread.Sleep(1500);sample=Capture(computer);
                if(Metrics.Temperature(sample.metrics,true)=="暂无读数")return 3;
                if(Metrics.Temperature(sample.metrics,false)=="暂无读数")return 4;
            }
            Console.WriteLine(Recorder.Encode(sample));return sample.metrics.Count==0?1:0;
        }
        finally{computer.Close();}
    }
    [ThreadStatic] static Dictionary<ISensor,string> sensorKeys;
    static void ReadHardware(IHardware hardware,Dictionary<string,double> metrics){
        hardware.Update();
        foreach(var sensor in hardware.Sensors){
            var v=sensor.Value;
            if(!v.HasValue || float.IsNaN(v.Value) || float.IsInfinity(v.Value))continue;
            // Some drivers return a zero package/core placeholder when access is unavailable.
            if(sensor.SensorType==SensorType.Temperature && v.Value==0 &&
                (hardware.HardwareType==HardwareType.Cpu || hardware.HardwareType.ToString().StartsWith("Gpu")) &&
                sensor.Name.IndexOf("Distance",StringComparison.OrdinalIgnoreCase)<0)continue;
            string key;
            if(sensorKeys==null)sensorKeys=new Dictionary<ISensor,string>();
            if(!sensorKeys.TryGetValue(sensor,out key)){
                // The application keeps a bounded journal and reads only the latest sensor value.
                #if !ARCHITECTURE
                sensor.ValuesTimeWindow=TimeSpan.Zero;
#endif
                if(sensorKeys.Count>=512)sensorKeys.Clear();
                sensorKeys[sensor]=key=hardware.Name+" | "+sensor.Identifier+" | "+sensor.Name+" "+sensor.SensorType;
            }
            metrics[key]=Math.Round((double)v.Value,3);
        }
        foreach(var sub in hardware.SubHardware)ReadHardware(sub,metrics);
    }
    internal static Sample Capture(Computer computer){return CaptureInto(computer,new Dictionary<string,double>(sensorKeys==null?160:sensorKeys.Count));}
    // Publisher writes synchronously. Never hand this mutable dictionary to a consumer.
    readonly Dictionary<string,double> outgoing=new Dictionary<string,double>(192);
    static Sample CaptureInto(Computer computer,Dictionary<string,double> metrics){
        metrics.Clear();var errors=new List<string>();
        foreach(var hardware in computer.Hardware){
            try{ReadHardware(hardware,metrics);}catch(Exception e){errors.Add(hardware.Name+" · "+e.Message);}
        }
        return new Sample{utc=DateTime.UtcNow.Ticks,metrics=metrics,sensorStatus=string.Join("；",errors)};
    }
    // Only join a capture already underway. Never wake the device on a timer for NVML.
    readonly ManualResetEvent captured=new ManualResetEvent(true);
    void ReadGraphics(Dictionary<string,double> values){
        if(Hardware.Nvidia.Available)captured.WaitOne(350);
        Hardware.Nvidia.Read(values);
    }

    void Publish(){
        try{
            var acl=new MemoryMappedFileSecurity();
            acl.AddAccessRule(new AccessRule<MemoryMappedFileRights>(new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null),MemoryMappedFileRights.FullControl,AccessControlType.Allow));
            acl.AddAccessRule(new AccessRule<MemoryMappedFileRights>(new SecurityIdentifier(WellKnownSidType.LocalServiceSid,null),MemoryMappedFileRights.Read,AccessControlType.Allow));
            using(var map=MemoryMappedFile.CreateNew(Channel,Capacity,MemoryMappedFileAccess.ReadWrite,MemoryMappedFileOptions.None,acl,HandleInheritability.None))
            using(var view=map.CreateViewAccessor()){
                while(!stop.WaitOne(0)){
                    Computer computer=null;
                    try{
                        computer=Open();sensorKeys=null;
                        do{
                            // Release waiting graphics clients only after publishing the complete packet.
                            // Otherwise matched five-second cadences can keep hitting the zero length marker.
                            int interval;
                            captured.Reset();
                            try{
                                var sample=CaptureInto(computer,outgoing);sample.traffic=lastTraffic;sample.driveStatus=driveStatus;
                                foreach(var pair in sample.metrics)if(pair.Key.EndsWith(" | CPU Total Load",StringComparison.OrdinalIgnoreCase)){
                                    Volatile.Write(ref cpuLoad,pair.Value);Interlocked.Exchange(ref cpuAt,sample.utc);break;
                                }
                                bool deep=Tracking.DeepUntil()>DateTime.UtcNow;
                                var scene=sample.traffic==null?null:sample.traffic.scene;
                                bool tracing=AutoMonitor.Active(scene,sample.utc) && scene.automatic==Reproduction.Mode;
                                if(deep || AutoMonitor.Active(scene,sample.utc))Hardware.Interrupts(sample.metrics);
                                else Hardware.ResetInterrupts();
                                Write(view,sample);
                                interval=deep || tracing?2000:!AutoMonitor.Active(scene,sample.utc)?5000:scene.automatic==AutoMonitor.Burst?2000:3000;
                            }finally{captured.Set();}
                            if(stop.WaitOne(interval))break;
                        }while(true);
                    }catch(Exception e){
                        Write(view,new Sample{utc=DateTime.UtcNow.Ticks,metrics=new Dictionary<string,double>(),sensorStatus=e.Message,traffic=lastTraffic,driveStatus=driveStatus});
                        stop.WaitOne(15000);
                    }finally{sensorKeys=null;if(computer!=null)computer.Close();}
                }
            }
        }catch(Exception){Environment.Exit(1);}
    }
    [ThreadStatic] static SensorWire.Publisher publisher;
    internal static void Write(MemoryMappedViewAccessor view,Sample sample){
        int count;
        byte[] bytes=SensorWire.Encode(sample,publisher??(publisher=new SensorWire.Publisher()),out count);
        if(count>Capacity-4)throw new IOException("硬件样本超过容量");
        view.Write(0,0);view.WriteArray(4,bytes,0,count);Thread.MemoryBarrier();view.Write(0,count);
    }
    // Only the recorder's single reader reuses a verified packet between hardware refreshes.
    internal sealed class Reader {
        string checksum,priorJson;
        TrafficWindow priorWindow;
        internal TrafficWindow Traffic(string text){
            if(priorJson==text)return priorWindow;
            var value=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<TrafficWindow>(text);
            if(text.Length<=16384){priorWindow=value;priorJson=text;}
            return value;
        }
        // Match complete length-prefixed UTF-8 keys, never only their position or hash.
        readonly byte[][] prefixes=new byte[256][];
        readonly string[] names=new string[256];
        internal string Metric(BinaryReader input,byte[] packet,int i){
            if(i>=names.Length)return input.ReadString();
            var stream=input.BaseStream;
            int offset=(int)stream.Position+36;
            var stored=prefixes[i];
            if(stored!=null && stored.Length<=stream.Length-stream.Position){
                int j=0;
                while(j<stored.Length && packet[offset+j]==stored[j])j++;
                if(j==stored.Length){stream.Position+=j;return names[i];}
            }
            string name=input.ReadString();
            int size=(int)stream.Position+36-offset;
            if(size<=192){
                stored=new byte[size];Buffer.BlockCopy(packet,offset,stored,0,size);
                prefixes[i]=stored;names[i]=name;
            }
            return name;
        }
        Sample previous;
        byte[] buffer;
        internal Sample Read(MemoryMappedViewAccessor view,int count){
            if(buffer==null || buffer.Length<count || buffer.Length>65536)buffer=new byte[count];
            view.ReadArray(4,buffer,0,count);
            if(view.ReadInt32(0)!=count)return null;
            var value=Decode(buffer,count);
            if(buffer.Length>65536)buffer=null;
            return value;
        }
        internal Sample Decode(byte[] packet){return Decode(packet,packet.Length);}
        Sample Decode(byte[] packet,int count){
            if(count<46)return null;
            if(SensorWire.Binary(packet)){
                var value=SensorWire.Unpack(packet,count,ref checksum,previous,this);
                if(value!=null)previous=value;
                return value;
            }
            if(packet[44]!=32)return null;
            string key=Recorder.Utf8.GetString(packet,0,44);
            using(var sha=System.Security.Cryptography.SHA256.Create())
                if(Convert.ToBase64String(sha.ComputeHash(packet,45,count-45))!=key)return null;
            if(key==checksum)return previous;
            var next=Recorder.ParseSample(Recorder.Utf8.GetString(packet,45,count-45));
            if(next!=null){previous=next;checksum=key;}
            return next;
        }
    }
    static readonly Reader latest=new Reader();
    internal static Sample Latest(){
        using(var map=MemoryMappedFile.OpenExisting(Channel,MemoryMappedFileRights.Read))
        using(var view=map.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read))return ReadPublished(view,latest);
    }
    internal static Sample ReadPublished(MemoryMappedViewAccessor view,Reader reader){
        var value=Read(view,reader);
        if(value!=null)return value;
        // A single bounded retry for an overlapping write. Both reads require a valid digest.
        Thread.Sleep(8);
        return Read(view,reader);
    }
    internal static Sample Read(MemoryMappedViewAccessor view,Reader reader=null){
            int count=view.ReadInt32(0);
            if(count<=0 || count>Capacity-4)return null;
            return (reader??new Reader()).Read(view,count);
    }
}

