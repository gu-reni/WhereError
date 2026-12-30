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
    internal static void Record(string root,FrameScene scene){
        if(scene==null || scene.state==ProcessTraffic.Short || scene.gameStart<=0 || string.IsNullOrEmpty(scene.app))return;
        string path=Path.Combine(root,"games.tsv");
        if(File.Exists(path) && new FileInfo(path).Length>=4*1024*1024){
            var copy=path+".previous";
            if(File.Exists(copy))File.Replace(path,copy,null);else File.Move(path,copy);
        }
        string name=scene.app.Replace('\t',' ').Replace('\n',' ').Replace('\r',' ');
        File.AppendAllText(path,string.Join("\t",scene.to,scene.gameStart,name,scene.state=="已采样，发现帧异常"?1:0,scene.deep?1:0,
            scene.from>0?Math.Max(0,(scene.to-scene.from)/TimeSpan.TicksPerMillisecond):0,
            (int)Math.Round(scene.peakMs),scene.pagingState!=1?-1:scene.concentrated?1:0)+"\r\n",Recorder.Utf8);
    }
    internal sealed class Round {
        internal DateTime at;internal string name,session;internal bool bad,deep;
        internal int ms,peak,paging=-1;
    }
    internal static IEnumerable<Round> Rounds(string root){
        foreach(string suffix in new[]{".previous",""}){
            string file=Path.Combine(root,"games.tsv"+suffix);
            if(!File.Exists(file))continue;
            using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var reader=new StreamReader(stream)){
                string line;
                while((line=reader.ReadLine())!=null){
                    var cols=line.Split('\t');long ticks;
                    if((cols.Length!=5 && cols.Length!=8) || !long.TryParse(cols[0],out ticks) || ticks<1 || ticks>DateTime.MaxValue.Ticks)continue;
                    var row=new Round{at=new DateTime(ticks,DateTimeKind.Utc),session=cols[1],name=cols[2],bad=cols[3]=="1",deep=cols[4]=="1"};
                    if(cols.Length==8){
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
        double duration=valid.GroupBy(r=>r.session).Sum(g=>Math.Max(60000d,(g.Max(v=>v.at)-g.Min(v=>v.at)).TotalMilliseconds+g.OrderBy(v=>v.at).First().ms));
        int peak=rows.Max(r=>r.peak),covered=rows.Count(r=>r.paging>=0);
        return "有效 "+(duration==0?"未知":(valid.Sum(r=>(double)r.ms)*60/duration).ToString("0.#")+" 秒/分钟")+
            "　最长 "+(peak==0?"未知":peak+" ms")+"\r\n集中缺页 "+(covered==0?"未知":rows.Count(r=>r.paging==1)+"/"+covered)+
            "　分页缺失 "+(rows.Length-covered)+" 窗";
    }
    internal static string RepairFile {get{return Path.Combine(Folder,"repairs.tsv");}}
    internal static Dictionary<string,string> Repairs(){
        var notes=new Dictionary<string,string>();
        if(File.Exists(RepairFile))foreach(var line in File.ReadLines(RepairFile)){
            int sep=line.IndexOf('\t');
            if(sep>0 && line.LastIndexOf('\t')>sep)notes[line.Substring(0,sep)]=line.Substring(sep+1);
        }
        return notes;
    }
    internal static void Repair(string app,DateTime when,string action,string status){
        Directory.CreateDirectory(Folder);
        var notes=Repairs();
        notes[app]=when.Ticks+"\t"+action+"\t"+status;
        RunReports.Write(RepairFile,string.Join("\r\n",notes.Select(p=>p.Key+"\t"+p.Value)));
    }
    internal static string Stats(IEnumerable<Round> rounds){
        var items=rounds.ToArray();int bad=items.Count(r=>r.bad);
        return items.Length==0?"暂无有效窗口":items.Select(r=>r.session).Distinct().Count()+" 场　卡顿 "+bad+" / "+items.Length+" 个有效窗口（"+(100.0*bad/items.Length).ToString("0.#")+"%）";
    }
    internal static string Compare(IEnumerable<Round> rounds,DateTime at){
        var b=new StringBuilder();
        foreach(var mode in rounds.GroupBy(r=>r.deep)){
            var before=mode.Where(r=>r.at<at).ToArray();var after=mode.Where(r=>r.at>=at).ToArray();
            b.AppendLine(mode.Key?"深度诊断":"日常记录").AppendLine("变更前　"+Stats(before)).AppendLine("变更后　"+Stats(after));
            b.AppendLine(Details(before)).AppendLine(Details(after));
            if(before.Length<10 || after.Length<10)b.AppendLine("任一侧少于 10 个有效窗口，暂不判断趋势。");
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
