using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

// Demand-driven. The sensor process already loads the GPU libraries. Only the recorder
// can signal a read. It cannot write the result or pass arguments to the driver.
internal static class GraphicsChannel {
    internal const string Name=@"Global\WhereError.Graphics.34";
    static readonly string[] fields={"temperature C","load %","power W","clock MHz","thermal limit"};
    const int Cards=32,Size=16+Cards*5*8;
    internal static void Serve(string name,ManualResetEvent stop,ManualResetEvent ready,SecurityIdentifier owner,SecurityIdentifier reader,Action<Dictionary<string,double>> read){
        try{
            var acl=new MemoryMappedFileSecurity();
            acl.AddAccessRule(new AccessRule<MemoryMappedFileRights>(owner,MemoryMappedFileRights.FullControl,AccessControlType.Allow));
            acl.AddAccessRule(new AccessRule<MemoryMappedFileRights>(reader,MemoryMappedFileRights.Read,AccessControlType.Allow));
            var request=new EventWaitHandleSecurity();
            request.AddAccessRule(new EventWaitHandleAccessRule(owner,EventWaitHandleRights.FullControl,AccessControlType.Allow));
            request.AddAccessRule(new EventWaitHandleAccessRule(reader,EventWaitHandleRights.Modify,AccessControlType.Allow));
            var signal=new EventWaitHandleSecurity();
            signal.AddAccessRule(new EventWaitHandleAccessRule(owner,EventWaitHandleRights.FullControl,AccessControlType.Allow));
            signal.AddAccessRule(new EventWaitHandleAccessRule(reader,EventWaitHandleRights.Synchronize,AccessControlType.Allow));
            bool first,second;
            using(var map=MemoryMappedFile.CreateNew(name,Size,MemoryMappedFileAccess.ReadWrite,MemoryMappedFileOptions.None,acl,HandleInheritability.None))
            using(var view=map.CreateViewAccessor())
            using(var ask=new EventWaitHandle(false,EventResetMode.AutoReset,name+".ask",out first,request))
            using(var done=new EventWaitHandle(false,EventResetMode.AutoReset,name+".done",out second,signal)){
                if(!first || !second)return;
                var waits=new WaitHandle[]{stop,ask};
                var data=new Dictionary<string,double>();
                var values=new double[Cards*5];
                ready.Set();
                while(WaitHandle.WaitAny(waits)==1){
                    long start=Stopwatch.GetTimestamp();
                    data.Clear();read(data);
                    int count=0;
                    foreach(var p in data){
                        int sep=p.Key.IndexOf(' ',4),id;
                        if(sep<5 || !int.TryParse(p.Key.Substring(4,sep-4),out id) || id<0 || id>=Cards){count=-1;break;}
                        count=Math.Max(count,id+1);
                    }
                    for(int i=0;i<count*5;i++){
                        double v;
                        values[i]=data.TryGetValue("GPU "+(i/5)+" "+fields[i%5],out v)?v:double.NaN;
                    }
                    view.Write(0,0L);Thread.MemoryBarrier();
                    view.Write(8,count);
                    if(count>0)view.WriteArray(16,values,0,count*5);
                    Thread.MemoryBarrier();view.Write(0,start);done.Set();
                }
            }
        }catch(Exception e){Trace.WriteLine(e.Message);}
        finally{ready.Set();}
    }
    internal static bool Read(string name,Dictionary<string,double> data,int timeout=1500){
        try{
            using(var map=MemoryMappedFile.OpenExisting(name,MemoryMappedFileRights.Read))
            using(var view=map.CreateViewAccessor(0,Size,MemoryMappedFileAccess.Read))
            using(var ask=EventWaitHandle.OpenExisting(name+".ask",EventWaitHandleRights.Modify))
            using(var done=EventWaitHandle.OpenExisting(name+".done",EventWaitHandleRights.Synchronize)){
                var clock=Stopwatch.StartNew();
                long from=Stopwatch.GetTimestamp();
                ask.Set();
                while(clock.ElapsedMilliseconds<timeout && done.WaitOne(Math.Max(0,timeout-(int)clock.ElapsedMilliseconds))){
                    long start=view.ReadInt64(0);
                    if(start<from)continue;
                    Thread.MemoryBarrier();
                    int n=view.ReadInt32(8);
                    if(n<0 || n>Cards)return false;
                    var values=new double[n*5];
                    if(n>0)view.ReadArray(16,values,0,n*5);
                    Thread.MemoryBarrier();
                    if(start!=view.ReadInt64(0))continue;
                    for(int i=0;i<values.Length;i++)if(!double.IsNaN(values[i]) && !double.IsInfinity(values[i]))
                        data["GPU "+(i/5)+" "+fields[i%5]]=values[i];
                    return true;
                }
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(WaitHandleCannotBeOpenedException){}
        return false;
    }
}
