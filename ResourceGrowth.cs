using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using Counter=ProcessComparison.Counter;

// One observer on the existing health thread. No process opens, timers or full snapshots on disk.
internal sealed class ResourceGrowth {
    internal const string Kind="进程资源持续增长";
    internal const int Limit=512;
    const int Capacity=31,MaxEvents=24;
    const long Minute=TimeSpan.TicksPerMinute;
    const string FileName="resource-growth.cache";
    static readonly string[] Labels={"私有内存","句柄","线程"};
    static readonly int[] Threshold={256,128,32};
    struct Point {
        internal int memory,handles,threads;
        internal long at;
        internal int Value(int metric){return metric==0?memory:metric==1?handles:threads;}
    }
    sealed class Track {
        internal long born;
        internal int count,head;
        internal readonly Point[] ring=new Point[Capacity];
        internal readonly Episode[] active=new Episode[3];
        internal Point Get(int offset){return ring[(head+Capacity-count+offset)%Capacity];}
        internal void Push(Point p){
            ring[head]=p;head=(head+1)%Capacity;
            if(count<Capacity)count++;
        }
        internal bool Rising(int metric,out int high){
            int first=Get(0).Value(metric),last=Get(count-1).Value(metric);
            high=last;
            int delta=last-first;
            if(count<11 || delta<Threshold[metric] || Get(count-1).at-Get(0).at<10*Minute)return false;
            int rises=0,previous=first,earlyFloor=int.MaxValue,lateFloor=int.MaxValue;
            for(int j=0;j<count;j++){
                int x=Get(j).Value(metric);
                if(j<count/3)earlyFloor=Math.Min(earlyFloor,x);
                if(j>=count-count/3)lateFloor=Math.Min(lateFloor,x);
                if(x>previous)rises++;
                previous=x;high=Math.Max(high,x);
            }
            // Both halves must advance. A single allocation, stable cache or sawtooth is insufficient.
            int mid=Get(count/2).Value(metric);
            return rises*10>=(count-1)*6 && lateFloor-earlyFloor>=delta/2 &&
                mid-first>=delta/5 && last-mid>=delta/5 && high-last<=delta/4;
        }
    }
    internal sealed class Episode {
        public string app,key;
        public int metric,start,current,peak,state;
        public long from,at,found;
        internal int low;
        internal string Summary(){
            string unit=metric==0?" MiB":"";
            return Labels[metric]+" "+start+" → "+current+unit+"，峰值 "+peak+unit+
                (state==1?"，已连续两次回落":state==2?"，后续观测中断":"，尚未确认持续回落");
        }
        internal string Describe(){
            double minutes=(at-from)/(double)Minute;
            string pace=minutes>0?"，每分钟净变化 "+((current-start)/minutes).ToString("+0.0;-0.0;0")+(metric==0?" MiB":""):"";
            return app+"　"+Summary()+pace+"\r\n"+RunReports.Stamp(new DateTime(from,DateTimeKind.Utc))+" 至 "+
                RunReports.Stamp(new DateTime(at,DateTimeKind.Utc))+"（同一进程，约每分钟一次）";
        }
    }
    readonly Dictionary<int,Track> tracks=new Dictionary<int,Track>();
    readonly List<int> expired=new List<int>();
    readonly List<Episode> events=new List<Episode>();
    long last,saved;
    bool dirty,urgent,loaded;
    internal int Count {get{return tracks.Count;}}
    internal IEnumerable<Episode> Events {get{return events;}}
    void End(Track t){
        foreach(var e in t.active)if(e!=null){e.state=2;dirty=urgent=true;}
    }
    internal string Observe(long now,Dictionary<int,Counter> rows){
        if(rows==null || now<=last || now-last>100*TimeSpan.TicksPerSecond){
            foreach(var t in tracks.Values)End(t);
            tracks.Clear();
        }else if(now-last<50*TimeSpan.TicksPerSecond)return "资源趋势　等待下一次健康检查";
        last=now;
        if(rows==null)return "资源趋势　进程计数暂不可用，已隔开本次缺口";
        expired.Clear();
        foreach(var pair in tracks){
            Counter c;
            if(!rows.TryGetValue(pair.Key,out c) || pair.Value.born!=c.born || !Valid(c)){
                expired.Add(pair.Key);End(pair.Value);
            }
        }
        foreach(int id in expired)tracks.Remove(id);
        int omitted=0,longest=0;
        foreach(var pair in rows){
            var c=pair.Value;
            if(pair.Key<=0 || !Valid(c))continue;
            Track t;
            if(!tracks.TryGetValue(pair.Key,out t)){
                if(tracks.Count>=Limit){omitted++;continue;}
                tracks[pair.Key]=t=new Track{born=c.born};
            }
            t.Push(new Point{at=now,memory=(int)Math.Min(int.MaxValue,c.privateBytes/1048576),handles=c.handles,threads=c.threads});
            longest=Math.Max(longest,t.count);
            if(t.count<11)continue;
            for(int m=0;m<3;m++){
                var e=t.active[m];int value=t.Get(t.count-1).Value(m);
                if(e==null){
                    int high;
                    if(!t.Rising(m,out high))continue;
                    if(events.Count>=MaxEvents){
                        int remove=events.FindLastIndex(x=>x.state!=0);
                        if(remove<0){omitted++;continue;}
                        events.RemoveAt(remove);
                    }
                    string name=c.name.Replace('\r',' ').Replace('\n',' ').Replace('\t',' ');
                    name=name.Substring(Math.Max(name.LastIndexOf('/'),name.LastIndexOf('\\'))+1);
                    e=new Episode{metric=m,app=name.Substring(0,Math.Min(name.Length,96)),start=t.Get(0).Value(m),peak=high,
                        from=t.Get(0).at,found=now,key=ProblemFact.Hash("growth",pair.Key.ToString(),c.born.ToString(),m.ToString(),now.ToString())};
                    events.Insert(0,e);t.active[m]=e;urgent=true;
                }
                e.at=now;e.current=value;e.peak=Math.Max(e.peak,value);dirty=true;
                e.low=value<=e.start+(e.peak-e.start)/4?e.low+1:0;
                if(e.low>=2){e.state=1;t.active[m]=null;urgent=true;}
            }
        }
        var text=new StringBuilder("资源趋势　").Append(tracks.Count).Append(" 个进程，");
        text.Append(longest<11?"正在积累样本（"+longest+" / 11）":"按进程启动时间区分，近 31 次内检查持续增长");
        if(omitted>0)text.Append("，达到记录上限，部分进程或指标未覆盖");
        foreach(var e in events.Where(x=>x.state==0).Take(5))
            text.Append("\r\n关注　").Append(e.app).Append("　").Append(e.Summary()).Append("。缓存和任务变化也会增加占用。");
        return text.ToString();
    }
    static bool Valid(Counter c){return c!=null && c.born>0 && c.privateBytes>=0 && c.handles>=0 && c.threads>0 && !string.IsNullOrEmpty(c.name);}
    internal static List<Episode> Read(string root){
        string path=Path.Combine(root,FileName);
        try{
            if(File.Exists(path) && new FileInfo(path).Length<=64*1024){
                var rows=new JavaScriptSerializer().Deserialize<Episode[]>(RunReports.Read(path));
                if(rows!=null)return rows.Where(e=>e!=null && e.metric>=0 && e.metric<3 && e.state>=0 && e.state<=2 &&
                    e.key!=null && e.key.Length==64 && !string.IsNullOrWhiteSpace(e.app) && e.app.Length<=96 &&
                    e.from>0 && e.found>=e.from && e.at>=e.found && e.at<=DateTime.UtcNow.Ticks &&
                    e.start>=0 && e.current>=0 && e.peak>=Math.Max(e.start,e.current)).Take(MaxEvents).ToList();
            }
        }catch(ArgumentException){}catch(InvalidOperationException){}catch(IOException){}catch(UnauthorizedAccessException){}
        return new List<Episode>();
    }
    internal string Update(string root,long now,Dictionary<int,Counter> rows){
        if(!loaded){
            events.AddRange(Read(root));loaded=true;
            foreach(var e in events)if(e.state==0){e.state=2;urgent=dirty=true;}
        }
        string status=Observe(now,rows);
        if(dirty && (urgent || now-saved>=5*Minute)){
            RunReports.Write(Path.Combine(root,FileName),new JavaScriptSerializer().Serialize(events));
            saved=now;dirty=urgent=false;
        }
        return status;
    }
    internal static void Include(string root,RecentProblems data){
        foreach(var e in Read(root)){
            string context=e.Describe();
            var overlaps=data.facts.Where(f=>f.occurred>=e.from && f.occurred<=e.at && data.Choice(f)!="hide" &&
                ((f.kind=="软件无响应" && string.Equals(f.app,e.app,StringComparison.OrdinalIgnoreCase)) ||
                 f.kind==DesktopPressure.Paging || f.kind==DesktopPressure.Tight || f.kind==DesktopPressure.Disk))
                .Select(f=>f.kind=="软件无响应"?"同名程序无响应":f.kind).Distinct().ToArray();
            if(overlaps.Length>0)context+="\r\n同期记录　"+string.Join("、",overlaps)+"。只表示时间重叠，无法确定因果。";
            data.facts.Add(new ProblemFact{key=e.key,incident=e.key,app=e.app,kind=Kind,identity="",signature="",version="",boot="",
                timeBasis="首次达到条件",occurred=e.found,found=e.found,source=context,original=context+"\r\n"+LimitText,
                gap=LimitText});
        }
    }
    internal const string LimitText="缓存、任务变化也可能导致增长。没有连续窗口或进程退出后不推断泄漏或恢复。";
}
