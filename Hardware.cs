using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Management;
using System.Collections.Generic;
using System.Threading;
using System.Linq;

internal static class Hardware {
    [DllImport("kernel32")] static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
    [StructLayout(LayoutKind.Sequential)] struct Memory {
        public uint size, load;
        public ulong total,free,page,pageFree,virt,virtFree,ext;
    }
    [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx(ref Memory m);
    internal static void MemoryPoint(PagingEvidence point){
        Memory m=new Memory();m.size=(uint)Marshal.SizeOf(m);
        if(!GlobalMemoryStatusEx(ref m))return;
        point.total=m.total/1048576.0;
        double free=m.free/1048576.0;
        point.available=point.available<0?free:Math.Min(point.available,free);
        if(m.page>0 && m.pageFree<=m.page)point.commit=Math.Max(point.commit,100.0*(m.page-m.pageFree)/m.page);
    }
    static long oldIdle,oldTotal;
    [StructLayout(LayoutKind.Sequential)]
    struct ProcessorTimes {public long idle,kernel,user,dpc,interrupt; public uint count,padding;}
    [DllImport("ntdll")] static extern int NtQuerySystemInformation(int kind,[Out] ProcessorTimes[] data,int size,out int used);
    static long previousDpc,previousInterrupt,previousTotal;
    internal static void Interrupts(Dictionary<string,double> values){
        var times=new ProcessorTimes[Environment.ProcessorCount];
        int used;
        if(NtQuerySystemInformation(8,times,48*times.Length,out used)!=0 || used!=times.Length*48)return;
        long total=times.Sum(v=>v.kernel+v.user),dpc=times.Sum(v=>v.dpc),interrupt=times.Sum(v=>v.interrupt);
        if(previousTotal>0 && total>previousTotal && dpc>=previousDpc && interrupt>=previousInterrupt){
            values["CPU DPC %"]=Math.Round(100.0*(dpc-previousDpc)/(total-previousTotal),3);
            values["CPU ISR %"]=Math.Round(100.0*(interrupt-previousInterrupt)/(total-previousTotal),3);
        }
        previousDpc=dpc;previousInterrupt=interrupt;previousTotal=total;
    }
    internal static void ResetInterrupts(){previousTotal=0;}
    internal static void Sample(Dictionary<string,double> data,bool shared=false) {
        long i,k,u;
        if(GetSystemTimes(out i,out k,out u)) {
            long total=k+u;
            if(oldTotal>0 && total>oldTotal) data["CPU load %"]=Math.Round(100.0*(total-oldTotal-i+oldIdle)/(total-oldTotal),1);
            oldIdle=i; oldTotal=total;
        }
        Memory m=new Memory(); m.size=(uint)Marshal.SizeOf(m);
        if(GlobalMemoryStatusEx(ref m)){
            data["Memory load %"]=m.load;
            if(m.page>0)data["Memory commit %"]=Math.Round(100.0*(m.page-m.pageFree)/m.page,1);
            data["Memory available GiB"]=Math.Round(m.free/1073741824.0,2);
            data["Memory used GiB"]=Math.Round((m.total-m.free)/1073741824.0,2);
        }
        if(!shared || !GraphicsChannel.Read(GraphicsChannel.Name,data))Nvidia.Read(data);
    }
    // Read the driver-installed NVML only from trusted installation directories.
    internal static class Nvidia {
        [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern IntPtr LoadLibrary(string path);
        [DllImport("nvml",CallingConvention=CallingConvention.Cdecl)] static extern int nvmlInit_v2();
        [DllImport("nvml",CallingConvention=CallingConvention.Cdecl)] static extern int nvmlDeviceGetCount_v2(out uint count);
        [DllImport("nvml",CallingConvention=CallingConvention.Cdecl)] static extern int nvmlDeviceGetHandleByIndex_v2(uint index,out IntPtr handle);
        [DllImport("nvml",CallingConvention=CallingConvention.Cdecl)] static extern int nvmlDeviceGetTemperature(IntPtr h,uint sensor,out uint temp);
        [DllImport("nvml",CallingConvention=CallingConvention.Cdecl)] static extern int nvmlDeviceGetPowerUsage(IntPtr h,out uint power);
        [DllImport("nvml",CallingConvention=CallingConvention.Cdecl)] static extern int nvmlDeviceGetClockInfo(IntPtr h,uint clock,out uint mhz);
        [StructLayout(LayoutKind.Sequential)] struct Util {public uint gpu, memory;}
        [DllImport("nvml",CallingConvention=CallingConvention.Cdecl)] static extern int nvmlDeviceGetUtilizationRates(IntPtr h,out Util util);
        [DllImport("nvml",CallingConvention=CallingConvention.Cdecl)] static extern int nvmlDeviceGetCurrentClocksThrottleReasons(IntPtr h,out ulong reasons);
        static bool tried, reasonSupported=true;
        internal static bool Available {get{return devices.Count>0;}}
        static SortedDictionary<uint,IntPtr> devices=new SortedDictionary<uint,IntPtr>();
        internal static void Read(Dictionary<string,double> data) {
            try {
                if(!tried) {
                    tried=true;
                    var dirs=new[]{Environment.SystemDirectory,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"NVIDIA Corporation","NVSMI")};
                    if(!dirs.Any(d=>LoadLibrary(Path.Combine(d,"nvml.dll"))!=IntPtr.Zero) || nvmlInit_v2()!=0) return;
                    uint count;
                    if(nvmlDeviceGetCount_v2(out count)==0) for(uint n=0;n<count;n++){IntPtr h;if(nvmlDeviceGetHandleByIndex_v2(n,out h)==0)devices[n]=h;}
                }
                foreach(var device in devices){
                    var h=device.Value; var p="GPU "+device.Key+" "; uint v; Util util;
#if ARCHITECTURE
                    var timer=System.Diagnostics.Stopwatch.StartNew();
                    Action<string> mark=key=>{Console.Write(key+" "+timer.Elapsed.TotalMilliseconds.ToString("0.00")+" ");timer.Restart();};
#endif
                    if(nvmlDeviceGetTemperature(h,0,out v)==0)data[p+"temperature C"]=v;
#if ARCHITECTURE
                    mark("temp");
#endif
                    if(nvmlDeviceGetUtilizationRates(h,out util)==0)data[p+"load %"]=util.gpu;
#if ARCHITECTURE
                    mark("load");
#endif
                    if(nvmlDeviceGetPowerUsage(h,out v)==0)data[p+"power W"]=v/1000.0;
#if ARCHITECTURE
                    mark("power");
#endif
                    if(nvmlDeviceGetClockInfo(h,0,out v)==0)data[p+"clock MHz"]=v;
#if ARCHITECTURE
                    mark("clock");
#endif
                    if(reasonSupported)try{ulong r;if(nvmlDeviceGetCurrentClocksThrottleReasons(h,out r)==0)data[p+"thermal limit"]=(r&0x60)!=0?1:0;}catch(EntryPointNotFoundException){reasonSupported=false;}
#if ARCHITECTURE
                    mark("thermal");Console.WriteLine();
#endif
                }
            } catch(EntryPointNotFoundException){devices.Clear();} catch(DllNotFoundException){devices.Clear();}
        }
    }
    static long lastExtra;
    internal static volatile TrafficWindow LastTraffic;
    internal static volatile string LastStorage;
    internal static readonly GraphicsGrowth GraphicsTrend=new GraphicsGrowth();
    internal static bool Extra(Dictionary<string,double> values,out string status,out long observed){
        status=null;observed=0;
        try{
            var sample=SensorService.Latest();
            if(sample==null || DateTime.UtcNow.Ticks-sample.utc>TimeSpan.TicksPerSecond*20){
                status="等待硬件传感器刷新";return false;
            }
            status=sample.sensorStatus;
            LastTraffic=sample.traffic;LastStorage=sample.driveStatus;
            if(sample.utc==lastExtra)return false;
            observed=lastExtra=sample.utc;
            GraphicsTrend.Observe(sample.utc,sample.metrics);
            foreach(var p in sample.metrics)values[p.Key]=p.Value;
            return sample.metrics.Any(p=>p.Key.IndexOf("gpu",StringComparison.OrdinalIgnoreCase)>=0 && p.Key.EndsWith(" Load") && p.Value>=50);
        }catch(FileNotFoundException){status="等待内置传感器服务启动";}
        catch(UnauthorizedAccessException){status="传感器服务访问被拒绝";}
        catch(IOException e){status=e.Message;}
        return false;
    }
}
