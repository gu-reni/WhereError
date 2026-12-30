using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

internal sealed class StutterReports {
    internal const string Folder="自动卡顿";
    readonly string root;
    DateTime lastFrame,lastNetwork;
    long seenFrame;
    TrafficWindow previousTraffic;
    sealed class GameReport {
        internal string head,session,key;
        internal DateTime at;
        internal NetworkEvidence evidence;
        internal string Text(string network,bool finished,GameArchive archive=null){
            string body=head;
            if(evidence!=null)body=body.Replace(NetworkSlot,evidence.Text());
            if(!finished)return body+"\r\n等待后续两分钟采样。";
            string tail=MarkWindow(at,at.AddMinutes(2),session,network);
            return body+"\r\n后两分钟\r\n"+(archive==null?tail:archive.Compact(tail));
        }
    }
    const string NetworkSlot="\u001fnetwork\u001f";
    // At most one daily event per trigger type can be awaiting its trailing samples.
    sealed class Day {
        internal readonly List<GameReport> items=new List<GameReport>();
        internal string previous;
    }
    readonly Dictionary<string,Day> days=new Dictionary<string,Day>();
    readonly Dictionary<string,List<GameReport>> pending=new Dictionary<string,List<GameReport>>();
    internal const string Span="帧异常区间　";
    internal const string Clock="yyyy-MM-dd HH:mm:ss.fff";
    static string Local(long ticks){return new DateTime(ticks,DateTimeKind.Utc).ToLocalTime().ToString(Clock,System.Globalization.CultureInfo.InvariantCulture);}
    string GamePath(TrafficWindow t){
        return Path.Combine(root,"reports",Folder,RunReports.FileStamp(new DateTime(t.frameProcessStart,DateTimeKind.Utc))+"_游戏会话_"+t.framePid+"_"+t.frameProcessStart+"_自动卡顿线索.txt");
    }
    long lastControl;
    void RefreshComparison(TrafficWindow t){
        if(t==null || t.scene==null || t.scene.to<=lastControl || t.frameEvidence!=null || t.comparison==null || t.frameProcessStart<=0)return;
        lastControl=t.scene.to;
        string file=GamePath(t);
        if(!File.Exists(file))return;
        string raw=RunReports.Read(file);
        Func<string,string> update=content=>System.Text.RegularExpressions.Regex.Replace(content,@"(?m)^进程对照　[^\r\n]*",m=>"进程对照　"+t.comparison);
        var archive=new GameArchive(raw);
        if(archive.entries.Count==0)return;
        string changed=update(archive.entries[0]);
        if(changed==archive.entries[0])return;
        archive.entries[0]=changed;
        List<GameReport> queue;
        if(pending.TryGetValue(file,out queue)){
            var latest=queue.LastOrDefault(g=>g.key==GameArchive.Key(changed));
            if(latest!=null)latest.head=update(latest.head);
        }
        ReportFiles.Publish(root,file,archive.Save());
    }
    void CompleteGames(string network,DateTime now,TrafficWindow traffic){
        if(pending.Count==0)return;
        foreach(var pair in pending.ToArray()){
            GameArchive archive=null;
            var list=pair.Value;
            if(!File.Exists(pair.Key)){pending.Remove(pair.Key);continue;}
            foreach(var g in list){
                bool done=now>=g.at.AddSeconds(140);
                if(!(g.evidence!=null && g.evidence.Add(traffic)) && !done)continue;
                if(archive==null)archive=new GameArchive(RunReports.Read(pair.Key));
                int i=archive.entries.FindIndex(e=>GameArchive.Key(e)==g.key);
                if(i>=0)archive.entries[i]=g.Text(network,done,archive);
            }
            if(archive==null)continue;
            ReportFiles.Publish(root,pair.Key,archive.Save());
            list.RemoveAll(g=>now>=g.at.AddSeconds(140));
            if(list.Count==0)pending.Remove(pair.Key);
        }
    }
    void RecordGame(TrafficWindow t,string network,NetworkEvidence incident){
        string extra=incident==null?"":NetworkSlot;
        DateTime at=new DateTime(t.frameUtc,DateTimeKind.Utc);
        string file=GamePath(t);
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        if(ReportFiles.Deleted(root,file))return;
        var archive=new GameArchive(File.Exists(file)?RunReports.Read(file):"");
        string interval=Local(t.frameUtc)+" 至 "+Local(t.frameEndUtc);
        if(archive.entries.Any(s=>s.Contains("卡顿记录　"+interval+"　")))return;
        string ms=((t.frameEndUtc-t.frameUtc)/10000.0).ToString("0.###",System.Globalization.CultureInfo.InvariantCulture);
        string first=t.frameEvidence.Split('\r','\n')[0];
        string sessionDir=Path.Combine(root,"sessions",Recorder.BootKey(Recorder.Boot()));
        string head="WhereError · 游戏会话　最近卡顿 "+Local(t.frameUtc)+"　"+first.Split(new[]{"（PID "},StringSplitOptions.None)[0]+"\r\n"+
            "卡顿记录　"+interval+"　"+ms+" ms　"+first+"\r\n本次现场\r\n应用帧提交波动　"+t.frameEvidence+
            "\r\n"+Span+interval+"\r\n最长帧间隔 "+ms+" ms\r\n"+(t.paging??PagingEvidence.Absent)+"\r\n进程对照　"+(t.comparison??"此记录没有可用的进程对照。")+"\r\n"+extra+
            "\r\n帧探测为间歇采样，次数仅代表观测到异常的窗口数。加载或暂停也可能使帧提交中断。\r\n前两分钟\r\n"+archive.Compact(MarkWindow(at.AddMinutes(-2),at,sessionDir,network));
        var report=new GameReport{head=head,key=GameArchive.Key(head),at=at,session=sessionDir,evidence=incident};
        archive.entries.Insert(0,report.Text(network,false));
        ReportFiles.Publish(root,file,archive.Save());
        List<GameReport> queue;
        if(!pending.TryGetValue(file,out queue))pending[file]=queue=new List<GameReport>();
        queue.Add(report);
    }
    internal StutterReports(string root){this.root=root;}
    internal static bool NetworkSpike(NetRound[] rows){return ProbeBurst.Find(rows)!=null;}
    sealed class NetworkEvidence {
        readonly NetRound[] rows;
        readonly ProbeBurst spike;
        readonly TrafficWindow[] matches;
        internal readonly DateTime start,end;
        internal NetworkEvidence(NetRound[] rounds,ProbeBurst found){
            rows=rounds;spike=found;matches=new TrafficWindow[Math.Min(rounds.Length,found.count)];
            start=rows[rows.Length-matches.Length].at;end=rows.Last().at;
        }
        internal bool Add(TrafficWindow t){
            if(t==null || t.end<start.Ticks || t.start>end.Ticks)return false;
            bool changed=false;
            for(int i=0;i<matches.Length;i++){
                if(matches[i]!=null || !NetworkMonitor.Covers(t,rows[rows.Length-matches.Length+i]))continue;
                matches[i]=t;changed=true;
            }
            return changed;
        }
        internal string Text(){
            var last=rows.Last();
            var b=new StringBuilder(RunReports.Stamp(end)+"　网络探测波动　两个公网目标连续两轮同时恶化。最近一轮 "+
                NetworkMonitor.Delay(last.first)+" / "+NetworkMonitor.Delay(last.second)+"，网关 "+NetworkMonitor.Delay(last.gateway)+"。");
            b.Append("\r\n网络对照　"+spike.Summary(last));
            int covered=0;TrafficWindow window=null;TrafficRate process=null;NetRound point=null;
            for(int i=0;i<matches.Length;i++){
                var r=rows[rows.Length-matches.Length+i];
                b.Append("\r\n异常轮次　网关 "+NetworkMonitor.Delay(r.gateway)+"，公网 A "+NetworkMonitor.Delay(r.first)+"，公网 B "+NetworkMonitor.Delay(r.second));
                if(matches[i]==null)continue;
                covered++;
                var candidate=matches[i].top.FirstOrDefault(p=>NetworkMonitor.Substantial(p.up,r.up) || NetworkMonitor.Substantial(p.down,r.down));
                if(candidate!=null){window=matches[i];process=candidate;point=r;}
            }
            b.Append("\r\n网络异常首轮　"+Local(start.Ticks));
            b.Append("\r\n本次判断　"+ReportBrief.Network(rows,window,spike));
            b.Append("\r\n进程流量覆盖　覆盖 "+covered+"/"+matches.Length+" 轮。");
            if(process==null)b.Append(covered==0?"无同期有效样本，无法判断带宽争用。":"已覆盖轮次未发现明显争用，未采样时段未知。");
            else{
                string direction=NetworkMonitor.Substantial(process.down,point.down)?"下行":"上行";
                b.Append(Local(point.at.Ticks)+" "+direction+"，进程 "+Mbps(direction=="下行"?process.down:process.up)+" Mbps，网卡 "+Mbps(direction=="下行"?point.down:point.up)+" Mbps。");
                b.Append("\r\n进程上行 "+Mbps(process.up)+" Mbps，进程下行 "+Mbps(process.down)+" Mbps\r\n网卡上行 "+Mbps(point.up)+" Mbps，网卡下行 "+Mbps(point.down)+" Mbps");
            }
            return b.ToString();
        }
    }
    void WriteDaily(string file,Day day,string network,DateTime now){
        var current=new List<string>();
        foreach(var item in day.items.OrderByDescending(g=>g.at)){
            bool done=item.session==null || now>=item.at.AddSeconds(140);
            if(done && item.session!=null){
                item.head=item.Text(network,true);item.session=null;item.evidence=null;
            }
            current.Add(done?item.head:item.Text(network,false));
        }
        ReportFiles.Publish(root,file,string.Join(RunReports.Divider,current)+day.previous);
        if(day.items.All(g=>g.session==null))days.Remove(file);
    }
    void RecordDaily(DateTime at,string network,string text,NetworkEvidence incident,DateTime now){
        string session=Path.Combine(root,"sessions",Recorder.BootKey(Recorder.Boot()));
        string file=Path.Combine(root,"reports",Folder,RunReports.FileStamp(at).Substring(0,10)+"_00-00-00_当日汇总_自动卡顿线索.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        file=ReportFiles.NextBucket(root,file);
        Day day;
        if(!days.TryGetValue(file,out day))day=new Day{previous=File.Exists(file)?RunReports.Divider+RunReports.Read(file):""};
        if(incident!=null && day.previous.Contains("网络异常首轮　"+Local(incident.start.Ticks)))return;
        days[file]=day;
        string head="WhereError · 自动卡顿线索　"+RunReports.Stamp(at)+"\r\n"+text+
            "\r\n探测目标与游戏线路可能不同，帧提交间隔也会受加载、切换窗口影响。\r\n前两分钟\r\n"+MarkWindow(at.AddMinutes(-2),at,session,network);
        day.items.Add(new GameReport{head=head,at=at,session=session,evidence=incident});
        WriteDaily(file,day,network,now);
    }
    internal void Observe(DateTime now,NetRound[] rounds,TrafficWindow traffic){
        string network=Path.Combine(root,NetworkMonitor.ReportName);
        CompleteGames(network,now,traffic);
        if(days.Count>0)foreach(var pair in days.ToArray()){
            bool refresh=false;
            foreach(var g in pair.Value.items)
                if(g.session!=null && ((g.evidence!=null && g.evidence.Add(traffic)) || now>=g.at.AddSeconds(140)))refresh=true;
            if(refresh)WriteDaily(pair.Key,pair.Value,network,now);
        }
        RefreshComparison(traffic);
        NetworkEvidence incident=null;
        if(now-lastNetwork>=TimeSpan.FromMinutes(5)){
            var spike=rounds.Length==0?null:rounds.Last().burst??ProbeBurst.Find(rounds);
            if(spike!=null && spike.count<=rounds.Length){
                incident=new NetworkEvidence(rounds,spike);
                incident.Add(traffic);
                incident.Add(previousTraffic);
                lastNetwork=now;
            }
        }
        if(traffic!=null && traffic.top!=null && traffic.status==null)previousTraffic=traffic;
        if(previousTraffic!=null && now.Ticks-previousTraffic.end>TimeSpan.TicksPerMinute)previousTraffic=null;
        if(traffic!=null && traffic.frameEvidence!=null && traffic.frameUtc>seenFrame && traffic.frameUtc<=now.Ticks && now.Ticks-traffic.frameUtc<TimeSpan.TicksPerMinute){
            seenFrame=traffic.frameUtc;
            bool game=traffic.framePid>0 && traffic.frameProcessStart>0 && traffic.frameEndUtc>traffic.frameUtc;
            bool overlap=incident!=null && traffic.frameUtc<=incident.end.Ticks && traffic.frameEndUtc>=incident.start.Ticks;
            if(game){
                RecordGame(traffic,network,overlap?incident:null);
                if(overlap)incident=null;
            }else if(now-lastFrame>=TimeSpan.FromMinutes(5)){
                RecordDaily(new DateTime(traffic.frameUtc,DateTimeKind.Utc),network,"应用帧提交波动　"+traffic.frameEvidence,null,now);
                lastFrame=now;
            }
        }
        if(incident!=null)RecordDaily(incident.start,network,NetworkSlot,incident,now);
    }
    static string Mbps(double rate){return (rate*8/1000000).ToString("0.###",System.Globalization.CultureInfo.InvariantCulture);}
    internal static string FrameCoverage(IEnumerable<FrameScene> scenes,DateTime from,DateTime to){
        var b=new StringBuilder("帧采集覆盖").AppendLine();
        long cursor=from.Ticks;
        Action<long,long,string> add=(a,z,label)=>{
            a=Math.Max(a,cursor);z=Math.Min(z,to.Ticks);if(z<=a)return;
            if(a>cursor)b.AppendLine(Local(cursor)+" 至 "+Local(a)+"　无覆盖记录，状态未知");
            b.AppendLine(Local(a)+" 至 "+Local(z)+"　"+label);cursor=z;
        };
        var windows=scenes.Where(s=>s!=null && s.from>0 && s.to>=s.from).OrderBy(s=>s.from).ToArray();
        for(int i=0;i<windows.Length;i++){
            var s=windows[i];
            if(s.networkFrom>0)add(s.networkFrom,s.networkTo,"计划内未采样");

            add(s.from,s.to,s.state);
            long stop=i+1==windows.Length?s.pauseUntil:Math.Min(s.pauseUntil,windows[i+1].networkFrom>0?windows[i+1].networkFrom:windows[i+1].from);
            add(Math.Max(s.to,s.pauseFrom),stop,"计划内未采样");
        }
        add(cursor,to.Ticks,"无覆盖记录，状态未知");
        return b.ToString();
    }
    internal static string MarkWindow(DateTime from,DateTime to,string session,string networkPath){
        var samples=new List<Sample>();var scenes=new List<FrameScene>();
        if(Directory.Exists(session))foreach(var path in Directory.GetFiles(session,"*.log").OrderByDescending(p=>p)){
            long first;
            if(!long.TryParse(Path.GetFileName(path).Split('-')[0],out first) || first>to.AddMinutes(1).Ticks)continue;
            try{
                using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var reader=new StreamReader(stream)){
                    string line;
                    while((line=reader.ReadLine())!=null){
                        var s=Recorder.Decode(line);
                        if(s!=null && s.scene!=null && s.scene.pauseUntil>=from.Ticks && s.scene.from<=to.Ticks)scenes.Add(s.scene);
                        if(s!=null && s.utc>=from.Ticks && s.utc<=to.Ticks)samples.Add(s);
                    }
                }
            }catch(FileNotFoundException){}
            if(first<=from.AddMinutes(-1).Ticks)break;
        }
        var b=new StringBuilder(IncidentDetails.Timeline(samples,new Fact[0],from,to)).Append(FrameCoverage(scenes,from,to)).AppendLine("网络探测");
        bool seen=false,include=false,hasNetwork=false;
        if(File.Exists(networkPath))foreach(string line in RunReports.Read(networkPath).Split('\n')){
            if(line.StartsWith("近期时间线")){seen=true;continue;}
            if(!seen)continue;
            DateTime time;
            if(line.Length>=19 && DateTime.TryParseExact(line.Substring(0,19),"yyyy-MM-dd HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.AssumeLocal,out time)){
                var utc=time.ToUniversalTime();include=utc>=from.AddSeconds(-1) && utc<=to;
                if(include){b.AppendLine(line.TrimEnd());hasNetwork=true;}
            }else if(include && line.StartsWith("    "))b.AppendLine(line.TrimEnd());
        }
        if(!hasNetwork)b.AppendLine("此时段没有已落盘的网络探测。");
        return b.ToString();
    }
}
