using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// Only queried from the detail view. No polling, writes or permanent cache.
internal static class RecurringPatterns {
    const long Second=TimeSpan.TicksPerSecond;
    const int Limit=4096;
    const string Missing="共同线索 · 数据不足\r\n";
    const string Limits="采样有间隔，未观测时段未知。供电、操作及场景可能不同。同期出现不能证明因果。";
    internal sealed class Window {
        internal long from,to,at,born,incident;
        internal string mode;
        internal bool bad,brief;
        internal int[] values={-1,-1,-1,-1};
    }
    static readonly string[] Labels={"CPU 占用 ≥ 90%","物理内存占用 ≥ 90%","内存提交率 ≥ 90%","集中缺页"};
    static readonly string[] Advice={
        "等后台计算任务结束后，在相同场景复测。",
        "保存工作，关闭一个不用的大型文档后复测。",
        "保存工作，关闭一个不用的大型程序后复测。",
        "保存工作，关闭一个占用内存较多的后台应用后复测。"
    };
    static int High(Sample s,string key){
        double value;
        if(s.metrics==null || !s.metrics.TryGetValue(key,out value) || !(value>=0 && value<=100))return -1;
        return value>=90?1:0;
    }
    static bool SameApp(string name,string exe){
        if(string.IsNullOrEmpty(name) || string.IsNullOrEmpty(exe))return false;
        return name.Equals(exe,StringComparison.OrdinalIgnoreCase) || (name+".exe").Equals(exe,StringComparison.OrdinalIgnoreCase);
    }
    static bool Covers(Dictionary<long,AppUsage.Entry> usage,long key,FrameScene scene,out AppUsage.Entry row){
        return usage.TryGetValue(key,out row) && row.from<=scene.from && row.to>=scene.to &&
            row.born<=scene.focusSince && scene.from-row.from<=Second && row.to-scene.to<=Second;
    }
    static List<Window> Journal(string session,ProblemFact target,long gameStart,Dictionary<long,AppUsage.Entry> usage,ref int gaps){
        var windows=new List<Window>();
        if(session==null || !Directory.Exists(session))return windows;
        var seen=new HashSet<long>();
        long now=DateTime.UtcNow.Ticks;
        foreach(string file in Directory.EnumerateFiles(session,"*.log").Take(12).OrderByDescending(f=>f).Take(8)){
            using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var reader=new StreamReader(stream)){
                long end=stream.Length;
                if(end>2*1024*1024){gaps++;continue;}
                string line;
                while((line=reader.ReadLine())!=null){
                    if(stream.Position>end){gaps++;break;}
                    if(line.IndexOf(" {\"scene\":null,",StringComparison.Ordinal)==44)continue;
                    var s=line.Length<=128*1024?Recorder.Decode(line):null;
                    if(s==null){gaps++;continue;}
                    var scene=s.scene;
                    if(scene==null || !SameApp(scene.app,target.app))continue;
                    if(scene.from<=0 || scene.to<=scene.from || scene.to-scene.from<2*Second || scene.to-scene.from>6*Second ||
                        s.utc<scene.to || s.utc>now || s.utc-scene.to>8*Second ||
                        scene.focusSince<=0 || scene.focusSince>scene.from ||
                        scene.state=="采集失败" || scene.state=="采集丢失" || string.IsNullOrEmpty(scene.state) ||
                        Tracking.Mode(scene)==Tracking.Legacy){gaps++;continue;}
                    var w=new Window{from=scene.from,to=scene.to,at=s.utc,mode=Tracking.Mode(scene),
                        bad=scene.state=="已采样，发现帧异常",brief=scene.state==ProcessTraffic.Short};
                    if(gameStart!=0){
                        if(scene.gameStart!=gameStart || gameStart>scene.focusSince ||
                            (!w.bad && !w.brief && scene.state!="已采样，未发现帧异常"))continue;
                        w.born=gameStart;
                        if(scene.pagingState==1)w.values[3]=scene.concentrated?1:0;
                    }else{
                        // The service and tray bracket the same observation with a few ms of skew.
                        AppUsage.Entry row;
                        if(!Covers(usage,scene.to/Second,scene,out row) && !Covers(usage,scene.to/Second+1,scene,out row))continue;
                        w.born=row.born;
                    }
                    if(!seen.Add(scene.to))continue;
                    w.values[0]=High(s,"CPU load %");
                    w.values[1]=High(s,"Memory load %");
                    w.values[2]=High(s,"Memory commit %");
                    windows.Add(w);
                    if(windows.Count==Limit){gaps++;return windows;}
                }
            }
        }
        return windows;
    }
    // The rolling journal may already have expired. A game archive includes its process
    // start time. Rejoin only that session, never all games sharing an executable name.
    static void Supplement(string root,ProblemFact target,long start,List<Window> windows,ref int gaps){
        string path=Path.Combine(root,"games.tsv");
        foreach(string name in new[]{path,path+".previous"})
            if(File.Exists(name) && new FileInfo(name).Length>4*1024*1024+1024){gaps++;return;}
        var seen=new HashSet<long>(windows.Select(w=>w.to));
        string session=start.ToString(CultureInfo.InvariantCulture);
        long now=DateTime.UtcNow.Ticks;
        foreach(var r in Tracking.Rounds(root)){
            long to=r.at.Ticks,from=to-r.ms*TimeSpan.TicksPerMillisecond;
            if(r.session!=session || !SameApp(r.name,target.app) || seen.Contains(to))continue;
            if(r.mode==Tracking.Legacy || r.ms<2000 || r.ms>6000 || r.focus<start || r.focus>from ||
                r.intervals<44 || to>now || r.peak<=0 || (r.bad && r.brief)){gaps++;continue;}
            if(windows.Count>=Limit){gaps++;break;}
            var w=new Window{from=from,to=to,at=to,born=start,mode=r.mode,bad=r.bad,brief=r.brief};
            w.values[3]=r.paging;
            windows.Add(w);
        }
    }
    static Window Match(List<Window> windows,long tick,bool game){
        // Window list is newest first. Reports round the start of the pause to ms.
        return windows.FirstOrDefault(w=>game?
            (w.bad || w.brief) && tick>=w.from-TimeSpan.TicksPerMillisecond && tick<=w.to:
            w.at<=tick && tick-w.to<=30*Second);
    }
    static bool Clear(long[] events,Window w){
        int pos=Array.BinarySearch(events,w.from-60*Second);
        return pos<0 && (~pos==events.Length || events[~pos]>w.at+60*Second);
    }
    static string Summary(List<Window> cases,List<Window> controls,bool game,string mode,bool brief,int gaps,bool incomplete,bool marked){
        int min=game?10:3;
        var b=new StringBuilder("反复出现的线索 · "+mode).AppendLine();
        b.AppendLine(game?"同一游戏进程，"+(brief?"仅统计单次明显停顿。":"仅统计帧异常，另计的短停顿不参与对照。"):
            "同一次开机、同程序身份、同版本、同故障签名。取故障前 30 秒内最近的已核对前台窗口。");
        b.AppendLine("独立故障 "+cases.Count+" 次　"+(game?"未发现帧异常":"前台持续且未见同程序故障")+"的对照 "+controls.Count+" 窗。");
        b.AppendLine("相距不足 60 秒的故障合并，对照避开已知事件前后 60 秒。只比较有读数的窗口。");
        if(marked)b.AppendLine("仅比较所选故障与相邻手动变更记录之间的同一阶段。");
        if(gaps>0)b.AppendLine("跳过损坏、截断或不可比记录 "+gaps+" 项。");
        if(incomplete)b.AppendLine("有报告未加载，请先补齐记录再判断。");
        b.AppendLine();
        int best=-1;double advantage=0;
        bool enough=false;
        for(int i=0;i<(game?4:3);i++){
            int n=cases.Count(w=>w.values[i]>=0),hit=cases.Count(w=>w.values[i]==1);
            int k=controls.Count(w=>w.values[i]>=0),baseHit=controls.Count(w=>w.values[i]==1);
            b.AppendLine(Labels[i]+"　故障 "+(n>0?hit+"/"+n:"未知")+"　对照 "+(k>0?baseHit+"/"+k:"未知"));
            if(n<min || k<10)continue;
            enough=true;
            double rate=(double)hit/n,reference=(double)baseHit/k;
            if(hit>=2 && rate>=0.5 && rate-reference>=0.25 && rate-reference>advantage){
                advantage=rate-reference;best=i;
            }
        }
        b.AppendLine();
        if(!enough || incomplete)b.AppendLine("数据不足。每项至少需要 "+min+" 个故障窗口和 10 个对照窗口。");
        else if(best>=0){
            var level=EvidenceGrade.Association(cases.Count(w=>w.values[best]==1),cases.Count(w=>w.values[best]>=0),
                controls.Count(w=>w.values[best]>=0),controls.Count(w=>w.values[best]==1),min);
            b.AppendLine(level+"　优先核对　"+Labels[best]+" 在故障时更常见。"+Advice[best]);
            b.AppendLine(EvidenceGrade.Explain(level));
        }
        else b.AppendLine("已有对照中未见明显偏向故障窗口的重复线索。");
        b.AppendLine("筛选条件为至少半数故障窗口出现，且比对照高至少 25 个百分点。CPU 与内存取窗口结束后 8 秒内的系统采样。");
        return b.Append(Limits).ToString();
    }
    // Issue follow-ups store UTC; the original game repair log stores local wall time.
    static void Bound(string folder,ProblemFact target,bool game,ref long from,ref long to){
        string path=Path.Combine(folder,game?"repairs.tsv":"followup.tsv");
        if(!File.Exists(path))return;
        if(new FileInfo(path).Length>1024*1024)throw new IOException("变更记录超出读取上限。");
        string key=game?target.app:Followup.Key(target,true);
        foreach(var mark in Tracking.History(path)){
            if(!string.Equals(mark.name,key,StringComparison.OrdinalIgnoreCase))continue;
            long time=game?mark.time.ToUniversalTime().Ticks:mark.time.Ticks;
            if(time<=target.occurred)from=Math.Max(from,time);
            else to=Math.Min(to,time);
        }
    }
    internal static string View(string root,string folder,RecentProblems data,ProblemFact target){
        try{return Analyze(root,folder,data,target);}
        catch(IOException){return Missing+"采样文件已更替或暂时无法读取，请刷新后重试。";}
        catch(UnauthorizedAccessException){return Missing+"无法读取本机采样文件。";}
    }
    internal static string Analyze(string root,string folder,RecentProblems data,ProblemFact target,
        Func<List<Window>,List<Window>,long,string> compare=null){
        if(target==null || data.Choice(target)!="")return Missing+"已排除或单独拆分的记录不参与比较。";
        bool game=target.kind=="游戏卡顿";
        if(!game && target.kind!="软件闪退" && target.kind!="软件无响应")return Missing+"当前支持同签名软件闪退、无响应和同一游戏会话的卡顿。";
        if(target.occurred<=0 || target.occurred>DateTime.UtcNow.Ticks)return Missing+"发生时间无法核对。";
        long start=0;
        string session;
        var usage=new Dictionary<long,AppUsage.Entry>();
        if(game){
            var m=Regex.Match(Path.GetFileName(target.path)??"",@"_游戏会话_\d+_(\d+)_自动卡顿线索\.txt$");
            if(!m.Success || !long.TryParse(m.Groups[1].Value,out start) || start<=0 || start>target.occurred)
                return Missing+"会话缺少可靠的进程启动时间。";
            session=SymptomReport.Session(root,new DateTime(target.occurred,DateTimeKind.Utc));
        }else{
            DateTime boot;
            if(!Followup.Specific(data,target) || !Regex.IsMatch(target.identity,"^[0-9A-F]{64}$") ||
                string.IsNullOrEmpty(target.version) || !DateTime.TryParseExact(target.boot,"yyyyMMddTHHmmss",CultureInfo.InvariantCulture,DateTimeStyles.None,out boot))
                return Missing+"软件身份、版本、签名或开机标识不足。";
            session=Path.Combine(root,"sessions",target.boot);
            foreach(var row in AppUsage.Read(folder,target.identity))
                if(row.version==target.version && row.born>=boot.Ticks)usage[row.to/Second]=row;
            if(usage.Count==0)return Missing+"没有同程序同版本的前台观测，无法建立对照。";
        }
        var related=data.facts.Where(f=>game?f.path==target.path && f.kind==target.kind:
            f.boot==target.boot && (f.identity==target.identity || SameApp(f.app,target.app))).ToArray();
        var events=related.Select(f=>f.occurred).OrderBy(t=>t).ToArray();
        long from=0,to=DateTime.MaxValue.Ticks;
        Bound(folder,target,game,ref from,ref to);
        bool marked=from>0 || to<DateTime.MaxValue.Ticks;
        var matching=related.Where(f=>f.occurred>=from && f.occurred<to && data.Choice(f)=="" && (game || f.identity==target.identity && f.version==target.version &&
            f.kind==target.kind && string.Equals(f.signature,target.signature,StringComparison.OrdinalIgnoreCase)))
            .GroupBy(f=>f.incident).Select(g=>g.OrderByDescending(f=>f.occurred).First()).OrderByDescending(f=>f.occurred).ToArray();
        if(matching.Length<2)return Missing+(marked?"同一变更阶段":"当前范围")+"只有一次可核对的故障。请加载更早记录或等待再次发生。";
        if(matching.Length>256)return Missing+"同类事件过多，无法可靠区分独立故障。";
        int gaps=0;
        var windows=Journal(session,target,start,usage,ref gaps);
        if(game)Supplement(root,target,start,windows,ref gaps);
        if(marked)windows.RemoveAll(w=>w.from<from || w.at>=to);
        windows.Sort((a,b)=>b.to.CompareTo(a.to));
        var anchor=Match(windows,target.occurred,game);
        if(anchor==null)return Missing+"本次故障缺少有效的同期前台窗口，采样可能已轮换。"+Limits;
        var cases=new List<Window>();
        long last=0;
        foreach(var f in matching){
            var w=Match(windows,f.occurred,game);
            if(w==null || w.mode!=anchor.mode || (game && w.brief!=anchor.brief))continue;
            if(last==0 || last-f.occurred>=60*Second){w.incident=f.occurred;cases.Add(w);}
            last=f.occurred;
        }
        var controls=new List<Window>();
        var later=new Dictionary<long,long>();
        foreach(var w in windows){
            if(w.mode!=anchor.mode)continue;
            long next;
            bool continued=game || (later.TryGetValue(w.born,out next) && next-w.to<=45*Second);
            later[w.born]=w.to;
            if(continued && !w.bad && !w.brief && Clear(events,w))controls.Add(w);
        }
        if(compare!=null)return compare(cases,controls,from);
        return Summary(cases,controls,game,anchor.mode,anchor.brief,gaps,data.skipped>0 || !string.IsNullOrEmpty(data.warning),marked);
    }
}
