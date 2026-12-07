using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

internal sealed class StutterReports {
    internal const string Folder="自动卡顿";
    readonly string root;
    string path,session,header;
    DateTime started,lastFrame,lastNetwork;
    long seenFrame;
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
        if(path!=null && now>=started.AddSeconds(140)){
            ReportFiles.Publish(root,path,header+"\r\n后两分钟\r\n"+MarkWindow(started,started.AddMinutes(2),session,network));
            path=null;
        }
        string evidence=null;DateTime at=now;
        if(traffic!=null && traffic.frameEvidence!=null && traffic.frameUtc>seenFrame && traffic.frameUtc<=now.Ticks && now.Ticks-traffic.frameUtc<TimeSpan.TicksPerMinute){
            seenFrame=traffic.frameUtc;
            if(now-lastFrame>=TimeSpan.FromMinutes(5)){
                at=new DateTime(traffic.frameUtc,DateTimeKind.Utc);
                evidence="应用帧提交波动　"+traffic.frameEvidence;
                lastFrame=now;
            }
        }
        if(now-lastNetwork>=TimeSpan.FromMinutes(5) && NetworkSpike(rounds)){
            var r=rounds.Last();
            evidence=(evidence==null?"":evidence+"\r\n")+RunReports.Stamp(r.at)+"　网络探测波动　两个公网目标连续两轮同时恶化。最近一轮 "+
                NetworkMonitor.Delay(r.first)+" / "+NetworkMonitor.Delay(r.second)+"，网关 "+NetworkMonitor.Delay(r.gateway)+"。";
            evidence+="\r\n本次判断　"+ReportBrief.Network(rounds,traffic);
            lastNetwork=now;
        }
        if(evidence==null)return;
        if(path==null){
            started=at;session=Path.Combine(root,"sessions",Recorder.BootKey(Recorder.Boot()));
            Directory.CreateDirectory(Path.Combine(root,"reports",Folder));
            path=Path.Combine(root,"reports",Folder,RunReports.FileStamp(at)+"_自动卡顿线索.txt");
            header="WhereError · 自动卡顿线索　"+RunReports.Stamp(at)+"\r\n"+evidence+
                "\r\n探测目标与游戏线路可能不同，帧提交间隔也会受加载、切换窗口影响。\r\n前两分钟\r\n"+MarkWindow(at.AddMinutes(-2),at,session,network);
        }else header+="\r\n"+RunReports.Stamp(at)+"　"+evidence;
        ReportFiles.Publish(root,path,header+"\r\n等待后续两分钟采样。若服务中断，此文件保留已写入的证据。");
    }
    internal static string MarkWindow(DateTime from,DateTime to,string session,string networkPath){
        var samples=new List<Sample>();
        if(Directory.Exists(session))foreach(var path in Directory.GetFiles(session,"*.log").OrderByDescending(p=>p)){
            long first;
            if(!long.TryParse(Path.GetFileName(path).Split('-')[0],out first) || first>to.Ticks)continue;
            try{
                using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var reader=new StreamReader(stream)){
                    string line;
                    while((line=reader.ReadLine())!=null){
                        var s=Recorder.Decode(line);
                        if(s!=null && s.utc>=from.Ticks && s.utc<=to.Ticks)samples.Add(s);
                    }
                }
            }catch(FileNotFoundException){}
            if(first<=from.Ticks)break;
        }
        var b=new StringBuilder(IncidentDetails.Timeline(samples,new Fact[0],from,to)).AppendLine("网络探测");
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
