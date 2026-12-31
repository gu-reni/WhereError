using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

// The event itself must establish a failed start. Never infer it from a status code alone.
internal sealed class StartupDiagnosis {
    internal const string PolicyLog="Microsoft-Windows-AppLocker/EXE and DLL";
    internal const string PolicyFilter="Provider[@Name='Microsoft-Windows-AppLocker'] and EventID=8004";
    const RegexOptions Options=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
    internal string app,code="",component="",identity="";
    internal bool policy;

    // AppLocker events may use UserData/RuleAndFileData instead of EventData/Data.
    // Keep only the fields needed to identify blocked executables. Do not persist the path.
    internal static Fact BlockedFile(XDocument xml){
        var entry=new Fact{provider="Microsoft-Windows-AppLocker",id=8004,
            fields=new System.Collections.Generic.Dictionary<string,string>(StringComparer.OrdinalIgnoreCase)};
        foreach(var x in xml.Descendants().Where(x=>!x.HasElements)){
            string name=x.Name.LocalName=="Data"?(string)x.Attribute("Name"):x.Name.LocalName;
            switch(name){
                case "FilePath":case "FilePathBuffer":case "FullFilePath":case "FullFilePathBuffer":
                case "PolicyName":case "PolicyNameBuffer":entry.fields[name]=x.Value;break;
            }
        }
        return entry;
    }
    internal static StartupDiagnosis Parse(Fact f){
        if(f.provider=="Microsoft-Windows-AppLocker" && f.id==8004){
            if(f.fields==null)return null;
            string policy=RunReports.Field(f,"PolicyName","PolicyNameBuffer");
            if(policy!="" && !policy.Equals("EXE",StringComparison.OrdinalIgnoreCase))return null;
            foreach(string key in new[]{"FullFilePath","FullFilePathBuffer","FilePath","FilePathBuffer"}){
                string path;
                if(!f.fields.TryGetValue(key,out path) || string.IsNullOrWhiteSpace(path))continue;
                if(path.Length>32767 || path.Any(char.IsControl))return null;
                string name=path.Substring(path.LastIndexOf('\\')+1);
                if(!Regex.IsMatch(name,@"^[^\\/:*?""<>|]{1,251}\.exe$",Options))return null;
                return new StartupDiagnosis{app=name,identity=ProblemFact.Identity(path,name),policy=true};
            }
            return null;
        }
        if(f.provider!="Application Popup" || f.id!=26)return null;
        string caption=RunReports.Field(f,"Caption","0"),message=RunReports.Field(f,"Message","1");
        var title=Regex.Match(caption,@"^([^\\/:*?""<>|]+\.exe)\s*[-–]\s*(Application Error|应用程序错误|System Error|系统错误|Unable To Locate Component|无法找到组件)$",Options);
        if(!title.Success)return null;
        string app=title.Groups[1].Value;
        var code=Regex.Match(message,@"^(?:应用程序无法正常启动|应用程序正常初始化失败|The application (?:was unable to start correctly|failed to initialize properly))\s*[（(](0x[0-9a-f]{8})[)）]",Options);
        if(code.Success && code.Groups[1].Value!="0x00000000" && Regex.IsMatch(title.Groups[2].Value,@"^(Application Error|应用程序错误)$",Options))
            return new StartupDiagnosis{app=app,code=code.Groups[1].Value.ToLowerInvariant()};
        const string dll=@"[“""]?(?<file>[\w.+()-]{1,100}\.dll)[”""]?";
        var component=Regex.Match(message,@"^(?:由于找不到\s*"+dll+@"\s*，无法继续执行代码"+
            @"|由于无法找到\s*"+dll+@"\s*，无法启动此应用程序"+
            @"|无法启动此程序，因为计算机中丢失\s*"+dll+
            @"|The code execution cannot proceed because "+dll+@" was not found"+
            @"|The program can['’]t start because "+dll+@" is missing from your computer"+
            @"|This application has failed to start because "+dll+@" was not found)[.。]",Options);
        if(!component.Success)return null;
        return new StartupDiagnosis{app=app,component=component.Groups["file"].Value};
    }
    internal string Reason {get{return policy?"AppLocker":component!=""?"DLL":code;}}
    internal static string Explain(string reason){
        switch(reason){
            case "AppLocker":return "AppLocker 已阻止这个程序运行。该事件不能说明文件本身是否安全。";
            case "DLL":return "系统提示找不到所列 DLL。也可能是安装不完整或加载位置发生变化。";
            case "0xc000007b":return "Windows 无法加载程序或依赖文件的映像。位数不匹配和文件损坏都可能导致此错误。";
            case "0xc0000135":return "启动时找不到所需组件。此错误码没有指出具体缺少哪个文件。";
            case "0xc0000138":case "0xc0000139":return "程序需要的 DLL 接口不可用，需核对依赖版本。";
            case "0xc0000142":return "DLL 初始化失败，现有代码不能定位具体组件。";
            case "0xc0000022":return "启动时访问被拒绝。仅凭此码无法确定是哪项权限或策略造成的。";
            case "0xc0000005":return "初始化时发生内存访问冲突，无法单凭此码认定内存条故障。";
            default:return "系统报告启动或初始化失败，现有记录不足以确定具体原因。";
        }
    }
    internal static string Detail(ProblemFact f){
        return f.kind=="启动失败"?"\r\n启动诊断　"+Explain(f.startup):"";
    }
    internal static string Next(string reason){
        switch(reason){
            case "AppLocker":return "请管理员按事件时间和程序名核对 AppLocker 规则，保留现有安全设置。";
            case "DLL":case "0xc0000135":return "对照软件官方安装说明核对依赖组件，避免从第三方站点下载单个 DLL。";
            case "0xc000007b":return "对照软件官方说明，核对程序和所需组件的 x86、x64 或 ARM64 版本。";
            case "0xc0000138":case "0xc0000139":case "0xc0000142":return "对照更新前后的软件版本和依赖变更，核对官方兼容要求。";
            case "0xc0000022":return "请管理员核对安装目录的读取和执行权限，保留现有安全设置。";
            default:return "核对软件自己的启动日志中是否有相同时间和错误代码的记录。";
        }
    }
    // The same Application Error record provides both times. Reporting may have been delayed.
    internal static string EarlyCrash(Fact f){
        if(f.provider!="Application Error" || f.id!=1000)return "";
        string raw=RunReports.Field(f,"ProcessCreationTime","9");
        long start;
        if(!raw.StartsWith("0x",StringComparison.OrdinalIgnoreCase) ||
            !long.TryParse(raw.Substring(2),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out start) || start<=0)return "";
        long elapsed=f.time.ToFileTimeUtc()-start;
        return elapsed>=0 && elapsed<=5*TimeSpan.TicksPerSecond?"进程创建后 5 秒内出现闪退记录，不能据此判定启动失败。":"";
    }
}
