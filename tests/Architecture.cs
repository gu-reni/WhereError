using System;
using System.Linq;
using System.Diagnostics;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

internal static class Architecture {
    [DllImport("user32")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32")] static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool AppendMenu(IntPtr menu,uint flags,UIntPtr id,string text);
    static long Private(){using(var p=Process.GetCurrentProcess())return p.PrivateMemorySize64;}

    static void Host(bool forms){
        long before=Private();
        string endpoint="Profile."+Guid.NewGuid().ToString("N");
        using(var focus=new ForegroundTracker(endpoint)){
            for(int i=0;i<5;i++)if(ForegroundTracker.Read(endpoint)==null)throw new Exception("Focus pipe");
            if(forms)FormsHost(before);
            else{
                int hits=0;
                using(var tray=new WinTray(System.IO.Path.GetFullPath("WhereError.exe"),()=>hits++,()=>hits++,true))tray.TestDispatch();
                if(hits!=2)throw new Exception("Tray routing");
                Console.WriteLine("Win32 host delta "+(Private()-before));
            }
        }
    }
    static void FormsHost(long before){
        Application.EnableVisualStyles();
        var w=new NativeWindow();
        w.CreateHandle(new CreateParams{Caption="WE prototype",Style=0});
        using(var icon=new NotifyIcon()){
            icon.Icon=System.Drawing.SystemIcons.Application;
            using(var timer=new Timer{Interval=100}){
                timer.Tick+=(s,e)=>Application.ExitThread();timer.Start();Application.Run();
            }
            Console.WriteLine("Forms host delta "+(Private()-before));
        }
        w.DestroyHandle();
    }
    static void Sensors(){
        var pc=new LibreHardwareMonitor.Hardware.Computer();
        try{
            pc.Open();
            foreach(string key in new[]{"Memory","Network","Battery","Storage","Motherboard","Cpu","Gpu"}){
                long start=Private();
                typeof(LibreHardwareMonitor.Hardware.Computer).GetProperty("Is"+key+"Enabled").SetValue(pc,true,null);
                var row=SensorService.Capture(pc);
                Console.WriteLine(key+" delta "+(Private()-start)+" cumulative metrics "+row.metrics.Count);
            }
            var all=pc.Hardware.SelectMany(h=>h.Sensors.Concat(h.SubHardware.SelectMany(sub=>sub.Sensors))).ToArray();
            foreach(bool trim in new[]{false,true}){
                if(trim)foreach(var sensor in all)sensor.ValuesTimeWindow=TimeSpan.Zero;
                var clock=Stopwatch.StartNew();
                for(int i=0;i<6;i++){var s=SensorService.Capture(pc);if(i==5)Console.WriteLine("trim "+trim+" history "+all.Sum(x=>x.Values.Count())+" metrics "+s.metrics.Count+" ms "+clock.ElapsedMilliseconds);}
            }
        }finally{pc.Close();}
    }
    static void Combined(){
        var pc=new LibreHardwareMonitor.Hardware.Computer{IsGpuEnabled=true};
        try{
            long init=Private();
            pc.Open();var reading=SensorService.Capture(pc);
            long before=Private();
            var values=new System.Collections.Generic.Dictionary<string,double>();
            Hardware.Sample(values);
            long after=Private();
            Console.WriteLine("GPU monitor delta "+(before-init)+" keys "+reading.metrics.Count+" NVML additional "+(after-before)+" GPU keys "+values.Keys.Count(k=>k.StartsWith("GPU ")));
            foreach(var h in pc.Hardware)Console.WriteLine(h.HardwareType);
        }finally{pc.Close();}
    }
    internal static void Run(string mode){
        Private();long initial=Private();
        if(mode.EndsWith("-host"))Host(mode=="forms-host");
        else if(mode=="sensors")Sensors();
        else if(mode=="gpu"){
            var pc=new LibreHardwareMonitor.Hardware.Computer{IsGpuEnabled=true};
            try{
                pc.Open();
                foreach(int gap in new[]{0,700,0,0,700,700,0}){
                    System.Threading.Thread.Sleep(850);
                    var clock=System.Diagnostics.Stopwatch.StartNew();
                    var sample=SensorService.Capture(pc);
                    double capture=clock.Elapsed.TotalMilliseconds;
                    System.Threading.Thread.Sleep(gap);
                    var data=new System.Collections.Generic.Dictionary<string,double>();
                    clock.Restart();Hardware.Nvidia.Read(data);
                    Console.WriteLine("Gap {0} capture {1:F2} read {2:F2} metrics {3}/{4}",gap,capture,clock.Elapsed.TotalMilliseconds,sample.metrics.Count,data.Count);
                }
            }finally{pc.Close();}
        }
        else if(mode.StartsWith("server-")){
            using(var stop=new System.Threading.ManualResetEvent(false))
            using(var ready=new System.Threading.ManualResetEvent(false))
            using(var id=System.Security.Principal.WindowsIdentity.GetCurrent()){
                int calls=0;
                var worker=new System.Threading.Thread(()=>GraphicsChannel.Serve(mode.Substring(7),stop,ready,id.User,id.User,data=>{
                    Hardware.Nvidia.Read(data);calls++;
                })){IsBackground=true};
                worker.Start();
                if(!ready.WaitOne(5000))throw new TimeoutException();
                var clock=Stopwatch.StartNew();
                while(System.Threading.Volatile.Read(ref calls)<12 && clock.ElapsedMilliseconds<25000)System.Threading.Thread.Sleep(200);
                stop.Set();worker.Join(3000);
                if(calls!=12)throw new Exception("Unexpected request count "+calls);
            }
        }else if(mode.StartsWith("client-")){
            var data=new System.Collections.Generic.Dictionary<string,double>();
            for(int i=0;i<12;i++){
                data.Clear();
                var timer=Stopwatch.StartNew();
                if(!GraphicsChannel.Read(mode.Substring(7),data))throw new Exception("Missing response");
                Console.WriteLine("Remote keys "+data.Count+" ms "+timer.Elapsed.TotalMilliseconds);
                System.Threading.Thread.Sleep(1000);
            }
            Console.WriteLine("Remote client delta "+(Private()-initial));
        }else if(mode=="native"){
            var menu=CreatePopupMenu();
            try{
                for(uint i=1;i<=6;i++)if(!AppendMenu(menu,0,(UIntPtr)i,"WhereError"))throw new Exception();
                Console.WriteLine("Native menu delta "+(Private()-initial));
            }finally{DestroyMenu(menu);}
        }else if(mode=="managed"){
            using(var menu=new ContextMenuStrip()){
                for(int i=0;i<6;i++)menu.Items.Add("WhereError");
                Console.WriteLine("Managed menu delta "+(Private()-initial));
            }
        }else if(mode=="combined"){
            Combined();
        }else if(mode=="driver"){
            var values=new System.Collections.Generic.Dictionary<string,double>();
            Hardware.Sample(values);
            long after=Private();
            var watch=new Stopwatch();
            var readings=new double[12];
            for(int i=0;i<readings.Length;i++){
                System.Threading.Thread.Sleep(1000);
                values.Clear();watch.Restart();Hardware.Sample(values);watch.Stop();
                readings[i]=watch.Elapsed.TotalMilliseconds;
            }
            Array.Sort(readings);
            Console.WriteLine("Recorder sensor delta "+(after-initial)+" GPU keys "+values.Keys.Count(k=>k.StartsWith("GPU "))+
                " call ms median "+((readings[5]+readings[6])/2)+" max "+readings.Last());
        }else{
            var sample=new Sample{metrics=Enumerable.Range(0,160).ToDictionary(i=>"gpu "+i,i=>i*.5),
                traffic=new TrafficWindow{scene=new FrameScene{intervalsUs=new[]{600,6500,8400},slowUs=Enumerable.Range(16000,12).ToArray()}}};
            var getter=typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread",Type.EmptyTypes);
            var bytes=(Func<long>)Delegate.CreateDelegate(typeof(Func<long>),getter);
            var js=new JavaScriptSerializer();
            var saved=js.Serialize(sample.traffic);
            foreach(bool cache in new[]{false,true}){
                long start=bytes();
                for(int i=0;i<200;i++)if((cache && i%6!=0?saved:js.Serialize(sample.traffic))!=saved)throw new Exception();
                Console.WriteLine("Traffic cache "+cache+" allocation per tick "+(bytes()-start)/200);
            }
        }
    }
}
