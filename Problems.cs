using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

// Only report metadata is cached. Paths always come from the live report inventory.
internal sealed class ProblemFact {
    public string key,incident,kind,app,version,identity,signature,source,boot,gap,reportId,timeBasis,links,startup;
    public string errorCode;
    public long occurred,found;
    public long hungBorn;
    public int section;
    internal string path,original;
    internal DateTime At {get{return new DateTime(occurred,DateTimeKind.Utc).ToLocalTime();}}
    internal static string Hash(params string[] values){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(
            Encoding.UTF8.GetBytes(string.Join("\0",values)))).Replace("-","");
    }
    internal static string Identity(string path,string name){
        if(string.IsNullOrWhiteSpace(path) || !Regex.IsMatch(path,@"^[a-zA-Z]:\\") ||
            !path.EndsWith("\\"+name,StringComparison.OrdinalIgnoreCase))return "";
        return Hash(path.ToUpperInvariant());
    }
    static string Line(string text,string field){
        return Regex.Match(text,"(?m)^"+Regex.Escape(field)+"(.+?)\\r?$").Groups[1].Value.Trim();
    }
    internal static ProblemFact Parse(string file,string part,int section,long modified){
        var f=new ProblemFact{path=file,section=section,found=modified,boot="",identity="",version="",signature="",gap=""};
        var a=ApplicationIncident.Parse(file,part);
        string header=GameArchive.First(part);
        bool launch=header.Length>19 && header.Substring(19).StartsWith("  软件启动失败  ");
        if(a!=null || launch){
            f.app=launch?Line(part,"程序名称  "):a.name;
            f.kind=launch?"启动失败":a.Kind;
            if(!launch && !a.hang && a.code!="")f.errorCode="0x"+a.code;
            f.version=launch?"":a.version;
            f.identity=Line(part,"程序标识  ");
            f.boot=Path.GetFileName(Path.GetDirectoryName(file));
            f.source=Line(part,"Windows 应用程序日志  ");
            f.links=string.Join("|",Regex.Matches(part,@"(?m)^\d{4}-\d\d-\d\d .+?  (Display|Microsoft-Windows-WHEA-Logger|Microsoft-Windows-Resource-Exhaustion-Detector) / (\d+) / #(\d+)\r?$")
                .Cast<Match>().Select(m=>m.Groups[1].Value+"/"+m.Groups[2].Value+"/"+m.Groups[3].Value));
            if(launch){
                string policy=Line(part,"Windows 应用策略日志  ");
                f.source=policy!=""?policy:Line(part,"Windows 系统日志  ");
                if(policy!="")f.startup="AppLocker";
                else{
                    string component=Line(part,"缺失组件  ");
                    if(component!="")f.startup="DLL";
                    else{
                        // v3.0 also included the code inside the first line, with trailing spaces.
                        string code=Line(part,"错误代码  ");
                        if(code=="")code=Regex.Match(header,@"  (0x[0-9a-fA-F]{8})\s*$").Groups[1].Value;
                        f.startup=code.ToLowerInvariant();
                    }
                }
            }
            if(!long.TryParse(Line(part,"发生 UTC  "),out f.occurred) || f.occurred<=0 || f.occurred>DateTime.MaxValue.Ticks)
                f.occurred=SymptomReport.Time(header).ToUniversalTime().Ticks;
            long found;
            if(long.TryParse(Line(part,"发现 UTC  "),out found) && found>0 && found<=DateTime.MaxValue.Ticks)f.found=found;
            else f.gap="旧记录以报告更新时间代替发现时间。";
            string record=f.source.Split(' ').Last();
            if(f.startup=="AppLocker")record="AppLocker/"+record;
            f.key=Hash(f.boot,f.kind,f.occurred.ToString(),f.app.ToUpperInvariant(),
                record==""?Line(part,"事件索引　"):record);
            string report=Line(part,"Windows 报告标识  ");
            Guid id;
            if(Guid.TryParse(report,out id) && id!=Guid.Empty)f.reportId=id.ToString();
            f.incident=f.reportId!=null?Hash(f.boot,f.kind,f.app.ToUpperInvariant(),f.identity,f.version,f.reportId):f.key;
            if(launch && f.startup!="AppLocker" && f.startup!="")
                f.source+=" · "+(f.startup=="DLL"?Line(part,"缺失组件  "):f.startup);
            if(!launch && part.Contains("启动线索  "))f.source+=" · "+Line(part,"启动线索  ");
            if(!Regex.IsMatch(f.identity,"^[0-9A-F]{64}$") || !Regex.IsMatch(f.version,@"^\d+(\.\d+){1,3}$"))
                f.gap+="程序身份或版本不足，待核对。";
            else if(a.hang){
                long born;
                if(long.TryParse(Line(part,"挂起进程启动 UTC  "),out born) && born>0 && born<=f.occurred)f.hungBorn=born;
                string type=Line(part,"挂起类型  ");
                if(type!="" && type!="Unknown")f.signature=type;
            }else if(a.Signature!=null)f.signature=a.code+" · "+a.module;
            if(f.signature=="")f.gap+="缺少可比较的故障签名，单独列出。";
            return f;
        }
        bool game=GameArchive.IsGame(file),machine=Path.GetFileName(file).Contains("_整机诊断报告_");
        if(!game && !machine && !file.EndsWith("_自动卡顿线索.txt"))return null;
        f.app=machine?"Windows":game?Line(part,"应用帧提交波动　").Split(new[]{"（PID "},StringSplitOptions.None)[0]:"网络";
        if(f.app=="")f.app="游戏会话";
        f.kind=machine?"整机异常中断":game?"游戏卡顿":"网络波动";
        f.source=machine?FaultChart.ArchiveCaption(file):GameArchive.Key(part);
        if(machine){
            var key=Regex.Match(file,@"_(\d{8}T\d{6})\.txt$");
            if(key.Success)f.boot=key.Groups[1].Value;
        }
        DateTime at=machine?FaultChart.Occurred(file):SymptomReport.Time(Line(part,StutterReports.Span));
        if(at==DateTime.MinValue && game)at=SymptomReport.Time(Line(part,"卡顿记录　"));
        if(at==DateTime.MinValue)at=SymptomReport.Time(Line(part,"WhereError · 自动卡顿线索　"));
        if(at==DateTime.MinValue)at=FaultChart.Occurred(file);
        f.occurred=at.ToUniversalTime().Ticks;
        string interval=game?Line(part,"卡顿记录　").Split('　')[0]:"";
        f.incident=f.key=Hash(Path.GetFileName(file),f.occurred.ToString(),interval);
        f.gap="发现时间取报告更新时间。"+(f.boot==""?"启动身份未确认。":"启动标识对应发现时的启动。")+"同期现象不能证明原因。";
        if(machine){
            var body=part.Split(new[]{"近期异常重启对比","—— 上次运行报告快照"},StringSplitOptions.None)[0];
            if(body.Contains("已确认：Windows 报告蓝屏")){
                f.kind="蓝屏";
                f.errorCode=Regex.Match(body,@"(?m)^已确认：Windows 报告蓝屏，停止码 (0x[A-Fa-f0-9]{1,8})\b").Groups[1].Value;
            }
            f.timeBasis=f.source.Contains("（估计）")?"估计中断":f.source.Contains("（末次采样）")?"末次采样":"仅发现时间";
            var found=SymptomReport.Time(Line(body,"本次启动（本地时间） "));
            if(found!=DateTime.MinValue){f.found=found.ToUniversalTime().Ticks;f.gap="发现时间对应下一次启动。";}
            f.gap+=f.timeBasis=="估计中断"?"中断时间来自 6008 估计。":"准确中断时间未知。";
        }else if(!game){
            string detail=Line(part,"本次判断　");
            if(detail!="")f.source+="　"+ReportBrief.NetworkType(ref detail);
            f.gap+="公共目标不能证明特定应用服务器故障。";
        }
        return f;
    }
    internal string ReadOriginal(){
        if(path==null)return original;
        if(new FileInfo(path).Length>32*1024*1024)throw new IOException("报告过大，请使用历史报告入口。");
        long modified=File.GetLastWriteTimeUtc(path).Ticks;
        var entries=new ReportEpisodes(path,RunReports.Read(path));
        // A daily report can grow at the front while the dialog is open.
        for(int i=0;i<entries.Count;i++){
            int n=section>=0 && section<entries.Count?(i+section)%entries.Count:i;
            var text=entries[n];
            var current=Parse(path,text,n,modified);
            if(current!=null && current.key==key)return text;
        }
        return null;
    }
    internal string Next {
        get{
            if(kind.EndsWith(" 启动失败"))return "核对该设备的启动错误码与驱动版本，再对照下一次正常启动记录。";
            switch(kind){
                case ResourceGrowth.Kind:return "保存工作，让程序空闲几分钟，再到“性能与启动”查看占用是否回落。";
                case DesktopPressure.Loaded:return "等当前计算任务完成，再重复相同操作并对照响应。";
                case DesktopPressure.Tight:case DesktopPressure.Paging:return "保存工作，暂时关闭一个不用的大型文档，再观察可用内存与读页。";
                case DesktopPressure.Disk:return "暂停正在进行的下载或文件复制，再对照读延迟与队列。";
                case "软件闪退":return "保存工作后，用空白文档或默认页面重试一次，观察是否仍闪退。";
                case "软件无响应":return "保存工作后，只打开一个小文件或一个页面，观察是否仍无响应。";
                case "启动失败":return StartupDiagnosis.Next(startup);
                case "游戏卡顿":return "保持画质不变，重走同一场景并对照帧时间。";
                case "桌面帧间隔":return "桌面程序可能按需重绘。请核对同一时刻是否有无响应记录。";
                case "网络波动":return "暂停自己的下载再试一次，核对网关与公网延迟。";
                default:return "对照同一时间的系统事件与原报告，核对中断前的操作。";
            }
        }
    }
    public override string ToString(){return At.ToString("yyyy-MM-dd HH:mm:ss")+"   "+app+" · "+kind;}
}

internal sealed class RecentProblems {
    readonly string folder;
    readonly Dictionary<string,string> decisions=new Dictionary<string,string>();
    internal readonly List<ProblemFact> facts=new List<ProblemFact>();
    internal int skipped;
    internal string warning="";
    internal RecentProblems(string folder){
        this.folder=folder;
        string file=Path.Combine(folder,"problem-choices.tsv");
        if(File.Exists(file))foreach(var line in File.ReadLines(file)){
            var pair=line.Split('\t');
            if(pair.Length==2 && Regex.IsMatch(pair[0],"^[A-F0-9]{64}$"))decisions[pair[0]]=pair[1];
        }
    }
    internal string Choice(ProblemFact f){string v;return decisions.TryGetValue(f.key,out v)?v:"";}
    static string LinkKey(ProblemFact f){
        if(f.app=="Windows" && !string.IsNullOrEmpty(f.links))
            return ProblemFact.Hash("reference",f.links,(f.occurred/TimeSpan.TicksPerSecond).ToString());
        return f.incident??f.key;
    }
    static ProblemFact Edge(ProblemFact a,ProblemFact b,bool legacy=false){
        string x=legacy?a.incident??a.key:LinkKey(a),y=legacy?b.incident??b.key:LinkKey(b);
        return new ProblemFact{key=string.CompareOrdinal(x,y)<0?ProblemFact.Hash("scene",x,y):ProblemFact.Hash("scene",y,x)};
    }
    internal bool Detached(ProblemFact a,ProblemFact b){
        string value=Choice(Edge(a,b));
        return value==""?Choice(Edge(a,b,true))=="detach":value=="detach";
    }
    internal void ToggleLink(ProblemFact a,ProblemFact b){Set(Edge(a,b),Detached(a,b)?"attach":"detach");}
    // WER is corroboration only. A deleted report cannot be recreated from the event log.
    internal void Corroborate(IEnumerable<Fact> events){
        var known=facts.Where(f=>f.reportId!=null).ToLookup(f=>f.reportId);
        foreach(var e in events){
            Guid id;
            if(e.provider!="Windows Error Reporting" || e.id!=1001 ||
                !Guid.TryParse(RunReports.Field(e,"ReportId","16"),out id))continue;
            string app=RunReports.Field(e,"P1","5");
            string type=RunReports.Field(e,"EventName","2");
            var match=known[id.ToString()].FirstOrDefault(f=>app.Equals(f.app,StringComparison.OrdinalIgnoreCase) &&
                (f.kind=="软件无响应"?type.StartsWith("AppHang",StringComparison.OrdinalIgnoreCase):
                type=="APPCRASH" || type=="BEX" || type=="BEX64" || type=="CLR20r3"));
            if(match==null)continue;
            facts.Add(new ProblemFact{key=ProblemFact.Hash("Application",e.provider,e.time.Ticks.ToString(),e.record.ToString()),
                incident=match.incident,kind=match.kind,version=match.version,app=app,signature=match.signature,
                identity=match.identity,boot=match.boot,occurred=match.occurred,found=e.time.Ticks,
                source=e.provider+" / 1001 / 记录号 "+e.record,gap="按报告标识与程序匹配，不能独立证明原因。",
                original=RunReports.Stamp(e.time)+"  "+e.provider+" / 1001 / #"+e.record+"\r\n"+
                    string.Join("\r\n",e.fields.Select(p=>p.Key+"  "+p.Value))});
        }
    }
    internal void HealthEvents(DateTime now,DateTime? since=null){
        DateTime from=since??now.AddDays(-7);
        if(facts.Any(f=>f.reportId!=null))try{
            Corroborate(Analysis.Events(from,now,"Provider[@Name='Windows Error Reporting'] and EventID=1001",128,"Application"));
        }catch(System.Diagnostics.Eventing.Reader.EventLogException){warning+="补充报告不可用。";}
        catch(UnauthorizedAccessException){warning+="补充报告权限不足。";}
        try{
            var events=Analysis.Events(from,now,Health.EventFilter,65);
            if(events.Count>64)warning+="系统事件仅显示最近 64 条。";
            foreach(var e in events.Take(64).Where(e=>e.id!=19 && e.id!=7045)){
                var item=IncidentScene.Event(e,now,false);
                if(item!=null)facts.Add(item);
            }
        }catch(System.Diagnostics.Eventing.Reader.EventLogException){warning+="系统日志不可用。";}
        catch(UnauthorizedAccessException){warning+="系统日志权限不足。";}
        try{
            foreach(var e in Analysis.Events(from,now,"EventID=411",32,IncidentScene.Pnp)){
                var item=IncidentScene.Event(e,now,true);
                if(item!=null)facts.Add(item);
            }
        }catch(System.Diagnostics.Eventing.Reader.EventLogException){warning+="设备配置日志不可用。";}
        catch(UnauthorizedAccessException){warning+="设备配置日志权限不足。";}
    }
    internal void Set(ProblemFact f,string value){
        Directory.CreateDirectory(folder);
        var copy=new Dictionary<string,string>(decisions);
        if(value=="")copy.Remove(f.key);else copy[f.key]=value;
        RunReports.Write(Path.Combine(folder,"problem-choices.tsv"),string.Join("\n",copy.Select(p=>p.Key+"\t"+p.Value)));
        if(value=="")decisions.Remove(f.key);else decisions[f.key]=value;
    }
    internal ProblemFact[][] Groups(bool hidden){
        var unique=new Dictionary<string,ProblemFact>();
        foreach(var f in facts){
            string choice=Choice(f);
            if((choice=="hide")!=hidden)continue;
            string id=choice=="split"?f.key:f.incident;
            ProblemFact previous;
            if(!unique.TryGetValue(id,out previous) || f.occurred>previous.occurred)unique[id]=f;
        }
        return unique.Values.OrderByDescending(f=>f.occurred)
            .GroupBy(f=>hidden || Choice(f)=="split" || f.signature==""?f.key:
                ProblemFact.Hash(f.kind,f.identity,f.version,f.signature.ToUpperInvariant()))
            .Select(g=>g.ToArray()).ToArray();
    }
    // Share repeating fields only for the lifetime of this view. Never globally intern user data.
    static string Share(Dictionary<string,string> pool,string value){
        if(string.IsNullOrEmpty(value))return value;
        string prior;
        if(pool.TryGetValue(value,out prior))return prior;
        if(pool.Count<2048)pool.Add(value,value);
        return value;
    }
    internal static ProblemFact[] Read(string path,long modified){
        if(new FileInfo(path).Length>32*1024*1024)throw new IOException("报告过大");
        string raw=RunReports.Read(path);
        IEnumerable<string> parts=GameArchive.IsGame(path)?(IEnumerable<string>)new GameArchive(raw,true).entries:RunReports.Sections(raw);
        return parts.Select((s,i)=>ProblemFact.Parse(path,s,i,modified)).Where(f=>f!=null).ToArray();
    }
    internal void Load(string root,int limit,bool rebuild){
        string dir=Path.Combine(folder,"problem-index");
        var json=new JavaScriptSerializer();
        var pool=new Dictionary<string,string>();
        var files=ReportFiles.Reports(root).Select(p=>new FileInfo(p)).OrderByDescending(p=>p.LastWriteTimeUtc).ToArray();
        var active=new HashSet<string>();
        foreach(var file in files){
            string path=file.FullName;
            try{
                if(!file.Exists || ReportFiles.Deleted(root,path))continue;
                string token=ReportFiles.Id(root,path)+"-"+file.LastWriteTimeUtc.Ticks+"-"+file.Length+
                    (file.Name.Contains("_软件启动失败_")?"-launch2":"")+".json";
                active.Add(token);
                if(active.Count>limit || facts.Count>=10000){skipped++;continue;}
                string cache=Path.Combine(dir,token);
                ProblemFact[] rows=null;
                if(!rebuild && File.Exists(cache)){
                    try{
                        string data=RunReports.Read(cache);
                        if(data.Length>64){
                            string body=data.Substring(64);
                            if(data.Substring(0,64)==ProblemFact.Hash("scene2",token,body))rows=json.Deserialize<ProblemFact[]>(body);
                        }
                    }
                    catch(ArgumentException){}catch(InvalidOperationException){}
                }
                if(rows==null || rows.Any(f=>f==null || f.key==null || f.incident==null || f.occurred<=0 || f.occurred>DateTime.MaxValue.Ticks)){
                    rows=Read(path,file.LastWriteTimeUtc.Ticks);
                    try{
                        Directory.CreateDirectory(dir);
                        string data=json.Serialize(rows);
                        RunReports.Write(cache,ProblemFact.Hash("scene2",token,data)+data);
                    }
                    catch(IOException){warning="索引无法保存。";}catch(UnauthorizedAccessException){warning="索引只读。";}
                    catch(InvalidOperationException){warning="大型报告仅本次加载。";}
                }
                if(!File.Exists(path))continue;
                foreach(var f in rows){
                    f.path=path;
                    if(f.kind=="游戏卡顿" && AutoMonitor.Desktop(f.app)){
                        f.kind="桌面帧间隔";
                        f.gap+="桌面程序按需重绘，不能仅凭帧间隔判断卡顿。";
                    }
                    if(f.incident==f.key)f.incident=f.key;
                    f.app=Share(pool,f.app);f.version=Share(pool,f.version);f.boot=Share(pool,f.boot);
                    f.identity=Share(pool,f.identity);f.signature=Share(pool,f.signature);
                    f.errorCode=Share(pool,f.errorCode);
                    f.kind=Share(pool,f.kind);f.gap=Share(pool,f.gap);
                    facts.Add(f);
                }
            }catch(IOException){warning="部分报告无法读取。";}catch(UnauthorizedAccessException){warning="部分报告权限不足。";}
        }
        if(Directory.Exists(dir))foreach(var p in Directory.EnumerateFiles(dir,"*.json").Where(p=>Regex.IsMatch(Path.GetFileName(p),@"^[0-9A-F]{64}-\d+-\d+\.json$") && !active.Contains(Path.GetFileName(p))).Take(64)){
            try{File.Delete(p);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
