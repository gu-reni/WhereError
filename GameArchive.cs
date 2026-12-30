using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// Keep event headers readable and share identical timeline rows in overlapping windows.
// Row references are local to a single atomic report, never paths to other files.
internal sealed class GameArchive {
    const string Shared="\r\n—— 会话共用采样 ——\r\n";
    const string Row="采样行　";
    const string Ledger="卡顿记录　";
    internal const string Legacy="本次只保留摘要";
    internal readonly List<string> entries=new List<string>();
    readonly List<string> rows=new List<string>();
    Dictionary<string,int> index;
    internal static bool IsGame(string path){return Path.GetFileName(path).Contains("_游戏会话_");}
    internal static string First(string s){int i=s.IndexOf('\n');return (i<0?s:s.Substring(0,i)).TrimEnd('\r');}
    internal static string Key(string s){
        int start=s.IndexOf(Ledger,StringComparison.Ordinal);
        if(start<0)return First(s);
        int end=s.IndexOf('\n',start);
        return s.Substring(start,(end<0?s.Length:end)-start).TrimEnd('\r');
    }
    internal GameArchive(string raw,bool headersOnly=false){
        if(string.IsNullOrEmpty(raw))return;
        int split=raw.IndexOf(Shared,StringComparison.Ordinal);
        if(split>=0){
            entries.AddRange(RunReports.Sections(raw.Substring(0,split)));
            if(!headersOnly)rows.AddRange(raw.Substring(split+Shared.Length).Split(new[]{"\r\n"},StringSplitOptions.RemoveEmptyEntries));
            return;
        }
        // Older files contain a chronological ledger and only the latest full scene.
        var records=raw.Split('\n').Where(l=>l.StartsWith(Ledger)).Select(l=>l.TrimEnd('\r')).Distinct().Reverse().ToArray();
        if(records.Length==0){entries.Add(raw);return;}
        string title=First(raw);
        string latest=string.Join("\n",raw.Split('\n').Where(l=>!l.StartsWith(Ledger) || l.TrimEnd('\r')==records[0]));
        bool scene=latest.Contains("应用帧提交波动　") && latest.Contains(StutterReports.Span);
        if(scene)entries.Add(latest);
        foreach(var item in records.Skip(scene?1:0)){
            var parts=item.Substring(Ledger.Length).Split('　');
            string interval=parts[0];
            string ms=parts.Length>1?parts[1]:"未知";
            string start=interval.Split(new[]{" 至 "},StringSplitOptions.None)[0];
            entries.Add("WhereError · 游戏会话　最近卡顿 "+start+"　"+title.Split('　').Last()+
                "\r\n"+item+"\r\n"+Legacy+"\r\n"+StutterReports.Span+interval+"\r\n最长帧间隔 "+ms);
        }
    }
    internal string Compact(string window){
        if(index==null){
            index=new Dictionary<string,int>(StringComparer.Ordinal);
            for(int i=0;i<rows.Count;i++)index[rows[i]]=i+1;
        }
        var output=new StringBuilder();var ids=new List<string>();
        Action flush=()=>{
            if(ids.Count==0)return;
            output.AppendLine(Row+string.Join(",",ids));ids.Clear();
        };
        foreach(string line in window.Split(new[]{"\r\n"},StringSplitOptions.RemoveEmptyEntries)){
            if(line.Length<19 || !char.IsDigit(line[0]) || line[4]!='-' || line[10]!=' '){flush();output.AppendLine(line);continue;}
            int id;
            if(!index.TryGetValue(line,out id)){rows.Add(line);index[line]=id=rows.Count;}
            ids.Add(id.ToString());
        }
        flush();return output.ToString().TrimEnd();
    }
    internal string Render(int i){
        string text=entries[i];
        if(!text.Contains(Row))return text;
        return Regex.Replace(text,@"(?m)^采样行　([0-9,]+)(?=\r?$)",m=>string.Join("\r\n",m.Groups[1].Value.Split(',').Select(s=>{
            int id;return int.TryParse(s,out id) && id>0 && id<=rows.Count?rows[id-1]:"采样行缺失";
        })));
    }
    internal string Save(){return string.Join(RunReports.Divider,entries)+Shared+string.Join("\r\n",rows);}
    internal static string Label(string text,int number){
        var fields=Key(text).Split('　');
        if(fields.Length<3 || fields[0]!="卡顿记录")return First(text);
        return "第 "+number+" 次 · "+fields[2]+" · "+fields[1].Split(new[]{" 至 "},StringSplitOptions.None)[0]+
            (text.Contains(Legacy)?" · "+Legacy:"");
    }
}

// Shared by the embedded diagnosis page and the report dialog. Expand just the selected chart.
internal sealed class ReportEpisodes {
    readonly GameArchive game;
    readonly int brief;
    readonly string[] sections;
    internal readonly string[] labels;
    internal int Count {get{return labels.Length;}}
    internal ReportEpisodes(string path,string text){
        if(GameArchive.IsGame(path)){
            game=new GameArchive(text);
            brief=game.entries.Count(e=>GameArchive.Key(e).Contains(ProcessTraffic.Short));
            labels=game.entries.Select((s,i)=>GameArchive.Label(s,game.entries.Count-i)).ToArray();
        }else{
            sections=string.IsNullOrEmpty(text)?new string[0]:FaultChart.Daily(path)?RunReports.Sections(text):new[]{text};
            labels=sections.Select(GameArchive.First).ToArray();
        }
    }
    internal string this[int i] {get{return game==null?sections[i]:game.Render(i)+(brief>0?"\r\n本场单次短停顿　"+brief+" 次。":"");}}
}
