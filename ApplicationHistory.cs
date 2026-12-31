using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// No persistent index: only inspect saved application reports when a user requests analysis.
internal sealed class ApplicationIncident {
    internal DateTime at;
    internal bool hang;
    internal string name,version,code,module,id,path,clue;
    internal string Kind {get{return hang?"软件无响应":"软件闪退";}}
    internal string Signature {get{
        return hang || version=="" || code=="" || module=="" || name=="未知程序" ? null :
            (version+"|"+code+"|"+module).ToUpperInvariant();
    }}
    internal static bool FileKind(string path){
        var f=Path.GetFileName(path);
        return f.Contains("_软件崩溃_") || f.Contains("_软件无响应_");
    }
    static string Field(string[] lines,string key){
        var line=lines.FirstOrDefault(s=>s.StartsWith(key,StringComparison.Ordinal));
        string value=line==null?"":line.Substring(key.Length).Trim();
        return value=="未记录" || value=="未知" || value=="-"?"":value;
    }
    internal static ApplicationIncident Parse(string path,string text){
        var lines=text.Split('\n').Select(l=>l.TrimEnd('\r')).ToArray();
        var first=lines[0];
        DateTime at;
        if(first.Length<27 || !DateTime.TryParseExact(first.Substring(0,19),"yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture,DateTimeStyles.None,out at))return null;
        bool hang=first.Substring(19).StartsWith("  软件无响应  ");
        if(!hang && !first.Substring(19).StartsWith("  软件崩溃  "))return null;
        string name=Field(lines,"程序名称  ");
        if(name=="")name=first.Substring(19+(hang?"  软件无响应  ":"  软件崩溃  ").Length).Split(new[]{"  "},StringSplitOptions.None)[0].Trim();
        if(name=="")return null;
        string code=Field(lines,"异常代码  ").ToLowerInvariant();
        if(code.StartsWith("0x"))code=code.Substring(2);
        if(!Regex.IsMatch(code,"^[0-9a-f]{8}$") || code=="00000000")code="";
        string module=Field(lines,"故障模块  ").Split('\\','/').Last();
        if(module.Equals("unknown",StringComparison.OrdinalIgnoreCase))module="";
        string version=Field(lines,"程序版本  ");
        if(version=="0.0.0.0")version="";
        string index=Field(lines,"事件索引　");
        var record=Regex.Match(text,@"Windows 应用程序日志  Application (?:Error|Hang) / \d+ / 记录号 (\d+)");
        string key=record.Success?record.Groups[1].Value:index!=""?index:Path.GetFileName(path);
        var managed=Regex.Match(text,@"同名程序的托管异常  ([\w.]+Exception)\s");
        string clue=managed.Success?"同名程序的托管异常 "+managed.Groups[1].Value:
            text.Contains("系统报告过资源耗尽")?"事件前系统报告过资源耗尽":
            text.Contains("显示驱动曾超时并恢复")?"事件前显示驱动曾超时并恢复":"";
        if(!hang && text.Contains("启动线索  "))clue=Field(lines,"启动线索  ").TrimEnd('。')+(clue==""?"":"。"+clue);
        return new ApplicationIncident{at=at,name=name,version=version,module=module,code=code,hang=hang,path=path,
            id=at.Ticks+"|"+name.ToUpperInvariant()+"|"+hang+"|"+key,clue=clue};
    }
    internal static IEnumerable<ApplicationIncident> Read(string root,DateTime from,DateTime to){
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string file in ReportFiles.Reports(root).Where(FileKind)){
            string f=Path.GetFileName(file);DateTime day;
            if(f.Length>=10 && DateTime.TryParseExact(f.Substring(0,10),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out day) &&
                (day<from.Date || day>to.Date))continue;
            string body;
            try{body=RunReports.Read(file);}catch(IOException){continue;}catch(UnauthorizedAccessException){continue;}
            foreach(string text in RunReports.Sections(body)){
                var e=Parse(file,text);
                if(e!=null && e.at>=from && e.at<=to && seen.Add(e.id))yield return e;
            }
        }
    }
    internal string Finding(){
        if(hang)return name+" 停止响应。Windows 没有据此确认闪退。";
        return name+" 闪退，"+(code==""?"异常代码未知":"异常代码 0x"+code)+
            (module==""?"":"，报错位置 "+module)+"。"+RunReports.Explain(code)+(clue==""?"":" 同期线索　"+clue+"。");
    }
    public override string ToString(){
        return at.ToString("yyyy-MM-dd HH:mm:ss")+"　"+Kind+"　"+(hang?"":(version==""?"版本未知":"v"+version)+"　"+code+"　"+module);
    }
    internal ApplicationIncident[] Related(IEnumerable<ApplicationIncident> all){
        return all.Where(e=>name!="未知程序" && e.name.Equals(name,StringComparison.OrdinalIgnoreCase) &&
            e.at<=at && e.at>=at.AddDays(-30)).Concat(new[]{this}).GroupBy(e=>e.id).Select(g=>g.First()).OrderByDescending(e=>e.at).ToArray();
    }
    internal string Explain(IEnumerable<ApplicationIncident> all){
        var same=Related(all);
        var crashes=same.Where(e=>!e.hang).ToArray();
        var matches=crashes.Where(e=>Signature!=null && e.Signature==Signature).ToArray();
        var b=new StringBuilder();
        if(hang)b.AppendLine("无响应单独统计，不计入闪退次数。");
        else if(Signature==null)b.AppendLine("无法确认同类闪退。程序名、版本、异常代码或模块信息不完整。");
        else b.AppendLine((matches.Length>=2?"反复闪退":"未发现重复匹配")+"　"+matches.Length+"/"+crashes.Length+
            " 次闪退匹配本次版本、异常代码和故障模块。");
        b.AppendLine(Finding()).AppendLine("截至所选事件的 30 天内，已保存闪退 "+crashes.Length+" 次，无响应 "+(same.Length-crashes.Length)+" 次。");
        if(matches.Length>=2){
            b.AppendLine("共同特征　v"+version+"　0x"+code+"　"+module);
            b.AppendLine("匹配时间　"+string.Join("、",matches.Take(6).Select(e=>e.at.ToString("MM-dd HH:mm:ss"))));
            foreach(var repeated in matches.Where(e=>e.clue!="").GroupBy(e=>e.clue).Where(g=>g.Count()>1))
                b.AppendLine("重复关联　"+repeated.Key+"（"+repeated.Count()+"/"+matches.Length+"）。");
            b.AppendLine("模块只表示异常出现的位置，不能证明模块损坏。建议对照版本变化和相同场景的应用日志或崩溃转储。");
        }
        var other=crashes.Where(e=>e.Signature!=null && e.Signature!=Signature).GroupBy(e=>e.Signature).OrderByDescending(g=>g.Count()).FirstOrDefault();
        if(other!=null && other.Count()>=2)b.AppendLine("另外一组重复记录　"+other.First()+"，共 "+other.Count()+" 次。");
        return b.ToString().TrimEnd();
    }
}
