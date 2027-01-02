using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

// Tray only. Two already requested foreground samples must agree on a focus epoch.
// Never retain image paths, window titles, command lines or PID on disk.
internal sealed class AppUsage {
    const long Second=TimeSpan.TicksPerSecond;
    const int Limit=2*1024*1024;
    const string FileName="foreground.tsv";
    long last,epoch,cached;
    int pid,pending;
    Entry current;
    bool ready;
    readonly string folder;
    readonly GuiGrowth gui=new GuiGrowth();
    internal AppUsage(string folder){this.folder=folder;}
    internal sealed class Entry {
        internal string identity,version;
        internal long born,from,to;
    }
    internal static Entry Resolve(int id,long since){
        using(var p=Process.GetProcessById(id)){
            long born=p.StartTime.ToUniversalTime().Ticks;
            if(born>since || p.HasExited)return null;
            string path=p.MainModule.FileName;
            if(path.Length<4 || path[1]!=':' || new DriveInfo(path.Substring(0,3)).DriveType!=DriveType.Fixed)return null;
            string identity=ProblemFact.Identity(path,Path.GetFileName(path));
            if(identity=="" || File.GetLastWriteTimeUtc(path).Ticks>born)return null;
            var v=FileVersionInfo.GetVersionInfo(path);
            var version=string.Join(".",v.FileMajorPart,v.FileMinorPart,v.FileBuildPart,v.FilePrivatePart);
            if(version=="0.0.0.0" || p.HasExited)return null;
            return new Entry{identity=identity,version=version,born=born};
        }
    }
    // Reserve at most one append while requests are serialized. Run it after rearming the pipe.
    internal Action Prepare(int id,long since,long at){
        long from=last;
        if(since!=epoch || id!=pid || at<=last || at-last>6*Second){
            epoch=since;pid=id;last=at;return null;
        }
        if(id<=0 || since<=0 || since>from || at-from<2*Second)return null;
        last=at;
        if(Interlocked.Exchange(ref pending,1)!=0)return null;
        return delegate{
            var worker=Thread.CurrentThread;
            var previous=worker.Priority;
            try{
                worker.Priority=ThreadPriority.BelowNormal;
                if(cached!=since){
                    current=Resolve(id,since);cached=since;
                }
                if(current!=null){
                    if(!ready){Directory.CreateDirectory(folder);ready=true;}
                    Append(folder,current,from,at);
                    gui.Observe(folder,id,current.born,at);
                }
            }catch(Exception ex){ready=false;Trace.WriteLine("前台样本跳过 "+ex.GetType().Name);}
            finally{Interlocked.Exchange(ref pending,0);worker.Priority=previous;}
        };
    }
    internal static void Append(string folder,Entry e,long from,long to){
        string path=Path.Combine(folder,FileName);
        var info=new FileInfo(path);
        if(info.Exists && info.Length>=Limit){
            string prev=path+".previous";
            if(File.Exists(prev))File.Replace(path,prev,null);else File.Move(path,prev);
        }
        // One short append per confirmed interval. Avoid the StreamWriter and 4 KiB buffer.
        var line=Recorder.Utf8.GetBytes(string.Join("\t",e.identity,e.version,e.born,from,to)+"\r\n");
        using(var file=new FileStream(path,FileMode.Append,FileAccess.Write,FileShare.Read,1))
            file.Write(line,0,line.Length);
    }
    internal static IEnumerable<Entry> Read(string folder,string identity){
        long last=0,now=DateTime.UtcNow.Ticks;
        string prefix=identity+"\t";
        foreach(string suffix in new[]{".previous",""}){
            string path=Path.Combine(folder,FileName+suffix);
            if(!File.Exists(path) || new FileInfo(path).Length>Limit+1024)continue;
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var reader=new StreamReader(file)){
                string line;
                while((line=reader.ReadLine())!=null){
                    if(identity!=null && !line.StartsWith(prefix,StringComparison.Ordinal))continue;
                    var c=line.Split('\t');long born,from,to;Version version;
                    if(c.Length!=5 || (identity==null && (c[0].Length!=64 || !c[0].All(Uri.IsHexDigit))) || !Version.TryParse(c[1],out version) || !long.TryParse(c[2],out born) ||
                        !long.TryParse(c[3],out from) || !long.TryParse(c[4],out to) || born<=0 || born>from ||
                        from<last || to>now || to-from<2*Second || to-from>6*Second)continue;
                    last=to;
                    yield return new Entry{identity=c[0],version=c[1],born=born,from=from,to=to};
                }
            }
        }
    }
    internal static string Stats(IEnumerable<Entry> rows,long pivot,bool after){
        var seen=rows.Where(r=>after?r.from>=pivot:r.to<=pivot).ToArray();
        if(seen.Length==0)return "无有效样本";
        return "前台 "+(seen.Sum(r=>r.to-r.from)/(double)Second).ToString("0.0")+" 秒，观察到启动 "+
            seen.Where(r=>after?r.born>=pivot:r.born<pivot).Select(r=>r.born).Distinct().Count()+" 次";
    }
}
