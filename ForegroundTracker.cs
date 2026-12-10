using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;

// The tray owns the interactive desktop. The service asks only after finding a
// candidate gap. A missing tray or a focus switch cannot confirm a freeze.
internal sealed class ForegroundTracker : IDisposable {
    delegate void Changed(IntPtr hook,uint evt,IntPtr hwnd,int obj,int child,uint thread,uint time);
    [DllImport("user32")] static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,Changed callback,uint process,uint thread,uint flags);
    [DllImport("user32")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
    readonly Changed callback;
    readonly object sync=new object();
    IntPtr hook;
    NamedPipeServerStream server;
    int pid;
    long since;
    static string Name(int session){return "WhereError.Foreground.15."+session;}
    void Set(IntPtr hwnd){
        int current=0;if(hwnd!=IntPtr.Zero)GetWindowThreadProcessId(hwnd,out current);
        lock(sync){if(pid!=current){since=DateTime.UtcNow.Ticks;pid=current;}}
    }
    internal ForegroundTracker(string endpoint=null){
        callback=(h,e,w,o,c,t,m)=>Set(w);
        hook=SetWinEventHook(3,3,IntPtr.Zero,callback,0,0,0);
        if(hook==IntPtr.Zero)return;
        Set(GetForegroundWindow());
        try{
            using(var self=Process.GetCurrentProcess())
                server=new NamedPipeServerStream(endpoint??Name(self.SessionId),PipeDirection.Out,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous);
            server.BeginWaitForConnection(Serve,null);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    void Serve(IAsyncResult ar){
        try{
            server.EndWaitForConnection(ar);
            Set(GetForegroundWindow());
            byte[] msg=new byte[12];
            lock(sync){BitConverter.GetBytes(pid).CopyTo(msg,0);BitConverter.GetBytes(since).CopyTo(msg,4);}
            server.Write(msg,0,msg.Length);
            server.WaitForPipeDrain();
        }catch(ObjectDisposedException){return;}catch(IOException){}catch(InvalidOperationException){return;}
        try{if(server.IsConnected)server.Disconnect();server.BeginWaitForConnection(Serve,null);}
        catch(IOException){}catch(InvalidOperationException){}
    }
    internal static Tuple<int,long> Read(int session){return Read(Name(session));}
    internal static Tuple<int,long> Read(string endpoint){
        try{using(var pipe=new NamedPipeClientStream(".",endpoint,PipeDirection.In,PipeOptions.Asynchronous,TokenImpersonationLevel.Anonymous)){
            pipe.Connect(35);
            var msg=new byte[12];int count=0;
            while(count<msg.Length){
                var read=pipe.ReadAsync(msg,count,msg.Length-count);
                if(!read.Wait(100) || read.Result==0)return null;
                count+=read.Result;
            }
            return Tuple.Create(BitConverter.ToInt32(msg,0),BitConverter.ToInt64(msg,4));
        }}catch(IOException){}catch(TimeoutException){}catch(UnauthorizedAccessException){}catch(AggregateException){}
        return null;
    }
    public void Dispose(){if(hook!=IntPtr.Zero)UnhookWinEvent(hook);if(server!=null)server.Dispose();}
}
