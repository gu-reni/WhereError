using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Text.RegularExpressions;

// The recorder lock gives one worker ownership of the current report.
internal sealed class RunReports {
    internal const string Divider="\r\n—— 早前记录 ——\r\n";
    internal static string[] Sections(string text){return text.Split(new[]{Divider},StringSplitOptions.RemoveEmptyEntries);}
    internal const string CurrentName="当前运行报告.txt";
    internal const string AppFolder="软件故障";
    internal const string Checkpoint="运行报告.cache";
    const string BootPrefix="启动标识（UTC） ";
    const string ApplicationFilter="(Provider[@Name='Application Error'] and EventID=1000) or (Provider[@Name='Application Hang'] and EventID=1002)";
    readonly string root, current, session, apps;
    readonly DateTime boot;
    readonly SortedDictionary<string,string> entries=new SortedDictionary<string,string>(StringComparer.Ordinal);
    readonly EventProgress application,system,policy;
    DateTime nextPolicy;
    string policyWarning="";
    readonly DesktopHistory performance;
    readonly Reproduction reproduction=new Reproduction();
    Sample latest;
    Thread worker;
    readonly NetworkMonitor network;
    internal static volatile bool SystemStopping;
    internal RunReports(string root,DateTime boot){
        this.root=root;this.boot=boot;
        performance=new DesktopHistory(root,boot);
        network=new NetworkMonitor(root);
        current=Path.Combine(root,CurrentName);
        string key=Recorder.BootKey(boot);
        session=Path.Combine(root,"sessions",key);
        apps=Path.Combine(root,"reports",AppFolder,key);
        application=new EventProgress(session,boot,"Application",ApplicationFilter);
        system=new EventProgress(session,boot,"System","Provider[@Name='Application Popup'] and EventID=26");
        policy=new EventProgress(session,boot,StartupDiagnosis.PolicyLog,StartupDiagnosis.PolicyFilter);
    }
    internal static string Stamp(DateTime t){return t.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");}
    internal static string FileStamp(DateTime t){return t.ToLocalTime().ToString("yyyy-MM-dd_HH-mm-ss");}
    internal static string Read(string path){
        using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var reader=new StreamReader(file))return reader.ReadToEnd();
    }
    internal static void Write(string path,string text){Write(path,text,true);}
    internal static void Write(string path,string text,bool durable){
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var writer=new StreamWriter(file,new UTF8Encoding(true))){
                writer.Write(text);writer.Flush();if(durable)file.Flush(true);
            }
            if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
        }finally{File.Delete(temp);}
    }
    internal void Initialize(){
        Directory.CreateDirectory(session);
        if(File.Exists(current)){
            var header=File.ReadLines(current).Skip(1).FirstOrDefault();
            if(header!=null && header.StartsWith(BootPrefix)){
                string old=header.Substring(BootPrefix.Length); DateTime parsed;
                if(old!=Recorder.BootKey(boot) && DateTime.TryParseExact(old,"yyyyMMddTHHmmss",CultureInfo.InvariantCulture,DateTimeStyles.None,out parsed)){
                    string oldDir=Directory.CreateDirectory(Path.Combine(root,"sessions",old)).FullName;
                    Write(Path.Combine(oldDir,Checkpoint),Read(current));
                }
            }
        }
        if(Directory.Exists(apps))foreach(string path in Directory.GetFiles(apps,"*.txt")){
            Restore(path);
        }
        Render(DateTime.UtcNow,"正在核对本次启动的 Windows 应用程序日志。");
    }
    void Restore(string path){
        try{
            string first=null;
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var reader=new StreamReader(stream)){
                string line;
                while((line=reader.ReadLine())!=null){
                    if(line=="—— 早前记录 ——"){first=null;continue;}
                    if(first==null && line.Length!=0)first=line;
                    if(first!=null && line.StartsWith("事件索引　",StringComparison.Ordinal)){
                        entries[line.Substring("事件索引　".Length)]=first;first=null;
                    }
                }
            }
            if(first!=null)entries[Path.GetFileName(path)]=first;
        }catch(FileNotFoundException){}
    }
    internal void Start(){
        Initialize();
        network.Start();
        worker=new Thread(Loop){IsBackground=true,Priority=ThreadPriority.BelowNormal,Name="Application reports"};worker.Start();
    }
    internal void Observe(Sample sample){
        Interlocked.Exchange(ref latest,sample);
        performance.Observe(Hardware.LastTraffic,sample.utc);
    }
    internal void Join(){if(worker!=null)worker.Join(4000);network.Join();}
    void Loop(){
        do{
            try{Refresh(DateTime.UtcNow);}
            catch(Exception e){
                if(e is IOException || e is UnauthorizedAccessException)CaptureHealth.WriteFailure();
                try{Render(DateTime.UtcNow,"应用程序事件核对未完成，将重试。"+e.Message);}
                catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }while(!Recorder.Shutdown.WaitOne(30000));
        try{Refresh(DateTime.UtcNow,SystemStopping?"已收到 Windows 关机或重启通知。":"记录服务已停止。");}
        catch(Exception){/* Keep the last complete report if Windows is already shutting down. */}
    }
    void Refresh(DateTime until,string status="后台记录中。"){
        try{performance.Save();}
        catch(IOException){CaptureHealth.WriteFailure();status+=" 性能摘要写入失败。";}
        catch(UnauthorizedAccessException){CaptureHealth.WriteFailure();status+=" 性能摘要写入权限不足。";}
        bool pending=application.Pump(until,f=>Add(f));
        try{pending|=system.Pump(until,f=>Add(f));}
        catch(EventLogException){status+=" 启动错误日志不可用。";}
        catch(UnauthorizedAccessException){status+=" 启动错误日志权限不足。";}
        if(until>=nextPolicy || SystemStopping){
            nextPolicy=until.AddMinutes(5);
            try{
                if(policy.Pump(until,f=>Add(f))){pending=true;nextPolicy=until;}
                policyWarning="";
            }catch(EventLogException){policyWarning=" 应用策略日志不可用。";}
            catch(UnauthorizedAccessException){policyWarning=" 应用策略日志权限不足。";}
        }
        Render(until,status+policyWarning+(pending?" 事件较多，正在分批补查。":""));
    }
    internal static string Field(Fact fact,string name,string fallback){
        string s;
        if(fact.fields==null || (!fact.fields.TryGetValue(name,out s) && !fact.fields.TryGetValue(fallback,out s)) || string.IsNullOrWhiteSpace(s))return "";
        return new string(s.Take(240).Select(c=>char.IsControl(c)?' ':c).ToArray()).Trim();
    }
    internal static string Explain(string code){
        switch(code.ToLowerInvariant().Replace("0x","")){
            case "c0000005":return "访问冲突：程序尝试读取、写入或执行无效地址。模块名只能定位异常出现的位置。";
            case "c0000374":return "Windows 检测到堆内存损坏，损坏可能早于报错位置。";
            case "c0000409":return "进程快速失败。仅凭此码不能确定触发快速失败的具体原因。";
            case "e0434352":return "CLR 异常。可结合同时刻的 .NET Runtime 记录定位托管异常。";
            case "c000001d":return "进程执行了非法指令，需结合调用栈定位。";
            default:return "现有事件不足以确定根因，可结合该程序自己的日志或崩溃转储继续排查。";
        }
    }
    internal void Add(Fact f,List<Fact> evidence=null){
        bool hang=f.provider=="Application Hang" && f.id==1002;
        var startup=StartupDiagnosis.Parse(f);
        bool launch=startup!=null,blocked=launch && startup.policy;
        if(f.time<boot || (!launch && !hang && (f.provider!="Application Error" || f.id!=1000)))return;
        string name=launch?startup.app:Field(f,"AppName","0");
        name=name.Split('\\','/').Last();if(name.Length==0)name="未知程序";
        string safe=new string(name.Take(55).Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c).ToArray());
        string kind=launch?"软件启动失败":hang?"软件无响应":"软件崩溃";
        string file=FileStamp(f.time)+"_"+kind+"_"+safe+(blocked?"_AppLocker":"")+"_事件"+f.record+".txt";
        if(entries.ContainsKey(file))return;
        string legacy=Path.Combine(apps,file);
        string bucket=FileStamp(f.time).Substring(0,10)+"_00-00-00_"+kind+"_"+safe+"_当日汇总.txt";
        string path=ReportFiles.NextBucket(root,Path.Combine(apps,bucket));
        Directory.CreateDirectory(apps);
        string module=launch?startup.component:Field(f,"ModuleName","3"),code=launch?startup.code:Field(f,"ExceptionCode","6");
        string summary=Stamp(f.time)+"  "+kind+"  "+name+(hang?"":blocked?"  AppLocker":"  "+code+"  "+module);
        if(ReportFiles.Deleted(root,legacy) || ReportFiles.Deleted(root,path)){entries[file]=summary;return;}
        if(File.Exists(legacy)){entries[file]=summary;return;}
        var b=new StringBuilder().AppendLine(summary).AppendLine().AppendLine((blocked?"Windows 应用策略日志  ":launch?"Windows 系统日志  ":"Windows 应用程序日志  ")+f.provider+" / "+f.id+" / 记录号 "+f.record);
        b.AppendLine("程序名称  "+name);
        b.AppendLine("发生 UTC  "+f.time.ToUniversalTime().Ticks).AppendLine("发现 UTC  "+DateTime.UtcNow.Ticks);
        if(!launch){
            string exe=Field(f,"AppPath",hang?"ExeFileName":"10");
            if(hang && exe=="")exe=Field(f,"5","5");
            string identity=ProblemFact.Identity(exe,name);
            if(identity!="")b.AppendLine("程序标识  "+identity);
            string report=Field(f,"IntegratorReportId","ReportId");Guid guid;
            if(Guid.TryParse(report,out guid))b.AppendLine("Windows 报告标识  "+guid);
            string version=Field(f,"AppVersion","1");
            if(version!="")b.AppendLine("程序版本  "+version);
        }
        if(launch){
            if(startup.identity!="")b.AppendLine("程序标识  "+startup.identity);
            if(code!="")b.AppendLine("错误代码  "+code);
            if(module!="")b.AppendLine("缺失组件  "+module);
            b.AppendLine(StartupDiagnosis.Explain(startup.Reason)).AppendLine("先试  "+StartupDiagnosis.Next(startup.Reason));
        }
        else if(hang){
            b.AppendLine("应用停止响应。该事件本身不能确认进程发生异常崩溃。");
            long born=HangEvidence.Birth(f);
            if(born>0)b.AppendLine("挂起进程启动 UTC  "+born);
            string type=Field(f,"HangType","9");
            if(type!="")b.AppendLine("挂起类型  "+type);
        }
        else{
            string early=StartupDiagnosis.EarlyCrash(f);
            if(early!="")b.AppendLine("启动线索  "+early);
            b.AppendLine("故障模块  "+(module==""?"未记录":module)).AppendLine("异常代码  "+(code==""?"未记录":code)).AppendLine(Explain(code));
            string offset=Field(f,"FaultingOffset","7");
            if(offset!="")b.AppendLine("异常偏移  "+offset);
        }
        b.AppendLine().AppendLine("相关 Windows 事件");
        try{
            if(evidence==null){
                DateTime from=f.time.AddMinutes(-1)>boot?f.time.AddMinutes(-1):boot;
                evidence=Analysis.Events(from,f.time,"(Provider[@Name='Display'] and EventID=4101) or Provider[@Name='Microsoft-Windows-WHEA-Logger'] or (Provider[@Name='Microsoft-Windows-Resource-Exhaustion-Detector'] and EventID=2004)",25);
                if(code.EndsWith("e0434352",StringComparison.OrdinalIgnoreCase))
                    evidence.AddRange(Analysis.Events(from,f.time,"Provider[@Name='.NET Runtime'] and EventID=1026",25,"Application"));
            }
            bool found=false;
            foreach(var e in evidence.OrderBy(e=>e.time)){
                string clue;
                if(e.provider==".NET Runtime"){
                    string message=e.fields==null?"":string.Join("\n",e.fields.Values);
                    if(!Regex.IsMatch(message,@"(?im)^\s*(?:Application|应用程序)\s*[:：]\s*"+Regex.Escape(name)+@"\s*$"))continue;
                    var type=Regex.Match(message,@"\b(?:[A-Za-z_][\w]*\.)+[A-Za-z_][\w]*Exception\b");
                    clue="同名程序的托管异常"+(type.Success?"  "+type.Value:"");
                }else if(e.provider=="Display")clue="显示驱动曾超时并恢复";
                else if(e.provider=="Microsoft-Windows-WHEA-Logger")clue="系统报告过硬件错误";
                else if(e.provider=="Microsoft-Windows-Resource-Exhaustion-Detector")clue="系统报告过资源耗尽";
                else continue;
                b.AppendLine(Stamp(e.time)+"  "+clue+"  "+e.provider+" / "+e.id+" / #"+e.record);found=true;
            }
            if(!found)b.AppendLine("在事件前一分钟内未找到匹配的系统线索。");
        }catch(EventLogException){b.AppendLine("相关事件暂时无法读取。");}
        catch(UnauthorizedAccessException){b.AppendLine("相关事件的读取权限不足。");}
        Sample capture;
        var sample=Before(f.time,out capture);
        b.AppendLine().AppendLine("事件前的硬件采样");
        b.AppendLine(sample==null?"此前 30 秒内没有可用采样。":Describe(sample));
        bool covered=capture!=null;
        if(covered)b.AppendLine("事件前 5 秒内的系统采样　CPU "+capture.metrics["CPU load %"].ToString("0.#")+
            "%　内存 "+capture.metrics["Memory load %"].ToString("0.#")+"%　DPC "+capture.metrics["CPU DPC %"].ToString("0.##")+
            "%　硬件中断 "+capture.metrics["CPU ISR %"].ToString("0.##")+"%。");
        if(sample!=null && sample.metrics.Any(p=>p.Key.EndsWith("thermal limit") && p.Value==1))b.AppendLine("该样本中 GPU 热限制标志有效。");
        b.AppendLine("相邻的系统事件和采样反映同一时间段的状态，不能单凭时间接近确定软件故障原因。");
        b.AppendLine("事件索引　"+file);
        string previous=File.Exists(path)?Read(path):"";
        var items=Sections(previous).Where(item=>!item.Contains("事件索引　"+file)).Concat(new[]{b.ToString()});
        ReportFiles.Publish(root,path,string.Join(Divider,items.OrderByDescending(item=>item,StringComparer.Ordinal)));
        entries[file]=summary;
        if(!launch && f.time>=DateTime.UtcNow.AddDays(-1)){
            try{reproduction.Register(root,ProblemFact.Parse(path,b.ToString(),0,DateTime.UtcNow.Ticks),covered,DateTime.UtcNow.Ticks);}
            catch(Exception e){System.Diagnostics.Trace.WriteLine("复现计划未更新 "+e.GetType().Name);}
        }
    }
    Sample Before(DateTime time,out Sample capture){
        var live=Interlocked.CompareExchange(ref latest,null,null);
        long lower=time.AddSeconds(-30).Ticks;
        Sample best=live!=null && live.utc>=lower && live.utc<=time.Ticks?live:null;
        // Recorder ticks may be faster than sensor updates. Keep the most recent
        // complete sample independently so a later CPU-only row cannot hide it.
        capture=Reproduction.Covered(best,time.Ticks)?best:null;
        foreach(string file in Directory.GetFiles(session,"*.log").OrderByDescending(f=>f)){
            long start;
            if(!long.TryParse(Path.GetFileName(file).Split('-')[0],out start)||start>time.Ticks)continue;
            using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var reader=new StreamReader(stream)){
                string line;
                while((line=reader.ReadLine())!=null){
                    var s=Recorder.Decode(line);
                    if(s!=null && s.utc>=lower && s.utc<=time.Ticks && (best==null || s.utc>best.utc))best=s;
                    if(Reproduction.Covered(s,time.Ticks) && (capture==null || s.utc>capture.utc))capture=s;
                }
            }
            if(start<=lower || (best!=null && (capture!=null || start<=time.Ticks-5*TimeSpan.TicksPerSecond)))break;
        }
        return best;
    }
    static string Describe(Sample s){
        double used;
        return Stamp(new DateTime(s.utc,DateTimeKind.Utc))+"  CPU "+Metrics.Temperature(s.metrics,true)+"  GPU "+Metrics.Temperature(s.metrics,false)+
            (s.metrics.TryGetValue("Memory load %",out used)?"  内存使用率 "+used+"%":"");
    }
    internal void Render(DateTime now,string status){
        try{reproduction.Save(root);}catch(IOException){status+=" 复现计划未写入。";}catch(UnauthorizedAccessException){status+=" 复现计划写入权限不足。";}
        var s=Interlocked.CompareExchange(ref latest,null,null);
        var b=new StringBuilder().AppendLine("WhereError · 当前运行报告").AppendLine(BootPrefix+Recorder.BootKey(boot))
            .AppendLine("本次开机  "+Stamp(boot)).AppendLine("最近更新  "+Stamp(now)).AppendLine(status).AppendLine(CaptureHealth.Summary(now))
            .AppendLine().AppendLine("最近采样").AppendLine(s==null?"等待采样。":Describe(s))
            .AppendLine().AppendLine(DesktopHistory.Heading).AppendLine(performance.Current(now.Ticks))
            .AppendLine().AppendLine(Reproduction.Status(root))
            .AppendLine().AppendLine("网络诊断").AppendLine(network.summary)
            .AppendLine().AppendLine("软件和游戏事件（本地时间）");
        if(entries.Count==0)b.AppendLine("目前没有已记录的软件崩溃、无响应或启动失败事件。");
        foreach(var line in entries.Values)b.AppendLine(line);
        Write(current,b.ToString());
    }
    internal static void RecoverTail(string root,DateTime prior,DateTime boot){
        // Recover Application events that reached Windows after the last periodic update.
        var reports=new RunReports(root,prior);
        if(!Directory.Exists(reports.session))return;
        if(Directory.Exists(reports.apps))
            foreach(string path in Directory.GetFiles(reports.apps,"*.txt"))reports.Restore(path);
        var end=boot.AddTicks(-1);
        reports.application.Pump(end,f=>reports.Add(f));
        reports.system.Pump(end,f=>reports.Add(f));
    }
}
