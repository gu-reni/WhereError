using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

internal sealed class StutterReports {
    internal const string Folder="自动卡顿";
    readonly string root;
    // Reuse only exact, previously verified journal rows while incidents overlap.
    readonly Dictionary<string,Sample> recentRows=new Dictionary<string,Sample>(StringComparer.Ordinal);
    DateTime lastUse;
    DateTime lastFrame,lastNetwork;
    long seenFrame;
    TrafficWindow previousTraffic;
    const string Waiting="\r\n等待后续两分钟采样。\r\n补齐范围　";
    // Share a bounded slice when several interrupted events overlap.
    sealed class RecoveryWindow {
        string source;
        DateTime from,to;
        readonly List<Sample> samples=new List<Sample>();
        readonly List<FrameScene> scenes=new List<FrameScene>();
        internal string Tail(string session,DateTime at){
            DateTime end=at.AddMinutes(2);
            if(session!=source || at<from || end>to){
                samples.Clear();scenes.Clear();
                from=at.AddMinutes(-2);to=end.AddMinutes(2);
                ReadWindow(from,to,session,samples,scenes);
                source=session;
            }
            return DescribeWindow(at,end,null,samples.Where(s=>s.utc>=at.Ticks && s.utc<=end.Ticks).ToList(),
                scenes.Where(s=>Math.Max(s.to,s.pauseUntil)>=at.Ticks && s.from<=end.Ticks).ToList());
        }
    }
    sealed class GameReport {
        internal string interrupted;
        internal string head,session,key;
        internal DateTime at;
        internal NetworkEvidence evidence;
        internal string Text(string network,bool finished,GameArchive archive=null,RecoveryWindow recovery=null,Dictionary<string,Sample> cache=null){
            string body=head;
            if(evidence!=null)body=body.Replace(NetworkSlot,evidence.Text());
            if(!finished)return body+Waiting+Path.GetFileName(session)+" "+at.Ticks+" "+at.AddSeconds(140).Ticks;
            string tail=recovery!=null?recovery.Tail(session,at):MarkWindow(at,at.AddMinutes(2),session,interrupted==null?network:null,cache);
            if(interrupted!=null)body+="\r\n"+interrupted+"。仅恢复原启动已保存的采样，缺失的网络及进程数据无法补回。";
            return body+"\r\n后两分钟\r\n"+(archive==null?tail:archive.Compact(tail));
        }
    }
    // Recovery is bounded to recent reports, runs once before the network worker starts
    // publishing, and never trusts a path supplied by the report.
    internal void Recover(DateTime now,DateTime boot){
        string folder=Path.Combine(root,"reports",Folder);
        if(!Directory.Exists(folder) || (File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)return;
        var recovery=new RecoveryWindow();
        foreach(var info in new DirectoryInfo(folder).GetFiles("*_自动卡顿线索.txt")
            .Where(f=>f.LastWriteTimeUtc>=now.AddDays(-7) && (f.Attributes&FileAttributes.ReparsePoint)==0)
            .OrderByDescending(f=>f.LastWriteTimeUtc).Take(32)){
            try{
                string file=info.FullName;
                if(ReportFiles.Deleted(root,file))continue;
                string raw=RunReports.Read(file);
                if(!raw.Contains(Waiting))continue;
                var archive=GameArchive.IsGame(file)?new GameArchive(raw):null;
                if(archive==null && !FaultChart.Daily(file))continue;
                var items=archive==null?RunReports.Sections(raw).ToList():archive.entries;
                var active=new List<GameReport>();bool changed=false;
                for(int i=0;i<items.Count;i++){
                    int pos=items[i].LastIndexOf(Waiting,StringComparison.Ordinal);
                    if(pos<0)continue;
                    string head=items[i].Substring(0,pos);
                    var fields=items[i].Substring(pos+Waiting.Length).Trim().Split(' ');
                    DateTime origin;long at,deadline;
                    if(fields.Length!=3 || !DateTime.TryParseExact(fields[0],"yyyyMMddTHHmmss",System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AssumeUniversal|System.Globalization.DateTimeStyles.AdjustToUniversal,out origin) ||
                        !long.TryParse(fields[1],out at) || !long.TryParse(fields[2],out deadline) || at<origin.Ticks || at<TimeSpan.TicksPerDay || at>now.Ticks ||
                        deadline-at!=140*TimeSpan.TicksPerSecond || origin>boot.AddSeconds(1)){
                        items[i]=head+"\r\n补齐已结束，原启动或时间范围无法确认。";changed=true;continue;
                    }
                    string dir=Path.Combine(root,"sessions",Recorder.BootKey(origin));
                    if(!Directory.Exists(dir) || (File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0){
                        items[i]=head+"\r\n补齐已结束，原启动日志不可用，后续采样缺失。";changed=true;continue;
                    }
                    bool same=fields[0]==Recorder.BootKey(boot);
                    var report=new GameReport{head=head,at=new DateTime(at,DateTimeKind.Utc),session=dir,key=GameArchive.Key(head),
                        interrupted=same?"记录服务曾中断":"已跨启动，未使用本次开机采样"};
                    if(!same || now.Ticks>=deadline){
                        items[i]=report.Text(null,true,archive,recovery);changed=true;
                    }else active.Add(report);
                }
                if(changed)ReportFiles.Publish(root,file,archive==null?string.Join(RunReports.Divider,items):archive.Save());
                if(active.Count==0)continue;
                if(archive!=null)pending[file]=active;
                else{
                    var day=new Day{previous=""};
                    day.items.AddRange(active);
                    var rest=items.Where(s=>!s.Contains(Waiting)).ToArray();
                    if(rest.Length>0)day.previous=RunReports.Divider+string.Join(RunReports.Divider,rest);
                    days[file]=day;
                }
            }catch(ArgumentException){continue;}catch(IOException){CaptureHealth.WriteFailure();}catch(UnauthorizedAccessException){CaptureHealth.WriteFailure();}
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
        if(t==null || t.scene==null || t.scene.to<=lastControl || t.frameEvidence!=null ||
            (t.comparison==null && t.updates==null) || t.frameProcessStart<=0)return;
        string file=GamePath(t);
        if(!File.Exists(file) || ReportFiles.Deleted(root,file))return;
        var archive=new GameArchive(RunReports.Read(file));
        var additions=new Dictionary<int,string>();
        Action<long,string> add=(at,note)=>{
            int n=archive.entries.FindIndex(e=>e.Contains("进程对照　") &&
                (at==0 || e.Contains(Span+Local(at))) &&
                (t.scene.mode==null || e.Contains("采样模式　"+t.scene.mode+"\r\n")));
            if(n<0 || archive.entries[n].Contains(note))return;
            string old;additions.TryGetValue(n,out old);additions[n]=old+"\r\n"+note;
        };
        if(t.updates!=null)foreach(var pair in t.updates){
            long tick;if(!long.TryParse(pair.Key,out tick) || tick<=0 || tick>t.scene.to)continue;
            string[] rows=pair.Value.Split('\n');
            add(tick,"后续内存对照　"+rows[0].Split('｜')[0].Replace(PagingEvidence.Prefix,"")+"　"+
                (rows.FirstOrDefault(l=>l.StartsWith("内存对照　"))??"").Trim().Replace("内存对照　",""));
        }
        if(t.comparison!=null)add(t.controlFor,"后续进程对照\r\n进程对照　"+t.comparison);
        List<GameReport> queue;pending.TryGetValue(file,out queue);
        foreach(var pair in additions){
            Func<string,string> update=entry=>{
                int pos=entry.IndexOf("\r\n前两分钟",StringComparison.Ordinal);
                return pos<0?entry+pair.Value:entry.Insert(pos,pair.Value);
            };
            string entryText=archive.entries[pair.Key];
            var waiting=queue==null?null:queue.FirstOrDefault(g=>g.key==GameArchive.Key(entryText));
            if(waiting!=null)waiting.head=update(waiting.head);
            archive.entries[pair.Key]=update(entryText);
        }
        if(additions.Count>0)ReportFiles.Publish(root,file,archive.Save());
        lastControl=t.scene.to;
    }
    void Fill(GameReport g,GameArchive archive,string network,bool done,DateTime now){
        int i=archive.entries.FindIndex(e=>GameArchive.Key(e)==g.key);
        if(i>=0){archive.entries[i]=g.Text(network,done,archive,null,recentRows);lastUse=now;}
    }
    void CompleteGames(string network,DateTime now,TrafficWindow traffic,string incoming){
        if(pending.Count==0)return;
        foreach(var pair in pending.ToArray()){
            if(pair.Key==incoming)continue;
            GameArchive archive=null;
            var list=pair.Value;
            if(!File.Exists(pair.Key)){pending.Remove(pair.Key);continue;}
            foreach(var g in list){
                bool done=now>=g.at.AddSeconds(140);
                if(!(g.evidence!=null && g.evidence.Add(traffic)) && !done)continue;
                if(archive==null)archive=new GameArchive(RunReports.Read(pair.Key));
                Fill(g,archive,network,done,now);
            }
            if(archive==null)continue;
            ReportFiles.Publish(root,pair.Key,archive.Save());
            list.RemoveAll(g=>now>=g.at.AddSeconds(140));
            if(list.Count==0)pending.Remove(pair.Key);
        }
    }
    void RecordGame(TrafficWindow t,string network,NetworkEvidence incident,DateTime now){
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
        // Fold due tails and the incoming incident into a single atomic publish.
        List<GameReport> queue;
        if(pending.TryGetValue(file,out queue))foreach(var g in queue){
            bool done=now>=g.at.AddSeconds(140);
            if((g.evidence!=null && g.evidence.Add(t)) || done)Fill(g,archive,network,done,now);
        }
        bool compact=first.Contains(ProcessTraffic.Short) && incident==null;
        string head="WhereError · 游戏会话　最近卡顿 "+Local(t.frameUtc)+"　"+first.Split(new[]{"（PID "},StringSplitOptions.None)[0]+"\r\n"+
            "卡顿记录　"+interval+"　"+ms+" ms　"+first+"\r\n本次现场\r\n应用帧提交波动　"+t.frameEvidence+
            "\r\n"+Span+interval+"\r\n最长帧间隔 "+ms+" ms\r\n";
        head+="采样模式　"+Tracking.Mode(t.scene)+"\r\n";
        if(root==Recorder.DefaultRoot){
            string disk=FaultContext.CheckDisk(at);
            if(disk!="")head+=disk+"\r\n";
        }
        if(compact){
            archive.entries.Insert(0,head+"短停顿摘要　前台与前后帧已确认，不计入旧版卡顿率。\r\n"+
                (t.paging??PagingEvidence.Absent)+"\r\n进程对照　"+(t.comparison??"缺少同期进程计数。"));
            ReportFiles.Publish(root,file,archive.Save());
            if(queue!=null)queue.RemoveAll(g=>now>=g.at.AddSeconds(140));
            return;
        }
        var samples=new List<Sample>();var scenes=new List<FrameScene>();
        ReadWindow(at.AddMinutes(-2),at,sessionDir,samples,scenes,recentRows);lastUse=at;
        head+=
            Bottleneck.Graphics(samples,t.scene,t.frameUtc)+"\r\n";
        head+=(t.paging??PagingEvidence.Absent)+"\r\n进程对照　"+(t.comparison??"此记录没有可用的进程对照。")+"\r\n"+extra+
            "\r\n帧探测为间歇采样，次数仅代表观测到异常的窗口数。加载或暂停也可能使帧提交中断。\r\n前两分钟\r\n"+archive.Compact(DescribeWindow(at.AddMinutes(-2),at,network,samples,scenes));
        var report=new GameReport{head=head,key=GameArchive.Key(head),at=at,session=sessionDir,evidence=incident};
        archive.entries.Insert(0,report.Text(network,false));
        ReportFiles.Publish(root,file,archive.Save());
        if(queue==null)pending[file]=queue=new List<GameReport>();
        else queue.RemoveAll(g=>now>=g.at.AddSeconds(140));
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
        if(incident!=null){
            string marker="网络异常首轮　"+Local(incident.start.Ticks);
            if(day.previous.Contains(marker) || day.items.Any(g=>g.head.Contains(marker)))return;
        }
        days[file]=day;
        string head="WhereError · 自动卡顿线索　"+RunReports.Stamp(at)+"\r\n"+text+
            "\r\n探测目标与游戏线路可能不同，帧提交间隔也会受加载、切换窗口影响。\r\n前两分钟\r\n"+MarkWindow(at.AddMinutes(-2),at,session,network);
        day.items.Add(new GameReport{head=head,at=at,session=session,evidence=incident});
        WriteDaily(file,day,network,now);
    }
    internal void Observe(DateTime now,NetRound[] rounds,TrafficWindow traffic){
        string network=Path.Combine(root,NetworkMonitor.ReportName);
        if(recentRows.Count>0 && now-lastUse>TimeSpan.FromSeconds(160))recentRows.Clear();
        bool newFrame=traffic!=null && traffic.frameEvidence!=null && traffic.frameUtc>seenFrame && traffic.frameUtc<=now.Ticks && now.Ticks-traffic.frameUtc<TimeSpan.TicksPerMinute;
        bool game=newFrame && traffic.framePid>0 && traffic.frameProcessStart>0 && traffic.frameEndUtc>traffic.frameUtc;
        CompleteGames(network,now,traffic,game?GamePath(traffic):null);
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
        if(newFrame){
            seenFrame=traffic.frameUtc;
            bool overlap=incident!=null && traffic.frameUtc<=incident.end.Ticks && traffic.frameEndUtc>=incident.start.Ticks;
            if(game){
                RecordGame(traffic,network,overlap?incident:null,now);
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
    internal static string MarkWindow(DateTime from,DateTime to,string session,string networkPath,Dictionary<string,Sample> cache=null){
        var samples=new List<Sample>();var scenes=new List<FrameScene>();
        ReadWindow(from,to,session,samples,scenes,cache);
        return DescribeWindow(from,to,networkPath,samples,scenes);
    }
    internal static void ReadWindow(DateTime from,DateTime to,string session,List<Sample> samples,List<FrameScene> scenes,Dictionary<string,Sample> cache=null){
        if(Directory.Exists(session))foreach(var path in Directory.GetFiles(session,"*.log").OrderByDescending(p=>p)){
            long first;
            if(!long.TryParse(Path.GetFileName(path).Split('-')[0],out first) || first>to.AddMinutes(1).Ticks)continue;
            try{
                using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var reader=new StreamReader(stream)){
                    string line;
                    while((line=reader.ReadLine())!=null){
                        // Scene-only lookups skip an explicitly empty first field after the journal digest.
                        if(samples==null && line.IndexOf(" {\"scene\":null,",StringComparison.Ordinal)==44)continue;
                        int offset=line.IndexOf("\"utc\":",StringComparison.Ordinal);
                        long tick;
                        if(offset>=0 && offset+24<line.Length && long.TryParse(line.Substring(offset+6,18),out tick) &&
                            line[offset+24]==',' && (tick<from.Ticks-TimeSpan.TicksPerMinute || tick>to.Ticks+TimeSpan.TicksPerMinute))continue;
                        Sample s;
                        if(cache==null || !cache.TryGetValue(line,out s)){
                            s=Recorder.Decode(line);
                            if(cache!=null && s!=null && line.Length<=24576){
                                if(cache.Count>=192)cache.Clear();
                                cache[line]=s;
                            }
                        }
                        if(s!=null && s.scene!=null && Math.Max(s.scene.to,s.scene.pauseUntil)>=from.Ticks && s.scene.from<=to.Ticks)scenes.Add(s.scene);
                        if(samples!=null && s!=null && s.utc>=from.Ticks && s.utc<=to.Ticks)samples.Add(s);
                    }
                }
            }catch(FileNotFoundException){}
            if(first<=from.AddMinutes(-1).Ticks)break;
        }
    }
    static string DescribeWindow(DateTime from,DateTime to,string networkPath,List<Sample> samples,List<FrameScene> scenes){
        var b=new StringBuilder(IncidentDetails.Timeline(samples,new Fact[0],from,to));
        DateTime cursor=from;
        foreach(var sample in samples.OrderBy(s=>s.utc)){
            var next=new DateTime(sample.utc,DateTimeKind.Utc);
            if((next-cursor).TotalSeconds>8)b.AppendLine("系统采样缺口　"+Local(cursor.Ticks)+" 至 "+Local(next.Ticks));
            cursor=next;
        }
        if((to-cursor).TotalSeconds>8)b.AppendLine("系统采样缺口　"+Local(cursor.Ticks)+" 至 "+Local(to.Ticks));
        b.Append(FrameCoverage(scenes,from,to)).AppendLine("网络探测");
        return b.Append(NetworkWindow(from,to,networkPath)).ToString();
    }
    internal static string NetworkWindow(DateTime from,DateTime to,string networkPath){
        var b=new StringBuilder();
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
