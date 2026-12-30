using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Threading;

internal sealed class Health {
    internal const string FileName="health.cache", Changes="changes.cache";
    readonly string root;
    readonly Queue<Dictionary<string,long>> memory=new Queue<Dictionary<string,long>>();
    readonly List<string> findings=new List<string>();
    internal IEnumerable<string> Results{get{return findings;}}
    readonly List<string> inventory=new List<string>();
    internal Health(string root){this.root=root;}
    internal static string Load(string dir,string file){
        string path=Path.Combine(dir,file);
        return File.Exists(path)?RunReports.Read(path):"";
    }
    internal void Start(){
        new Thread(delegate(){
            int pass=0;
            while(!Recorder.Shutdown.WaitOne(pass==0?8000:60000)){
                try{
                    MemorySample();
                    if(pass%15==0)Inspect();
                    string text="检查于 "+RunReports.Stamp(DateTime.UtcNow)+"\r\n"+Trend(memory)+"\r\n"+string.Join("\r\n",findings);
                    RunReports.Write(Path.Combine(root,FileName),text);
                }catch(Exception ex){System.Diagnostics.Trace.WriteLine(ex.Message);}
                pass++;
            }
        }){IsBackground=true,Priority=ThreadPriority.BelowNormal,Name="Health checks"}.Start();
    }
    void MemorySample(){
        var rows=ProcessComparison.Snapshot();
        if(rows==null){memory.Clear();return;}
        var values=new Dictionary<string,long>();
        foreach(var p in rows.Where(p=>p.Value.privateBytes>=32*1048576L))
            values[p.Value.name+" · "+p.Key+" / "+p.Value.born]=p.Value.privateBytes;
        memory.Enqueue(values);while(memory.Count>31)memory.Dequeue();
    }
    internal static string Trend(IEnumerable<Dictionary<string,long>> source){
        var samples=source.ToArray();
        if(samples.Length<11)return "内存趋势　正在积累样本（"+samples.Length+" / 11）";
        var warnings=new List<string>();
        foreach(var key in samples.Last().Keys){
            var points=samples.Reverse().TakeWhile(v=>v.ContainsKey(key)).Select(v=>v[key]).Reverse().ToArray();
            if(points.Length<11)continue;
            long change=(points.Last()-points.First())/1048576;
            int rises=points.Zip(points.Skip(1),(a,b)=>b>a).Count(x=>x);
            if(change>=512 && rises>=0.7*(points.Length-1))
                warnings.Add("关注　"+key.Split('/')[0]+"私有内存经过 "+(points.Length-1)+" 个采样间隔增长 "+change+" MiB。空闲后仍不回落时，可能存在泄漏。");
        }
        return warnings.Count==0?"内存趋势　近期未见持续大幅增长":string.Join("\r\n",warnings.Take(5));
    }
    void Probe(string label,Action collect){
        try{collect();}catch(Exception){findings.Add("数据不足　"+label+"暂不可读");}
    }
    static void Query(string scope,string sql,Action<ManagementObject> collect){
        using(var search=new ManagementObjectSearcher(scope,sql)){
            search.Options.Timeout=TimeSpan.FromSeconds(12);
            using(var results=search.Get())foreach(ManagementObject row in results)using(row)collect(row);
        }
    }
    internal static string Difference(string previous,IEnumerable<string> now,DateTime at){
        var old=new HashSet<string>(previous.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries));
        if(old.Count==0)return "";
        var current=new HashSet<string>(now);
        var lines=new List<string>();
        foreach(string item in current.Except(old).Take(60))lines.Add(RunReports.Stamp(at)+"　新增或变更　"+item);
        foreach(string item in old.Except(current).Take(60))lines.Add(RunReports.Stamp(at)+"　此前记录　"+item);
        return string.Join("\r\n",lines);
    }
    void Drivers(){
        inventory.Clear();
        Query(@"root\cimv2","SELECT DeviceName,DriverVersion,DeviceClass FROM Win32_PnPSignedDriver",row=>{
            if(row["DriverVersion"]!=null && row["DeviceName"]!=null)
                inventory.Add(row["DeviceClass"]+"　"+row["DeviceName"]+"　"+row["DriverVersion"]);
        });
        if(inventory.Count==0){findings.Add("数据不足　未读取到驱动列表");return;}
        var list=inventory.Distinct().OrderBy(v=>v,StringComparer.Ordinal).ToArray();
        string old=Load(root,"drivers.cache"),next=string.Join("\r\n",list);
        if(old!=next){
            string changes=Difference(old,list,DateTime.UtcNow);
            if(changes!=""){
                var lines=(changes+"\r\n"+Load(root,Changes)).Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
                RunReports.Write(Path.Combine(root,Changes),string.Join("\r\n",lines.Distinct().Take(300)));
            }
            RunReports.Write(Path.Combine(root,"drivers.cache"),next);
        }
        findings.Add("驱动快照　"+list.Length+" 项，版本变化见系统时间线");
    }
    internal const string EventFilter="(Provider[@Name='Microsoft-Windows-WindowsUpdateClient'] and (EventID=19 or EventID=20)) or (Provider[@Name='Microsoft-Windows-Kernel-PnP'] and (EventID=219 or EventID=411)) or (Provider[@Name='Service Control Manager'] and (EventID=7031 or EventID=7045)) or (Provider[@Name='Display'] and EventID=4101) or Provider[@Name='Microsoft-Windows-WHEA-Logger'] or (Provider[@Name='Microsoft-Windows-Resource-Exhaustion-Detector'] and EventID=2004) or "+FaultContext.StorageFilter;
    internal static string Describe(Fact e){
        string kind;
        switch(e.id){
            case 19:kind="更新成功";break;case 20:kind="更新失败";break;
            case 7045:kind="安装服务";break;case 7031:kind="服务意外退出";break;
            case 219:case 411:kind="设备驱动异常";break;
            case 4101:kind="显卡驱动恢复";break;case 2004:kind="资源耗尽";break;
            default:kind="存储设备异常";break;
        }
        if(e.provider.Contains("WHEA"))kind="硬件错误记录";
        if(FaultContext.Storage(e))kind="存储设备异常";
        if(e.provider=="Microsoft-Windows-Kernel-Power" && e.id==42)kind="进入睡眠";
        if(e.provider=="Microsoft-Windows-Power-Troubleshooter" && e.id==1)kind="系统唤醒";
        if(e.provider=="User32" && e.id==1074)kind="关机或重启请求";
        if(e.provider=="EventLog" && e.id==6006)kind="日志服务停止";
        string detail=(e.detail??"").Replace('\r',' ').Replace('\n',' ');
        return RunReports.Stamp(e.time)+"　"+kind+"　"+(FaultContext.Storage(e)?FaultContext.DiskKind(e.id)+" ":e.provider.Contains("WHEA")?FaultContext.Hardware(e):"")+e.provider+" #"+e.id+"　"+detail.Substring(0,Math.Min(200,detail.Length));
    }
    internal static string Timeline(string root,DateTime from,DateTime to){
        var rows=new List<string>();
        foreach(string line in Load(root,Changes).Split('\n')){
            DateTime when;
            if(line.Length>=19 && DateTime.TryParseExact(line.Substring(0,19),"yyyy-MM-dd HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.AssumeLocal,out when) &&
                when.ToUniversalTime()>=from && when.ToUniversalTime()<=to)rows.Add(line.TrimEnd());
        }
        try{rows.AddRange(Analysis.Events(from,to,EventFilter+" or "+FaultContext.PowerFilter,250).Select(Describe));}
        catch(Exception){rows.Add("系统事件日志无法读取");}
        try{
            var devices=Analysis.Events(from,to,"EventID=400 or EventID=410 or EventID=411 or EventID=420",300,"Microsoft-Windows-Kernel-PnP/Configuration");
            foreach(var e in devices.Where(d=>d.detail.IndexOf("USB\\",StringComparison.OrdinalIgnoreCase)>=0))
                rows.Add(RunReports.Stamp(e.time)+"　USB "+(e.id==420?"设备移除":e.id==411?"启动失败":e.id==410?"设备启动":"设备配置")+"　"+e.detail);
        }catch(Exception){rows.Add("USB 配置日志不可用");}
        return rows.Count==0?"该时段没有匹配的系统变更或异常记录。":string.Join("\r\n\r\n",rows.OrderByDescending(s=>s,StringComparer.Ordinal));
    }
    void DeviceCheck(){
        int count=0;
        Query(@"root\cimv2","SELECT Name,ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0",row=>{
            int code=Convert.ToInt32(row["ConfigManagerErrorCode"]);
            if(code==22)return;
            count++;if(count<=12)findings.Add("关注　设备 "+row["Name"]+"，设备管理器代码 "+code);
        });
        if(count==0)findings.Add("设备管理器　未发现已启用设备的错误代码");
    }
    void Storage(){
        int found=0;
        Query(@"root\Microsoft\Windows\Storage","SELECT FriendlyName,HealthStatus FROM MSFT_PhysicalDisk",row=>{
            found++;
            string code=Convert.ToString(row["HealthStatus"]);
            findings.Add((code=="0"?"存储状态　":code=="1" || code=="2"?"异常　":"数据不足　")+row["FriendlyName"]+" · "+(code=="0"?"Windows 报告健康":code=="1"?"警告":code=="2"?"不健康":"状态未知"));
        });
        if(found==0)findings.Add("数据不足　磁盘健康状态不可用");
    }
    internal static string DriveChecks(){
        var probe=new Health(null);probe.ReadDrives();
        return string.Join("\r\n",probe.findings);
    }
    void ReadDrives(){
        Probe("存储健康",Storage);
        Probe("SMART",()=>{
            int count=0;
            try{Query(@"root\wmi","SELECT InstanceName,PredictFailure FROM MSStorageDriver_FailurePredictStatus",r=>{
                count++;bool warn=Convert.ToBoolean(r["PredictFailure"]);
                findings.Add((warn?"异常　":"SMART　")+"设备 "+count+(warn?" 报告预测故障，优先备份":" 未报告预测故障"));
            });}catch(ManagementException){findings.Add("数据不足　当前硬件或驱动未提供 SMART 预测接口，可对照 Windows 存储状态。");return;}
            if(count==0)findings.Add("数据不足　设备没有提供 SMART 预测状态");
        });
    }
    internal void Inspect(){
        findings.Clear();
        Probe("系统盘",()=>{
            var drive=new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
            double free=drive.AvailableFreeSpace/1073741824.0;
            findings.Add((free<10 || drive.AvailableFreeSpace<drive.TotalSize/20?"关注　":"系统盘　")+drive.Name+" 可用 "+free.ToString("0.0")+" GiB");
        });
        var drives=Hardware.LastStorage;
        if(string.IsNullOrEmpty(drives))drives=DriveChecks();
        findings.AddRange(drives.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries));
        Probe("设备检查",DeviceCheck);
        Probe("系统事件",()=>{
            var now=DateTime.UtcNow;
            var rows=Analysis.Events(now.AddDays(-1),now,EventFilter,150).Where(e=>e.provider.Contains("WHEA") || (e.id!=19 && e.id!=7045));
            int total=0;
            foreach(var group in rows.GroupBy(e=>e.provider+" / "+e.id)){
                total++;findings.Add("关注　近 24 小时 "+group.Count()+" 次，最近 "+Describe(group.First()));
            }
            if(total==0)findings.Add("系统事件　近 24 小时未发现匹配的异常事件");
        });
        Probe("驱动版本",Drivers);
        findings.Add("设备与事件检查时间　"+RunReports.Stamp(DateTime.UtcNow));
    }
}
