using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

internal sealed class StutterReports {
    internal const string Folder="自动卡顿";
    readonly string root;
    string path,session,header,previousWindows="";
    DateTime started,lastFrame,lastNetwork;
    long seenFrame;
    sealed class GameReport { internal string head,session; internal DateTime at; }
    readonly Dictionary<string,GameReport> pending=new Dictionary<string,GameReport>();
    const string Detail="最近一次现场";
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
        var changed=update(raw);
        if(changed==raw)return;
        GameReport pendingReport;
        if(pending.TryGetValue(file,out pendingReport))pendingReport.head=update(pendingReport.head);
        ReportFiles.Publish(root,file,changed);
    }
    void RecordGame(TrafficWindow t,string network,string extra){
        DateTime at=new DateTime(t.frameUtc,DateTimeKind.Utc);
        string file=GamePath(t);
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        if(ReportFiles.Deleted(root,file))return;
        var ledger=new StringBuilder();
        if(File.Exists(file)){
            using(var input=new StreamReader(file)){
                input.ReadLine(); string line;
                while((line=input.ReadLine())!=null && line!=Detail)if(line.StartsWith("卡顿记录　"))ledger.AppendLine(line);
            }
        }
        string interval=Local(t.frameUtc)+" 至 "+Local(t.frameEndUtc);
        if(ledger.ToString().Contains("卡顿记录　"+interval+"　"))return;
        string ms=((t.frameEndUtc-t.frameUtc)/10000.0).ToString("0.###",System.Globalization.CultureInfo.InvariantCulture);
        string first=t.frameEvidence.Split('\r','\n')[0];
        string sessionDir=Path.Combine(root,"sessions",Recorder.BootKey(Recorder.Boot()));
        string head="WhereError · 游戏会话　最近卡顿 "+Local(t.frameUtc)+"　"+first.Split(new[]{"（PID "},StringSplitOptions.None)[0]+"\r\n"+ledger+
            "卡顿记录　"+interval+"　"+ms+" ms　"+first+"\r\n"+Detail+"\r\n应用帧提交波动　"+t.frameEvidence+
            "\r\n"+Span+interval+"\r\n最长帧间隔 "+ms+" ms\r\n进程对照　"+(t.comparison??"此记录没有可用的进程对照。")+"\r\n"+extra+
            "\r\n帧探测为间歇采样，次数仅代表观测到异常的窗口数。加载或暂停也可能使帧提交中断。\r\n前两分钟\r\n"+MarkWindow(at.AddMinutes(-2),at,sessionDir,network);
        pending[file]=new GameReport{head=head,at=at,session=sessionDir};
        ReportFiles.Publish(root,file,head+"\r\n等待后续两分钟采样。");
    }
    internal StutterReports(string root){this.root=root;}
    internal static bool NetworkSpike(NetRound[] rounds){
        if(rounds.Length<6)return false;
        var baseline=rounds.Take(rounds.Length-2).Where(r=>r.comparable && r.first>=0 && r.second>=0).ToArray();
        if(baseline.Length<4)return false;
        double a=baseline.Select(r=>r.first).OrderBy(n=>n).ElementAt((baseline.Length-1)/2);
        double b=baseline.Select(r=>r.second).OrderBy(n=>n).ElementAt((baseline.Length-1)/2);
        return rounds.Skip(rounds.Length-2).All(r=>r.comparable &&
            (r.first==-1 || r.first>=Math.Max(100,a*2+40)) && (r.second==-1 || r.second>=Math.Max(100,b*2+40)));
    }
    internal void Observe(DateTime now,NetRound[] rounds,TrafficWindow traffic){
        string network=Path.Combine(root,NetworkMonitor.ReportName);
        foreach(var item in pending.Where(k=>now>=k.Value.at.AddSeconds(140)).ToArray()){
            var g=item.Value;
            ReportFiles.Publish(root,item.Key,g.head+"\r\n后两分钟\r\n"+MarkWindow(g.at,g.at.AddMinutes(2),g.session,network));
            pending.Remove(item.Key);
        }
        RefreshComparison(traffic);
        bool game=false;
        if(path!=null && now>=started.AddSeconds(140)){
            ReportFiles.Publish(root,path,header+"\r\n后两分钟\r\n"+MarkWindow(started,started.AddMinutes(2),session,network)+previousWindows);
            path=null;
        }
        string evidence=null;DateTime at=now;
        if(traffic!=null && traffic.frameEvidence!=null && traffic.frameUtc>seenFrame && traffic.frameUtc<=now.Ticks && now.Ticks-traffic.frameUtc<TimeSpan.TicksPerMinute){
            seenFrame=traffic.frameUtc;
            if(traffic.framePid>0 && traffic.frameProcessStart>0 && traffic.frameEndUtc>traffic.frameUtc)game=true;
            else if(now-lastFrame>=TimeSpan.FromMinutes(5)){
                at=new DateTime(traffic.frameUtc,DateTimeKind.Utc);
                evidence="应用帧提交波动　"+traffic.frameEvidence;
                lastFrame=now;
            }
        }
        if(now-lastNetwork>=TimeSpan.FromMinutes(5) && NetworkSpike(rounds)){
            var r=rounds.Last();
            evidence=(evidence==null?"":evidence+"\r\n")+RunReports.Stamp(r.at)+"　网络探测波动　两个公网目标连续两轮同时恶化。最近一轮 "+
                NetworkMonitor.Delay(r.first)+" / "+NetworkMonitor.Delay(r.second)+"，网关 "+NetworkMonitor.Delay(r.gateway)+"。";
            foreach(var probe in rounds.Skip(rounds.Length-2))evidence+="\r\n异常轮次　网关 "+NetworkMonitor.Delay(probe.gateway)+"，公网 A "+NetworkMonitor.Delay(probe.first)+"，公网 B "+NetworkMonitor.Delay(probe.second);
            evidence+="\r\n网络异常首轮　"+Local(rounds[rounds.Length-2].at.Ticks);
            if(evidence.StartsWith(RunReports.Stamp(r.at)))at=rounds[rounds.Length-2].at;
            evidence+="\r\n本次判断　"+ReportBrief.Network(rounds,traffic);
            evidence+="\r\n"+Coverage(traffic,rounds.Skip(Math.Max(0,rounds.Length-2)).ToArray());
            lastNetwork=now;
        }
        if(game){RecordGame(traffic,network,evidence??"");return;}
        if(evidence==null)return;
        if(path==null){
            started=at;session=Path.Combine(root,"sessions",Recorder.BootKey(Recorder.Boot()));
            Directory.CreateDirectory(Path.Combine(root,"reports",Folder));
            path=Path.Combine(root,"reports",Folder,RunReports.FileStamp(at).Substring(0,10)+"_00-00-00_当日汇总_自动卡顿线索.txt");
            path=ReportFiles.NextBucket(root,path);
            previousWindows=File.Exists(path)?RunReports.Divider+RunReports.Read(path):"";
            header="WhereError · 自动卡顿线索　"+RunReports.Stamp(at)+"\r\n"+evidence+
                "\r\n探测目标与游戏线路可能不同，帧提交间隔也会受加载、切换窗口影响。\r\n前两分钟\r\n"+MarkWindow(at.AddMinutes(-2),at,session,network);
        }else header+="\r\n"+RunReports.Stamp(at)+"　"+evidence;
        ReportFiles.Publish(root,path,header+"\r\n等待后续两分钟采样。若服务中断，此文件保留已写入的证据。"+previousWindows);
    }
    internal static string Coverage(TrafficWindow t,NetRound[] rounds){
        const string prefix="进程流量覆盖　";
        if(t==null || t.top==null)return prefix+"没有进程流量样本，无法判断带宽争用。";
        if(t.status!=null)return prefix+"采样不完整，无法排除带宽争用。";
        var matching=rounds.Where(r=>r.at.Ticks>=t.start && r.at.Ticks<=t.end && r.comparable && r.hasRoute).ToArray();
        if(matching.Length==0)return prefix+"异常探测时刻在进程采样窗口之外，无法判断带宽争用。";
        foreach(var r in matching){
            var process=NetworkMonitor.CompetingProcess(t,new[]{r});
            if(process!=null)return prefix+"异常轮次有同期进程流量。\r\n进程上行 "+Mbps(process.up)+" Mbps，进程下行 "+Mbps(process.down)+" Mbps\r\n网卡上行 "+Mbps(r.up)+" Mbps，网卡下行 "+Mbps(r.down)+" Mbps";
        }
        return prefix+"异常轮次有同期样本，已记录的进程未满足带宽争用条件。";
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
