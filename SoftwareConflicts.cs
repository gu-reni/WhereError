using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Counter=ProcessComparison.Counter;
using Window=RecurringPatterns.Window;

// Reuse the one-minute health snapshot. Only local, session-scoped fingerprints
// are persisted, never image paths, executable names, process IDs or start times.
internal static class SoftwareConflicts {
    const int MaxProcesses=512,Limit=1024*1024;
    const long Gap=65*TimeSpan.TicksPerSecond;
    const string FileName="coactivity.cache";
    const string Missing="软件冲突分析 · 数据不足\r\n";
    const string Caution="同时运行不能证明软件冲突。同名程序可能来自不同位置，短时活动可能未被采到。";
    static bool Image(string name){
        if(string.IsNullOrWhiteSpace(name) || name.Length>256 || !name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return false;
        foreach(char c in name)if(c=='\\' || c=='/' || c==':' || char.IsControl(c))return false;
        return true;
    }
    static ulong Token(SHA256 hash,int session,string name,long born){
        string key=session.ToString(CultureInfo.InvariantCulture)+"|"+name.ToUpperInvariant()+"|"+born.ToString(CultureInfo.InvariantCulture);
        return BitConverter.ToUInt64(hash.ComputeHash(Recorder.Utf8.GetBytes(key)),0);
    }
    // A damaged, partial or oversized minute cannot serve as an absence observation.
    internal static void Observe(string root,long now,Dictionary<int,Counter> rows){
        if(rows==null || now<=0 || rows.Count>4096)return;
        try{
            using(var hash=SHA256.Create()){
                var names=new HashSet<ulong>();var starts=new HashSet<ulong>();
                foreach(var c in rows.Values){
                    if(c==null || c.session<=0 || !Image(c.name))continue;
                    if(c.born<=0 || c.born>DateTime.MaxValue.ToFileTimeUtc())return;
                    long born=DateTime.FromFileTimeUtc(c.born).Ticks;
                    if(born>now)return;
                    names.Add(Token(hash,c.session,c.name,0));
                    starts.Add(Token(hash,c.session,c.name,born));
                    if(starts.Count>MaxProcesses || names.Count>MaxProcesses)return;
                }
                if(starts.Count==0)return;
                using(var buffer=new MemoryStream())
                using(var w=new BinaryWriter(buffer)){
                    w.Write(now);w.Write(names.Count);w.Write(starts.Count);
                    foreach(var n in names)w.Write(n);
                    foreach(var n in starts)w.Write(n);
                    var body=buffer.ToArray();
                    w.Write(hash.ComputeHash(body));
                    var bytes=buffer.ToArray();
                    string path=Path.Combine(root,FileName);
                    if(File.Exists(path) && new FileInfo(path).Length+bytes.Length>Limit){
                        var prev=path+".previous";
                        if(File.Exists(prev))File.Replace(path,prev,null);else File.Move(path,prev);
                    }
                    using(var file=new FileStream(path,FileMode.Append,FileAccess.Write,FileShare.Read,1))
                        file.Write(bytes,0,bytes.Length);
                }
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(CryptographicException){}
    }
    sealed class Snapshot {
        internal long at;
        internal ulong[] names,starts;
    }
    static IEnumerable<Snapshot> Read(string root,long earliest,long latest){
        using(var hash=SHA256.Create()){
            long last=0;
            foreach(string suffix in new[]{".previous",""}){
                string path=Path.Combine(root,FileName+suffix);
                if(!File.Exists(path))continue;
                using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var r=new BinaryReader(file)){
                    long end=file.Length;
                    if(end>Limit)continue;
                    while(end-file.Position>=48){
                        long at=r.ReadInt64();int n=r.ReadInt32(),m=r.ReadInt32();
                        if(n<1 || n>MaxProcesses || m<1 || m>MaxProcesses)break;
                        int size=16+8*(n+m);
                        if(end-file.Position<size+16)break;
                        file.Position-=16;
                        byte[] body=r.ReadBytes(size);
                        if(!hash.ComputeHash(body).SequenceEqual(r.ReadBytes(32)))break;
                        if(at<earliest || at>latest || at<=last)continue;
                        last=at;
                        var s=new Snapshot{at=at,names=new ulong[n],starts=new ulong[m]};
                        Buffer.BlockCopy(body,16,s.names,0,8*n);
                        Buffer.BlockCopy(body,16+8*n,s.starts,0,8*m);
                        yield return s;
                    }
                }
            }
        }
    }
    static void Count(Dictionary<ulong,int> counts,Snapshot sample){
        foreach(ulong name in sample.names){
            int hits;counts.TryGetValue(name,out hits);counts[name]=hits+1;
        }
    }
    static bool Matches(List<Window> windows,Snapshot sample,long next,Dictionary<long,ulong> epochs,bool incident){
        foreach(var w in windows){
            long at=incident?w.incident:w.to;
            if(at<sample.at || at>=next || at-sample.at>Gap || (incident && sample.at>w.to))continue;
            if(Array.IndexOf(sample.starts,epochs[w.born])>=0)return true;
        }
        return false;
    }
    static string Compare(string root,RecentProblems data,ProblemFact target,List<Window> cases,List<Window> controls,long stage){
        if(cases.Count==0 || controls.Count==0)return Missing+"尚未找到可比的故障与对照窗口。"+Caution;
        var app=target.app;
        if(string.IsNullOrEmpty(app))return Missing+"目标程序名称未知。";
        if(!app.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))app+=".exe";
        if(!Image(app))return Missing+"程序名称无法核对。";
        int session;
        using(var self=Process.GetCurrentProcess())session=self.SessionId;
        var a=new Dictionary<ulong,int>();var b=new Dictionary<ulong,int>();
        int n=0,m=0;
        var all=cases.Concat(controls).ToArray();
        var text=new StringBuilder("同期开启的软件 · "+cases[0].mode).AppendLine();
        using(var hash=SHA256.Create()){
            var epochs=all.Select(w=>w.born).Distinct().ToDictionary(t=>t,t=>Token(hash,session,app,t));
            long first=Math.Max(stage,all.Min(w=>w.from)-Gap);
            long end=all.Max(w=>Math.Max(w.to,w.incident));
            Snapshot sample=null;
            foreach(var next in Read(root,first,end).Concat(new Snapshot[]{null})){
                if(sample!=null){
                    long until=next==null?long.MaxValue:next.at;
                    bool bad=Matches(cases,sample,until,epochs,true);
                    bool good=Matches(controls,sample,until,epochs,false);
                    // One independent vote per snapshot. Mixed snapshots are not controls.
                    if(bad){Count(a,sample);n++;}
                    else if(good){Count(b,sample);m++;}
                }
                sample=next;
            }
            text.AppendLine("核对同一前台进程启动时间，每分钟最多计一次。只用故障或对照前 65 秒内的记录。");
            text.AppendLine("可用故障 "+n+" 次　可用对照 "+m+" 次。");
            int min=target.kind=="游戏卡顿"?10:3;
            if(n<min || m<10)return text.Append("数据不足。需要至少 "+min+" 次故障、10 次对照。旧版没有同期开启的软件记录。").ToString();
            if(data.skipped>0 || !string.IsNullOrEmpty(data.warning))
                return text.Append("有报告未加载，请补齐记录后再核对。").ToString();
            a.Remove(Token(hash,session,app,0));
            var known=new Dictionary<ulong,string>();
            var current=ProcessComparison.Snapshot();
            var names=data.facts.Where(f=>data.Choice(f)=="" && (f.kind=="软件闪退" || f.kind=="软件无响应" || f.kind=="启动失败")).Select(f=>f.app);
            if(current!=null)names=names.Concat(current.Values.Where(c=>c.session==session).Select(c=>c.name));
            foreach(var name in names.Where(Image).Distinct(StringComparer.OrdinalIgnoreCase).Take(1024))
                known[Token(hash,session,name,0)]=name;
            var hits=new List<Tuple<double,string>>();
            foreach(var pair in known){
                int observed,normal;
                if(!a.TryGetValue(pair.Key,out observed) || observed<3)continue;
                b.TryGetValue(pair.Key,out normal);
                double rate=(double)observed/n,delta=rate-(double)normal/m;
                if(rate<.7 || delta<.4)continue;
                hits.Add(Tuple.Create(delta,EvidenceGrade.Association(observed,n,m,normal,min)+"　"+pair.Value+"　故障 "+observed+"/"+n+"　对照 "+normal+"/"+m+"　相差 "+(delta*100).ToString("0")+" 个百分点"));
            }
            foreach(var hit in hits.OrderByDescending(x=>x.Item1).Take(3))text.AppendLine(hit.Item2);
            text.AppendLine(hits.Count==0?"可核对的程序中未见明显差异。":"先保存工作。若是可选的普通应用，在未打开它时重复相同操作，其他条件保持不变。请保留系统、安全与驱动组件。");
            text.AppendLine("仅显示故障时至少出现 3 次、占比达到 70% 且高出对照至少 40 个百分点的程序。");
            text.AppendLine("只用本机当前运行或已有软件故障记录中的名称核对摘要。未能核对的程序不列出。");
            return text.Append(Caution).ToString();
        }
    }
    internal static string View(string root,string folder,RecentProblems data,ProblemFact target){
        try{
            return RecurringPatterns.Analyze(root,folder,data,target,
                (cases,controls,from)=>Compare(root,data,target,cases,controls,from))
                .Replace("共同线索 · 数据不足","软件冲突分析 · 数据不足");
        }catch(IOException){return Missing+"本地观测文件已轮换或不可读。";}
        catch(UnauthorizedAccessException){return Missing+"无法读取本地观测文件。";}
        catch(CryptographicException){return Missing+"进程摘要不可用。";}
    }
}
