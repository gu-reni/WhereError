using System;
using System.IO;
using System.Linq;

// One cursor per boot and channel. A busy channel cannot consume the other channel's batch.
internal sealed class EventProgress {
    readonly string path,channel,filter;
    readonly DateTime boot;
    DateTime from,saved;
    long after;
    internal EventProgress(string session,DateTime boot,string channel,string filter){
        this.boot=boot;from=boot;this.channel=channel;this.filter=filter;
        path=Path.Combine(session,channel.Replace('/','_')+".cursor");
        if(!File.Exists(path))return;
        try{
            var values=RunReports.Read(path).Split(' ');long ticks,id;
            if(values.Length==2 && long.TryParse(values[0],out ticks) && ticks>=boot.Ticks && ticks<=DateTime.UtcNow.Ticks &&
                long.TryParse(values[1],out id) && id>=0){
                saved=from=new DateTime(ticks,DateTimeKind.Utc);after=id;
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal delegate System.Collections.Generic.List<Fact> Query(DateTime start,DateTime end,string where,int count,string log,bool newest);
    internal bool Pump(DateTime until,Action<Fact> publish,Query read=null){
        if(read==null)read=Analysis.Events;
        if(from>until){from=boot;after=0;}
        string query=filter;
        if(after>0){
            // Resume inside a millisecond without applying the old record number to later events.
            string next=from.AddMilliseconds(1).ToString("yyyy-MM-ddTHH:mm:ss.fffZ",System.Globalization.CultureInfo.InvariantCulture);
            query="("+filter+") and (EventRecordID > "+after+" or TimeCreated[@SystemTime >= '"+next+"'])";
        }
        var batch=read(from,until,query,33,channel,false);
        bool more=batch.Count>32;
        if(more)foreach(var f in read(from,until,filter,8,channel,true))publish(f);
        foreach(var f in batch.Take(32))publish(f);
        if(more){
            var last=batch[31];
            from=last.time.AddTicks(-(last.time.Ticks%TimeSpan.TicksPerMillisecond));
            after=last.record??0;
        }else{
            from=until.AddSeconds(-3)>boot?until.AddSeconds(-3):boot;
            after=0;
        }
        if(batch.Count!=0 || from-saved>=TimeSpan.FromMinutes(10)){
            RunReports.Write(path,from.Ticks+" "+after);saved=from;
        }
        return more;
    }
    internal static string FailedLaunch(Fact f){
        var startup=StartupDiagnosis.Parse(f);
        return startup==null?"":startup.app;
    }
}
