using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.IO;

internal sealed class NetRound {
    internal DateTime at;
    internal string path,adapter,note,reset;
    internal bool hasRoute,comparable;
    internal int gateway=-2,first=-2,second=-2;
    internal long errors,drops;
    internal double up=-1,down=-1;
}
internal sealed class NetworkMonitor {
    internal const string ReportName="网络诊断报告.txt";
    const int Unavailable=-2;
    static readonly IPAddress[] IPv4={IPAddress.Parse("223.5.5.5"),IPAddress.Parse("119.29.29.29")};
    static readonly IPAddress[] IPv6={IPAddress.Parse("2400:3200::1"),IPAddress.Parse("2402:4e00::")};
    readonly string root;
    Thread worker;
    internal volatile string summary="网络诊断正在等待采样。";
    readonly Queue<NetRound> recent=new Queue<NetRound>();
    readonly Queue<KeyValuePair<DateTime,string>> history=new Queue<KeyValuePair<DateTime,string>>();
    DateTime lastWrite;
    string lastDiagnosis;
    long lastRankedWindow;
    string previousPath;
    Guid lastAdapter;
    DateTime lastConnected,nextEvents;
    List<Fact> resets=new List<Fact>();
    long lastTick,bytesIn,bytesOut,errors,drops;
    readonly StutterReports stutters;
    internal NetworkMonitor(string root){this.root=root;stutters=new StutterReports(root);}
    internal void Start(){worker=new Thread(Loop){Name="Network diagnosis",IsBackground=true};worker.Start();}
    internal void Join(){if(worker!=null)worker.Join(3000);}

    // Windows x64 SOCKADDR_INET and MIB_IPFORWARD_ROW2 (netioapi.h).
    [DllImport("iphlpapi")] static extern uint GetBestRoute2(IntPtr luid,uint index,IntPtr src,byte[] dest,uint flags,[Out] byte[] route,[Out] byte[] bestSource);
    sealed class Route {
        internal uint index;
        internal IPAddress hop;
    }
    static Route Via(IPAddress address){
        var sockaddr=new byte[28];bool v6=address.AddressFamily==AddressFamily.InterNetworkV6;
        sockaddr[0]=(byte)address.AddressFamily;address.GetAddressBytes().CopyTo(sockaddr,v6?8:4);
        var row=new byte[104];if(GetBestRoute2(IntPtr.Zero,0,IntPtr.Zero,sockaddr,0,row,new byte[28])!=0)return null;
        uint index=BitConverter.ToUInt32(row,8);
        var bytes=new byte[v6?16:4];Array.Copy(row,44+(v6?8:4),bytes,0,bytes.Length);
        var hop=new IPAddress(bytes);
        if(v6 && hop.IsIPv6LinkLocal)hop.ScopeId=index;
        return new Route{index=index,hop=hop.Equals(IPAddress.Any)||hop.Equals(IPAddress.IPv6Any)?null:hop};
    }
    static async Task<int> Echo(IPAddress target){
        if(target==null)return Unavailable;
        try{using(var ping=new Ping()){
            var reply=await ping.SendPingAsync(target,800).ConfigureAwait(false);
            return reply.Status==IPStatus.Success?(int)reply.RoundtripTime:-1;
        }}catch(PingException){return Unavailable;}catch(SocketException){return Unavailable;}
    }
    static int Index(NetworkInterface adapter,bool ipv6){
        var props=adapter.GetIPProperties();
        if(ipv6){var p=props.GetIPv6Properties();return p==null?-1:p.Index;}
        var v4=props.GetIPv4Properties();return v4==null?-1:v4.Index;
    }
    NetRound Sample(){
        var n=new NetRound{at=DateTime.UtcNow};
        var targets=IPv4;var a=Via(targets[0]);var b=Via(targets[1]);
        if(a==null && b==null){targets=IPv6;a=Via(targets[0]);b=Via(targets[1]);}
        var primary=a??b;
        if(primary==null){
            n.note=NetworkInterface.GetIsNetworkAvailable()?"Windows 未找到到两个公网探测目标的 IPv4 或 IPv6 路由。":"Windows 未检测到已连接的网络接口。";
            if(n.at-lastConnected<TimeSpan.FromSeconds(60))n.reset=RecentReset(lastAdapter,n.at);
            previousPath=null;return n;
        }
        n.hasRoute=true;n.comparable=a!=null && b!=null && a.index==b.index && Equals(a.hop,b.hop);
        n.path=targets[0]+"|"+RouteKey(a)+"|"+RouteKey(b);
        var adapters=NetworkInterface.GetAllNetworkInterfaces();
        NetworkInterface active=null;
        foreach(var adapter in adapters){
            try{if(Index(adapter,targets==IPv6)==primary.index){active=adapter;break;}}
            catch(NetworkInformationException){}
            catch(NotSupportedException){}
        }
        n.adapter=active==null?"接口 "+primary.index:active.Name+"（"+active.NetworkInterfaceType+"）";
        lastConnected=n.at;lastAdapter=Guid.Empty;
        if(active!=null){
            if(Guid.TryParse(active.Id,out lastAdapter))n.reset=RecentReset(lastAdapter,n.at);
            if(active.OperationalStatus!=OperationalStatus.Up)n.note="Windows 报告选定的网络接口未连接。";
            try{ReadCounters(n,active.GetIPStatistics());}
            catch(NetworkInformationException){lastTick=0;}
            catch(NotSupportedException){lastTick=0;}
        }
        previousPath=n.path;
        var probes=new[]{Echo(primary.hop),Echo(a==null?null:targets[0]),Echo(b==null?null:targets[1])};
        Task.WaitAll(probes);n.gateway=probes[0].Result;n.first=probes[1].Result;n.second=probes[2].Result;
        return n;
    }
    static string RouteKey(Route route){return route==null?"—":route.index+"@"+route.hop;}
    string RecentReset(Guid adapter,DateTime at){
        if(at>=nextEvents){
            nextEvents=at.AddSeconds(30);
            try{resets=Analysis.Events(at.AddMinutes(-2),at,"Provider[@Name='Microsoft-Windows-NDIS'] and EventID=10400",32);}
            catch(EventLogException){resets.Clear();}
            catch(UnauthorizedAccessException){resets.Clear();}
            catch(System.Security.SecurityException){resets.Clear();}
        }
        var reset=resets.FirstOrDefault(e=>MatchesReset(e,adapter,at));
        return reset==null?null:RunReports.Stamp(reset.time)+"  Windows 记录到该网卡开始重置（NDIS 10400）。";
    }
    internal static bool MatchesReset(Fact e,Guid adapter,DateTime at){
        string value;Guid id;
        return adapter!=Guid.Empty && e.provider=="Microsoft-Windows-NDIS" && e.id==10400 && e.time<=at &&
            at-e.time<=TimeSpan.FromMinutes(2) && e.fields!=null && e.fields.TryGetValue("IfGuid",out value) &&
            Guid.TryParse(value,out id) && id==adapter;
    }
    void ReadCounters(NetRound n,IPInterfaceStatistics stats){
        long now=Stopwatch.GetTimestamp();
        long err=stats.IncomingPacketsWithErrors+stats.OutgoingPacketsWithErrors;
        long discarded=stats.IncomingPacketsDiscarded+stats.OutgoingPacketsDiscarded;
        double elapsed=(now-lastTick)/(double)Stopwatch.Frequency;
        if(lastTick>0 && previousPath==n.path && elapsed>0 && elapsed<=20 && stats.BytesSent>=bytesOut && stats.BytesReceived>=bytesIn){
            n.up=(stats.BytesSent-bytesOut)/elapsed;n.down=(stats.BytesReceived-bytesIn)/elapsed;
            n.errors=Math.Max(0,err-errors);n.drops=Math.Max(0,discarded-drops);
        }
        lastTick=now;bytesIn=stats.BytesReceived;bytesOut=stats.BytesSent;errors=err;drops=discarded;
    }
    static bool Bad(int[] values,int threshold){
        return values.Length>=4 && values.Count(v=>v==-1 || v>=threshold)*2>=values.Length && !values.Contains(Unavailable);
    }
    internal static string Diagnose(NetRound[] samples){
        if(samples.Length==0)return "等待网络采样。";
        var last=samples.Last();
        if(!last.hasRoute || !string.IsNullOrEmpty(last.note))return "本机连接或路由异常。"+last.note+" "+(last.reset??"请先检查 Wi-Fi、网线、VPN 和网卡状态。");
        if(last.reset!=null)return last.reset+" 请对照卡顿时间，排查本机网卡、驱动和电源管理。";
        if(samples.Any(s=>s.errors>0 || s.drops>0))return "本机网卡报告新增错误或丢弃。优先检查驱动、链路质量及本机队列拥堵。";
        if(samples.Length<4)return "正在建立网络基线。";
        if(!last.comparable)return "两个公网目标未走同一条可用路由，暂不能分段定位。";
        var gw=samples.Select(s=>s.gateway).ToArray();var a=samples.Select(s=>s.first).ToArray();var b=samples.Select(s=>s.second).ToArray();
        bool badA=Bad(a,180),badB=Bad(b,180),badGW=Bad(gw,60);
        bool gwOk=gw.All(v=>v>=0 && v<60);
        if(badA && badB){
            if(!a.Concat(b).Any(v=>v>=0))return "两个公网目标均未应答。外网不可达和 ICMP 被限制都可能出现此现象。";
            if(badGW && gw.Any(v=>v>=0))return "到网关和公网均有持续异常。优先排查电脑到路由器之间的 Wi-Fi、网线和路由器负载。使用 VPN 时，下一跳可能是虚拟网关。";
            if(gwOk)return "网关探测稳定，两个公网目标同时异常。优先排查路由器外网出口、带宽拥堵及上游线路。";
            return "公网探测持续异常，网关证据不足，无法区分局域网和上游线路。";
        }
        if(badA || badB)return "单个公网目标或到它的线路异常，尚不足以判断整体网络故障。";
        var misses=samples.Where(s=>s.first==-1 && s.second==-1).ToArray();
        if(misses.Length>=2 && samples.Any(s=>s.first>=0 && s.second>=0)){
            if(gwOk)return "两个公网目标间歇性同时未应答，网关应答稳定。可优先排查外网出口或上游线路，也可能是探测流量被限速。";
            if(misses.All(s=>s.gateway==-1) && gw.Any(v=>v>=0))return "网关和两个公网目标在相同的轮次间歇失联。优先排查本机到网关的链路。";
        }
        if(a.All(v=>v>=0 && v<180) && b.All(v=>v>=0 && v<180)){
            if(!gwOk)return "公网目标可正常响应，网关回包较慢或未响应；仅凭网关探测无法认定路由器故障。";
            return "网关和两个公网目标探测平稳。若只有游戏卡顿，可对照游戏内延迟和帧时间，排查游戏线路、服务器或本机掉帧。";
        }
        return "有零星波动或缺失探测，尚未形成持续异常。";
    }
    internal static string Delay(int n){return n==Unavailable?"不可测":n<0?"未应答":n+" ms";}
    static string Rate(double n){return n<0?"等待采样":(n*8/1000000).ToString("0.00",CultureInfo.InvariantCulture)+" Mbps";}
    static string Stats(IEnumerable<int> readings){
        var all=readings.Where(v=>v!=Unavailable).ToArray();var ok=all.Where(v=>v>=0).OrderBy(v=>v).ToArray();
        if(all.Length==0)return "不可测";
        string count="应答 "+ok.Length+"/"+all.Length;
        if(ok.Length==0)return count;
        double median=((double)ok[(ok.Length-1)/2]+ok[ok.Length/2])/2;
        return count+"，中位 "+median.ToString("0.#")+" ms，最高 "+Delay(ok.Last());
    }
    internal static string Processes(TrafficWindow w,DateTime now){
        if(w==null || now.Ticks-w.end>TimeSpan.TicksPerSecond*60 || now.Ticks<w.end)return "等待近期进程流量采样。";
        var b=new StringBuilder().Append(RunReports.Stamp(new DateTime(w.start,DateTimeKind.Utc))).Append(" 起，")
            .Append(((w.end-w.start)/(double)TimeSpan.TicksPerSecond).ToString("0.0")).AppendLine(" 秒，全机 TCP + UDP");
        if(w.status!=null)b.AppendLine(w.status);
        if(w.top!=null && w.top.Length==0)b.AppendLine("窗口内未观测到进程收发事件。");
        foreach(var p in w.top??new TrafficRate[0])b.AppendLine(p.name+"（PID "+p.pid+"）  上行 "+Rate(p.up)+"  下行 "+Rate(p.down));
        return b.ToString().TrimEnd();
    }
    internal static string Competition(TrafficWindow w,NetRound[] rounds){
        var p=CompetingProcess(w,rounds);
        return p==null?"":"公网波动时 "+p.name+" 同期有较大流量（上行 "+Rate(p.up)+"，下行 "+Rate(p.down)+"）。可暂停该应用复测，确认是否存在带宽争用。";
    }
    internal static TrafficRate CompetingProcess(TrafficWindow w,NetRound[] rounds){
        if(w==null || w.top==null || w.top.Length==0 || w.status!=null || rounds.Length==0 ||
            Math.Abs(rounds.Last().at.Ticks-w.end)>TimeSpan.TicksPerSecond*45)return null;
        var overlap=rounds.Where(r=>r.hasRoute && r.comparable && r.at.Ticks>=w.start && r.at.Ticks<=w.end &&
            (r.first==-1 || r.first>=180) && (r.second==-1 || r.second>=180)).ToArray();
        foreach(var p in w.top){
            if(overlap.Any(r=>Substantial(p.up,r.up) || Substantial(p.down,r.down)))
                return p;
        }
        return null;
    }
    // Byte rates use different, overlapping measurement windows and can differ.
    static bool Substantial(double processRate,double adapterRate){
        return processRate>=125000 && adapterRate>=processRate*0.5 && processRate>=adapterRate*0.25;
    }
    void Update(NetRound n,TrafficWindow traffic){
        bool changed=recent.Count>0 && (recent.Last().path!=n.path || n.at-recent.Last().at>TimeSpan.FromSeconds(20));
        if(changed)recent.Clear();
        recent.Enqueue(n);while(recent.Count>12)recent.Dequeue();
        var rounds=recent.ToArray();string diagnosis=Diagnose(rounds);
        string contention=Competition(traffic,rounds);
        string line=RunReports.Stamp(n.at)+"  "+(changed?"路由或采样窗口变化。":"")+diagnosis;
        string ranked="";
        if(traffic!=null && traffic.end!=lastRankedWindow && Math.Abs(n.at.Ticks-traffic.end)<=60*TimeSpan.TicksPerSecond){
            ranked="\r\n    "+Processes(traffic,DateTime.UtcNow).Replace("\r\n","\r\n    ");
            lastRankedWindow=traffic.end;
        }
        string evidence=RunReports.Stamp(n.at)+"  网关 "+Delay(n.gateway)+" / 公网 A "+Delay(n.first)+" / B "+Delay(n.second)+
            "  接口 "+(n.adapter??"不可用")+" ↑"+Rate(n.up)+" ↓"+Rate(n.down);
        history.Enqueue(new KeyValuePair<DateTime,string>(n.at,evidence+
            (changed?"  路由或采样窗口变化。":"")+(diagnosis!=lastDiagnosis?"  "+diagnosis:"")+(contention==""?"":"  "+contention)+ranked));
        while(history.Count>180 || n.at-history.Peek().Key>TimeSpan.FromMinutes(15))history.Dequeue();
        summary=line+"\r\n"+(contention==""?"":contention+"\r\n")+"接口 "+(n.adapter??"不可用")+"  上行 "+Rate(n.up)+"  下行 "+Rate(n.down)+"\r\n近期进程流量\r\n"+Processes(traffic,DateTime.UtcNow);
        if(!changed && diagnosis==lastDiagnosis && n.at>=lastWrite && n.at-lastWrite<TimeSpan.FromSeconds(15))return;
        var text=new StringBuilder().AppendLine("WhereError · 网络诊断报告").AppendLine(summary)
            .AppendLine().AppendLine("近期分段探测（最多 12 轮）").AppendLine("默认下一跳  "+Stats(rounds.Select(r=>r.gateway)))
            .AppendLine("公网 A · 阿里公共 DNS  "+Stats(rounds.Select(r=>r.first))).AppendLine("公网 B · DNSPod 公共 DNS  "+Stats(rounds.Select(r=>r.second)))
            .AppendLine(rounds.Any(r=>r.up>=0)?"网卡错误增量 "+rounds.Sum(r=>r.errors)+"，丢弃增量 "+rounds.Sum(r=>r.drops):"网卡计数器等待采样或不可用。")
            .AppendLine().AppendLine("近期时间线（最近约 15 分钟）");
        foreach(var row in history.Reverse())text.AppendLine(row.Value);
        text.AppendLine().AppendLine("公网结果来自 ICMP 回显。进程速率按 Windows 网络事件估算，包含各接口及本机通信；采样窗口之间的短暂占用可能漏记。");
        RunReports.Write(Path.Combine(root,ReportName),text.ToString());
        lastWrite=n.at;lastDiagnosis=diagnosis;
    }
    void Loop(){
        do{
            try{Update(Sample(),Hardware.LastTraffic);}
            catch(Exception e){
                recent.Clear();previousPath=null;lastDiagnosis=null;summary="网络诊断暂不可用："+e.Message;
                try{RunReports.Write(Path.Combine(root,ReportName),"WhereError · 网络诊断报告\r\n"+RunReports.Stamp(DateTime.UtcNow)+"  "+summary);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
            try{stutters.Observe(DateTime.UtcNow,recent.ToArray(),Hardware.LastTraffic);}
            catch(IOException e){summary+=" 卡顿报告写入失败。"+e.Message;}catch(UnauthorizedAccessException e){summary+=" 卡顿报告访问受限。"+e.Message;}
        }while(!Recorder.Shutdown.WaitOne(5000));
    }
}
