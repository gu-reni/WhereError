using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text;

internal static class Tracking {
    internal static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WhereError");
    internal static readonly string DeepFile=Path.Combine(Recorder.DefaultRoot,"deep.until");
    internal static DateTime DeepUntil(){
        try{
            long ticks;
            if(File.Exists(DeepFile) && long.TryParse(RunReports.Read(DeepFile).Trim(),out ticks) &&
                ticks>DateTime.UtcNow.Ticks && ticks<=DateTime.UtcNow.AddMinutes(31).Ticks)return new DateTime(ticks,DateTimeKind.Utc);
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return DateTime.MinValue;
    }
    internal const string Normal="常规",Game="游戏增强",Burst="异常增强",Deep="手动深度",Legacy="历史混合";
    internal static readonly string[] Modes={Normal,Game,Burst,Deep,Legacy};
    internal static string Mode(FrameScene scene){
        return scene!=null && Modes.Contains(scene.mode)?scene.mode:scene!=null && scene.deep?Deep:Legacy;
    }
    internal static void Record(string root,FrameScene scene){
        if(scene==null || scene.gameStart<=0 || string.IsNullOrEmpty(scene.app))return;
        string path=Path.Combine(root,"games.tsv");
        if(File.Exists(path) && new FileInfo(path).Length>=4*1024*1024){
            var copy=path+".previous";
            if(File.Exists(copy))File.Replace(path,copy,null);else File.Move(path,copy);
        }
        string name=scene.app.Replace('\t',' ').Replace('\n',' ').Replace('\r',' ');
        File.AppendAllText(path,string.Join("\t",scene.to,scene.gameStart,name,scene.state=="已采样，发现帧异常"?1:0,scene.deep?1:0,
            scene.from>0?Math.Max(0,(scene.to-scene.from)/TimeSpan.TicksPerMillisecond):0,
            (int)Math.Round(scene.peakMs),scene.pagingState!=1?-1:scene.concentrated?1:0,Mode(scene),scene.focusSince,scene.state==ProcessTraffic.Short?1:0)+
            (scene.intervalsUs!=null && scene.intervalsUs.Length==3?"\t"+string.Join("\t",scene.intervalsUs)+(scene.slowUs!=null && scene.durationUs>0?"\t"+scene.durationUs+"\t"+string.Join(",",scene.slowUs):""):"")+"\r\n",Recorder.Utf8);
    }
    internal sealed class Round {
        internal DateTime at;internal string name,session;internal bool bad,deep,brief;
        internal string mode=Normal;internal long focus;
        internal int ms,peak,paging=-1;
        internal int intervals,medianUs,p99Us;
        internal long durationUs;internal int[] slowUs;
    }
    internal static IEnumerable<Round> Rounds(string root,bool tails=false){
        var seen=new HashSet<string>();
        foreach(string suffix in new[]{".previous",""}){
            string file=Path.Combine(root,"games.tsv"+suffix);
            if(!File.Exists(file))continue;
            using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var reader=new StreamReader(stream)){
                string line;
                while((line=reader.ReadLine())!=null){
                    var cols=line.Split('\t');long ticks;
                    if((cols.Length!=5 && cols.Length!=8 && cols.Length!=11 && cols.Length!=14 && cols.Length!=16) || !long.TryParse(cols[0],out ticks) || ticks<1 || ticks>DateTime.MaxValue.Ticks)continue;
                    var row=new Round{at=new DateTime(ticks,DateTimeKind.Utc),session=cols[1],name=cols[2],bad=cols[3]=="1",deep=cols[4]=="1"};
                    if(!seen.Add(cols[0]+"|"+cols[1]+"|"+row.name))continue;
                    row.mode=cols.Length>=11 && Modes.Contains(cols[8])?cols[8]:row.deep?Deep:Legacy;
                    if(cols.Length>=11){long.TryParse(cols[9],out row.focus);row.brief=cols[10]=="1";}
                    int count,p50,p99;
                    if(cols.Length>=14 && int.TryParse(cols[11],out count) && count>=44 && count<=8191 &&
                        int.TryParse(cols[12],out p50) && p50>0 && p50<=40000 &&
                        int.TryParse(cols[13],out p99) && p99>=p50 && p99<=12000000){
                        row.intervals=count;row.medianUs=p50;row.p99Us=p99;
                        if(tails && cols.Length==16)GamePerformance.Parse(row,cols[14],cols[15]);
                    }
                    if(cols.Length>=8){
                        int n;
                        if(int.TryParse(cols[5],out n) && n>0 && n<=12000)row.ms=n;
                        if(int.TryParse(cols[6],out n) && n>0 && n<=12000)row.peak=n;
                        if(cols[7]=="0" || cols[7]=="1")row.paging=cols[7]=="1"?1:0;
                    }
                    yield return row;
                }
            }
        }
    }
    internal static string Details(Round[] rows){
        if(rows.Length==0)return "暂无有效窗口";
        var valid=rows.Where(r=>r.ms>0).ToArray();
        double duration=0;
        foreach(var group in valid.GroupBy(r=>new{r.session,r.focus,r.mode})){
            DateTime start=DateTime.MinValue,last=start;
            foreach(var row in group.OrderBy(r=>r.at)){
                if((row.at-last).TotalSeconds>45){
                    if(last!=DateTime.MinValue)duration+=Math.Max(60000,(last-start).TotalMilliseconds);
                    start=row.at.AddMilliseconds(-row.ms);
                }
                last=row.at;
            }
            duration+=Math.Max(60000,(last-start).TotalMilliseconds);
        }
        int peak=rows.Max(r=>r.peak),covered=rows.Count(r=>r.paging>=0);
        return "有效 "+(duration==0?"未知":(valid.Sum(r=>(double)r.ms)*60/duration).ToString("0.#")+" 秒/分钟")+
            "　最长 "+(peak==0?"未知":peak+" ms")+"\r\n集中缺页 "+(covered==0?"未知":rows.Count(r=>r.paging==1)+"/"+covered)+
            "　分页缺失 "+(rows.Length-covered)+" 窗"+FrameStats(valid);
    }
    internal static string FrameStats(Round[] rows){
        var valid=rows.Where(r=>r.intervals>=100 && r.ms>0 && r.mode!=Legacy).ToArray();
        if(valid.Length==0 || valid.Any(r=>r.mode!=valid[0].mode || r.name!=valid[0].name))return "";
        return "\r\n"+valid.Length+" 窗提交间隔中位值　P50 "+MedianMs(valid.Select(r=>r.medianUs))+
            " / P99 "+MedianMs(valid.Select(r=>r.p99Us))+" ms";
    }
    static string MedianMs(IEnumerable<int> values){
        var a=values.OrderBy(x=>x).ToArray();
        return ((a[(a.Length-1)/2]+a[a.Length/2])/2000.0).ToString("0.00");
    }
    internal static string RepairFile {get{return Path.Combine(Folder,"repairs.tsv");}}
    internal static string BriefStats(Round[] rows){
        if(rows.Any(r=>r.mode==Legacy))return "历史记录未单列短停顿";
        int count=rows.Count(r=>r.brief);
        double sec=rows.Sum(r=>(double)r.ms)/1000;
        return "短停顿 "+count+" 次"+(sec>=600?" · "+(count*600/sec).ToString("0.#")+" 次/10 分钟有效观测":" · 观测不足 10 分钟");
    }
    internal sealed class Mark {
        internal string name,action,status;
        internal DateTime time;
        public override string ToString(){return time.ToString("yyyy-MM-dd HH:mm:ss")+"  "+action+"  "+status;}
    }
    internal static Mark[] History(string path){
        var result=new List<Mark>();
        if(File.Exists(path))foreach(var line in File.ReadLines(path)){
            var p=line.Split('\t');long time;
            if(p.Length<3 || !long.TryParse(p[1],out time) || time<=DateTime.MinValue.Ticks || time>=DateTime.MaxValue.Ticks)continue;
            result.Add(new Mark{name=p[0],time=new DateTime(time),action=p.Length>3?p[2]:"",status=p.Last()});
        }
        return result.OrderByDescending(m=>m.time).ToArray();
    }
    internal static Round[] Slice(IEnumerable<Round> rows,Mark[] marks,string name,string mode,DateTime pivot){
        var times=marks.Where(m=>m.name==name).Select(m=>m.time.ToUniversalTime()).ToArray();
        var lo=times.Where(t=>t<pivot).DefaultIfEmpty(DateTime.MinValue).Max();
        var hi=times.Where(t=>t>pivot).DefaultIfEmpty(DateTime.MaxValue).Min();
        return rows.Where(r=>r.name==name && r.mode==mode && r.at>=lo && r.at<hi &&
            r.at.Ticks-(long)r.ms*TimeSpan.TicksPerMillisecond>=(r.at>=pivot?pivot:lo).Ticks).OrderByDescending(r=>r.at).ToArray();
    }
    internal static void Repair(string app,DateTime when,string action,string status,string path=null){
        path=path??RepairFile;Directory.CreateDirectory(Path.GetDirectoryName(path));
        var notes=History(path).Where(m=>m.name!=app || m.time!=when)
            .Concat(new[]{new Mark{name=app,time=when,action=action,status=status}});
        RunReports.Write(path,string.Join("\r\n",notes.Select(m=>string.Join("\t",m.name,m.time.Ticks,m.action,m.status))));
    }
    internal static string Stats(IEnumerable<Round> rounds){
        var items=rounds.Where(r=>!r.brief).ToArray();int bad=items.Count(r=>r.bad);
        return items.Length==0?"暂无有效窗口":items.Select(r=>r.session).Distinct().Count()+" 场　卡顿 "+bad+" / "+items.Length+" 个有效窗口（"+(100.0*bad/items.Length).ToString("0.#")+"%）";
    }
    internal static string Compare(IEnumerable<Round> rounds,DateTime at){
        var b=new StringBuilder();
        foreach(var mode in rounds.GroupBy(r=>r.mode)){
            var before=mode.Where(r=>r.at<at).ToArray();var after=mode.Where(r=>r.at>=at).ToArray();
            b.AppendLine(mode.Key).AppendLine("变更前　"+Stats(before)).AppendLine("变更后　"+Stats(after));
            b.AppendLine(Details(before)).AppendLine(Details(after));
            b.AppendLine(BriefStats(before)).AppendLine(BriefStats(after));
            before=before.Where(r=>!r.brief).ToArray();after=after.Where(r=>!r.brief).ToArray();
            if(mode.Key==Legacy)b.AppendLine("历史数据未区分采样策略，暂不判断趋势。");
            else if(before.Length<10 || after.Length<10)b.AppendLine("任一侧少于 10 个有效窗口，暂不判断趋势。");
            else{
                double change=100*(after.Average(r=>r.bad?1.0:0)-before.Average(r=>r.bad?1.0:0));
                b.AppendLine("卡顿窗口比例变化 "+change.ToString("+0.0;-0.0;0.0")+" 个百分点。请结合游戏场景及设置变化判断。");
            }
        }
        return b.ToString();
    }
    internal static string Diagnose(string symptom,DateTime local,string root,string app=""){
        var events=Health.Timeline(root,local.AddMinutes(-10).ToUniversalTime(),local.AddMinutes(10).ToUniversalTime());
        return SymptomReport.Analyze(symptom,local,root,app,events);
    }
}
