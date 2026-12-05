using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

public sealed class TrafficRate {
    public int pid {get;set;}
    public string name {get;set;}
    public double up {get;set;}
    public double down {get;set;}
}
public sealed class TrafficWindow {
    public long start {get;set;}
    public long end {get;set;}
    public TrafficRate[] top {get;set;}
    public string status {get;set;}
}

// Windows x64 ETW ABI (evntrace.h / evntcons.h). Real-time consumption only.
internal static class ProcessTraffic {
    static readonly Guid Provider=new Guid("7dd42a49-5329-4832-8dfd-43d979153a88");
    static readonly Guid SessionId=new Guid("5ffc52c1-e165-45cf-9863-ca6427b41d15");
    [StructLayout(LayoutKind.Explicit,Size=376)] struct Properties {
        [FieldOffset(0)] public uint size;
        [FieldOffset(24)] public Guid guid;
        [FieldOffset(40)] public uint clock;
        [FieldOffset(44)] public uint flags;
        [FieldOffset(48)] public uint bufferKB;
        [FieldOffset(52)] public uint minBuffers;
        [FieldOffset(56)] public uint maxBuffers;
        [FieldOffset(64)] public uint mode;
        [FieldOffset(68)] public uint flushSeconds;
        [FieldOffset(88)] public uint eventsLost;
        [FieldOffset(100)] public uint buffersLost;
        [FieldOffset(116)] public uint nameOffset;
    }
    [StructLayout(LayoutKind.Explicit,Size=448)] struct Logfile {
        [FieldOffset(8)] public IntPtr loggerName;
        [FieldOffset(28)] public uint mode;
        [FieldOffset(424)] public IntPtr callback;
    }
    [StructLayout(LayoutKind.Explicit,Size=112)] struct Record {
        [FieldOffset(24)] public Guid provider;
        [FieldOffset(40)] public ushort id;
        [FieldOffset(42)] public byte version;
        [FieldOffset(86)] public ushort length;
        [FieldOffset(96)] public IntPtr data;
    }
    delegate void Receive(ref Record record);
    [DllImport("advapi32",CharSet=CharSet.Unicode)] static extern uint StartTraceW(out ulong handle,string name,ref Properties props);
    [DllImport("advapi32",CharSet=CharSet.Unicode)] static extern uint ControlTraceW(ulong handle,string name,ref Properties props,uint code);
    [DllImport("advapi32")] static extern uint EnableTraceEx2(ulong handle,ref Guid provider,uint enable,byte level,ulong any,ulong all,uint timeout,IntPtr parameters);
    [DllImport("advapi32",SetLastError=true)] static extern ulong OpenTraceW(ref Logfile file);
    [DllImport("advapi32")] static extern uint ProcessTrace([In] ulong[] handles,uint count,IntPtr from,IntPtr to);
    [DllImport("advapi32")] static extern uint CloseTrace(ulong handle);

    static Properties Options(){
        return new Properties{size=376,guid=SessionId,clock=1,flags=0x20000,bufferKB=32,minBuffers=4,maxBuffers=16,mode=0x10000100,flushSeconds=1,nameOffset=120};
    }
    internal static bool Direction(int id,out bool upload){
        upload=id==10 || id==26 || id==42 || id==58;
        return upload || id==11 || id==27 || id==43 || id==59;
    }
    static void Check(uint code){if(code!=0)throw new Win32Exception((int)code);}
    // The service runs a single producer. A separate name is used for standalone validation.
    internal static TrafficWindow Measure(WaitHandle stop,string sessionName){
        var props=Options();ulong session;
        if(sessionName!="WhereError.NetworkRates")props.guid=Guid.NewGuid();
        uint code=StartTraceW(out session,sessionName,ref props);
        if(code==183 && sessionName=="WhereError.NetworkRates"){
            var previous=Options();
            if(ControlTraceW(0,sessionName,ref previous,0)==0 && previous.guid==SessionId){
                Check(ControlTraceW(0,sessionName,ref previous,1));props=Options();code=StartTraceW(out session,sessionName,ref props);
            }
        }
        Check(code);
        var totals=new Dictionary<int,TrafficRate>();
        Receive receive=delegate(ref Record r){
            bool up;
            if(r.provider!=Provider || r.version!=0 || r.length<8 || !Direction(r.id,out up))return;
            int pid=Marshal.ReadInt32(r.data);uint bytes=unchecked((uint)Marshal.ReadInt32(r.data,4));
            TrafficRate rate;
            if(!totals.TryGetValue(pid,out rate))totals[pid]=rate=new TrafficRate{pid=pid};
            if(up)rate.up+=bytes;else rate.down+=bytes;
        };
        ulong reader=ulong.MaxValue;IntPtr name=IntPtr.Zero;Thread consumer=null;uint readStatus=0;
        var window=new TrafficWindow();var watch=new Stopwatch();
        try{
            name=Marshal.StringToHGlobalUni(sessionName);
            var file=new Logfile{loggerName=name,mode=0x10000100,callback=Marshal.GetFunctionPointerForDelegate(receive)};
            reader=OpenTraceW(ref file);if(reader==ulong.MaxValue)throw new Win32Exception(Marshal.GetLastWin32Error());
            var handles=new[]{reader};
            consumer=new Thread(delegate(){readStatus=ProcessTrace(handles,1,IntPtr.Zero,IntPtr.Zero);}){IsBackground=true};
            consumer.Start();
            var provider=Provider;window.start=DateTime.UtcNow.Ticks;watch.Start();
            // IPv4 (0x10) and IPv6 (0x20) are the manifest keywords for TCP/UDP events.
            Check(EnableTraceEx2(session,ref provider,1,5,0x30,0,2000,IntPtr.Zero));
            stop.WaitOne(4000);
        }finally{
            window.end=DateTime.UtcNow.Ticks;watch.Stop();
            uint stopped=ControlTraceW(session,null,ref props,1);
            if(stopped!=0 && reader!=ulong.MaxValue){CloseTrace(reader);reader=ulong.MaxValue;}
            if(consumer!=null)consumer.Join();
            if(reader!=ulong.MaxValue)CloseTrace(reader);
            if(name!=IntPtr.Zero)Marshal.FreeHGlobal(name);
            GC.KeepAlive(receive);
        }
        Check(readStatus);
        var best=totals.Values.OrderByDescending(p=>p.up+p.down).Take(5).ToArray();
        foreach(var p in best){
            try{using(var process=Process.GetProcessById(p.pid))p.name=process.StartTime.ToUniversalTime().Ticks<=window.end?process.ProcessName:"已退出";}
            catch(ArgumentException){p.name="已退出";}catch(InvalidOperationException){p.name="已退出";}catch(Win32Exception){p.name="系统进程";}
            p.up/=Math.Max(0.1,watch.Elapsed.TotalSeconds);p.down/=Math.Max(0.1,watch.Elapsed.TotalSeconds);
        }
        window.top=best;
        if(props.eventsLost!=0 || props.buffersLost!=0)window.status="采样期间丢失部分事件，速率可能偏低。";
        return window;
    }
}
