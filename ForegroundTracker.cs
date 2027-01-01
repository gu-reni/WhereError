using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;

// The tray owns the interactive desktop. The service asks at probe boundaries.
// A missing tray or a focus switch cannot confirm a freeze.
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
    readonly string pipeName;
    Thread listener,writer;
    volatile bool stopping;
    readonly object gate=new object();
    Action pending;
    int pid;
    long since;
    readonly Func<int,long,long,Action> prepare;
    readonly HangEvidence hang;
    static string Name(int session){return "WhereError.Foreground.16."+session;}
    void Set(IntPtr hwnd){
        int current=0;if(hwnd!=IntPtr.Zero)GetWindowThreadProcessId(hwnd,out current);
        lock(sync){if(pid!=current){since=DateTime.UtcNow.Ticks;pid=current;}}
    }
    internal ForegroundTracker(string endpoint=null,Func<int,long,long,Action> onSample=null){
        if(endpoint==null){
            prepare=new AppUsage(Tracking.Folder).Prepare;
            hang=new HangEvidence(Tracking.Folder);
        }
        else prepare=onSample;
        callback=(h,e,w,o,c,t,m)=>Set(w);
        hook=SetWinEventHook(3,3,IntPtr.Zero,callback,0,0,0);
        if(hook==IntPtr.Zero)return;
        Set(GetForegroundWindow());
        try{
            using(var self=Process.GetCurrentProcess())pipeName=endpoint??Name(self.SessionId);
            server=new NamedPipeServerStream(pipeName,PipeDirection.Out,1,PipeTransmissionMode.Byte,PipeOptions.None);
            // Long idle intervals retire pool workers. Keep the two blocking waits stable
            // and isolated from UI and file IO, with no timer or periodic wakeup.
            if(prepare!=null){
                writer=new Thread(WriteLoop){IsBackground=true,Name="Usage append",Priority=ThreadPriority.BelowNormal};
                writer.Start();
            }
            listener=new Thread(Serve){IsBackground=true,Name="Foreground pipe"};
            listener.Start();
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    void WriteLoop(){
        for(;;){
            Action job;
            lock(gate){
                while(pending==null && !stopping)Monitor.Wait(gate);
                if(pending==null)return;
                job=pending;pending=null;
            }
            try{job();}catch(Exception ex){Trace.WriteLine(ex.GetType().Name);}
        }
    }
    void Serve(){
        var msg=new byte[12];
        try{
            using(server)while(!stopping){
                server.WaitForConnection();
                if(stopping)return;
                Action append=null;
                try{
                    IntPtr foreground=GetForegroundWindow();
                    Set(foreground);
                    lock(sync){BitConverter.GetBytes(pid).CopyTo(msg,0);BitConverter.GetBytes(since).CopyTo(msg,4);}
                    server.Write(msg,0,msg.Length);
                    server.WaitForPipeDrain();
                    if(hang!=null)hang.Check(foreground,BitConverter.ToInt32(msg,0),BitConverter.ToInt64(msg,4));
                    if(prepare!=null)append=prepare(BitConverter.ToInt32(msg,0),BitConverter.ToInt64(msg,4),DateTime.UtcNow.Ticks);
                }catch(IOException){}
                server.Disconnect();
                // Prepare reserves a single write until completion, even on a slow disk.
                if(append!=null)lock(gate){pending=append;Monitor.Pulse(gate);}
            }
        }catch(IOException){}catch(InvalidOperationException){}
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
    public void Dispose(){
        if(stopping)return;
        stopping=true;
        if(hook!=IntPtr.Zero)UnhookWinEvent(hook);
        if(listener!=null && listener.IsAlive){
            // Wake a synchronous accept without polling between probes.
            try{using(var wake=new NamedPipeClientStream(".",pipeName,PipeDirection.In,PipeOptions.None,TokenImpersonationLevel.Anonymous))wake.Connect(50);}
            catch(IOException){}catch(TimeoutException){}catch(UnauthorizedAccessException){}
            listener.Join(200);
        }
        lock(gate)Monitor.Pulse(gate);
        if(writer!=null)writer.Join(200);
    }
}
