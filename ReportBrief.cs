using System;
using System.Linq;
using System.Text.RegularExpressions;

internal static class ReportBrief {
    const string Software="软件侧（已观测到应用长帧，根因未定）";
    const string Process="进程原因（疑似带宽争用）";
    const string Local="本机原因（网卡或接口异常线索）";
    const string Gateway="本机到路由器（疑似局域网链路异常）";
    const string Upstream="路由器出口或运营商线路（无法细分）";
    const string Unknown="原因未定";
    static readonly string[] NetworkTypes={Local,Process,Gateway,Upstream,Unknown};
    // Decode explicit types on new records and known evidence signatures on older records.
    internal static string NetworkType(ref string finding){
        foreach(string type in NetworkTypes){
            if(!finding.StartsWith(type+"｜",StringComparison.Ordinal))continue;
            finding=finding.Substring(type.Length+1);return type;
        }
        if(finding.StartsWith("本机网卡") || finding.StartsWith("网卡重置"))return Local;
        if(finding.StartsWith("疑似软件带宽争用") || finding.StartsWith("可能有软件争用带宽"))return Process;
        if(finding.StartsWith("本地链路"))return Gateway;
        if(finding.StartsWith("网络波动发生在公网方向") || finding.StartsWith("网络波动集中在公网方向") || finding.StartsWith("公网方向疑似异常"))return Upstream;
        return Unknown;
    }
    internal static string Network(NetRound[] rounds,TrafficWindow traffic){
        return Network(rounds,traffic,ProbeBurst.Find(rounds));
    }
    internal static string Network(NetRound[] rounds,TrafficWindow traffic,ProbeBurst spike){
        var last=rounds.Skip(Math.Max(0,rounds.Length-2)).ToArray();
        if(last.Length<2 || last[0].path!=last[1].path || last.Any(x=>!x.comparable))return Unknown+"｜归因未定。有效的同路由对照样本不足。";
        if(spike==null && (!last.All(ProbeBurst.Absolute) || !rounds.Any(r=>r.first>=0 || r.second>=0)))
            return Unknown+"｜缺少两个公网目标同步恶化的证据。";
        var reset=last.Select(x=>x.reset).LastOrDefault(x=>x!=null);
        if(reset!=null)return Local+"｜本机网卡曾重置，属于本地连接异常线索。"+reset+" 重置与本次卡顿的因果关系尚未证实。";
        long errors=last.Sum(x=>x.errors),drops=last.Sum(x=>x.drops);
        var process=NetworkMonitor.CompetingProcess(traffic,rounds,spike);
        if(errors>0 || drops>0)return Local+"｜本机网卡收发异常。波动期间错误计数增加 "+errors+"，丢弃计数增加 "+drops+"。证据定位到本机接口或相连链路。"+
            (process==null?"":" 同期 "+process.name+" 也占用了较多带宽。");
        string link=spike!=null && last.All(spike.GatewayRise)?"到网关的延迟也同步升高。":"";
        if(process!=null)return Process+"｜疑似软件带宽争用："+process.name+"。公网波动时，该进程与活动网卡同方向出现较大流量，上行 "+
            (process.up*8/1000000).ToString("0.##")+" Mbps，下行 "+(process.down*8/1000000).ToString("0.##")+" Mbps。"+link+"流量重叠支持这一判断，尚不能证实该进程占满线路。可暂停该进程的传输，观察两个公网目标的延迟是否一起回落。";
        if(spike!=null && last.All(spike.GatewayRise))
            return Gateway+"｜本地链路延迟升高。网关从 "+spike.gateway+" ms 升至 "+last.Last().gateway+" ms，公网也同时变慢。无法区分无线干扰、网线或路由器负载。";
        if(last.All(x=>x.gateway>=0 && x.gateway<60 && (spike==null || !spike.GatewayRise(x))))
            return Upstream+"｜网络波动发生在公网方向。两个公网目标同时恶化，同期网关仍快速应答。范围落在路由器外网出口或上游线路，现有证据无法区分两者。";
        return Unknown+"｜已确认公网探测波动，具体环节未定。网关对照不足以区分本机到网关的连接与外网线路。";
    }
    static string Historical(string saved,string probe){
        if(saved.StartsWith("优先排查路由器外网出口"))return "网络波动集中在公网方向。当时连续两轮网关应答稳定，两个公网目标同时恶化；路由器出口和上游线路仍无法细分。";
        if(saved.StartsWith("优先排查电脑到路由器"))return "本地链路疑似出现延迟。历史记录显示网关和公网同时变慢，无法仅凭该记录认定具体设备。";
        if(saved.StartsWith("可能有软件争用带宽"))return saved.Split(new[]{"可暂停"},StringSplitOptions.None)[0];
        if(saved.StartsWith("本机网卡或本地链路有异常线索。"))return "本机网卡或本地链路出现异常线索。"+saved.Substring("本机网卡或本地链路有异常线索。".Length).Split(new[]{"优先检查","请对照","请先检查"},StringSplitOptions.None)[0].Trim();
        if(saved.Length>0)return saved;
        if(probe==null)return "";
        var gw=Regex.Match(probe,@"网关 (\d+) ms");
        return gw.Success && int.Parse(gw.Groups[1].Value)<60?"公网方向疑似异常。历史报告记录到网关快速应答、公网目标同时波动。只有单轮网关摘要，具体原因未定。":"已确认公网探测波动。历史报告缺少足够的网关和进程对照，具体原因未定。";
    }
    internal static string Read(string text,bool live){
        string category;return Read(text,live,out category);
    }
    internal static string Read(string text,bool live,out string category){
        category="";
        if(!live && text.Contains(RunReports.Divider))text=RunReports.Sections(text)[0];
        if(!live && text.Contains(GameArchive.Legacy)){
            category="本次归因　原因未定";
            return category+"\r\n\r\n本次只保留摘要。旧版没有保存这次卡顿的独立现场，无法判断诱因。\r\n\r\n现场证据\r\n"+GameArchive.Key(text);
        }
        var types=new System.Collections.Generic.List<string>();
        var lines=text.Split('\n').Select(l=>l.Trim()).Where(l=>l.Length>0).ToArray();
        if(live)return "当前网络判断\r\n\r\n"+string.Join("\r\n\r\n",lines.Skip(1).TakeWhile(l=>!l.StartsWith("近期进程流量") && !l.StartsWith("近期分段探测")).Take(4));
        var conclusions=new System.Collections.Generic.List<string>();
        var evidence=new System.Collections.Generic.List<string>();
        string memory=null;
        foreach(var line in lines){
            if(line.StartsWith(PagingEvidence.Prefix)){
                string finding=line.Substring(PagingEvidence.Prefix.Length);
                string label=PagingEvidence.Labels.FirstOrDefault(l=>finding.StartsWith(l+"｜",StringComparison.Ordinal));
                if(label!=null){
                    memory=label;
                    if(label==PagingEvidence.Pressure || label==PagingEvidence.Storage || label==PagingEvidence.Low)
                        conclusions.Insert(0,finding.Replace("｜","。"));
                    else evidence.Insert(0,finding.Replace("｜","。"));
                }
            }
            if(line.StartsWith("内存现场　") || line.StartsWith("分页现场　") || line.StartsWith("内存对照　") ||
               line.StartsWith("后台内存　") || line.StartsWith("游戏内存　"))evidence.Add(line);
            if(line.StartsWith("进程流量覆盖　") || line.StartsWith("网络对照　"))evidence.Insert(0,line);
            if(line.Contains("网络探测波动　两个公网目标"))evidence.Add(line);
            if(line.StartsWith("本次判断　")){
                string finding=Historical(line.Substring("本次判断　".Length),null);
                types.Add(NetworkType(ref finding));conclusions.Add(finding);
            }
            int start=line.IndexOf("应用帧提交波动　",StringComparison.Ordinal);
            if(start>=0 && (start==0 || Regex.IsMatch(line.Substring(0,start),@"^\d{4}-.+\s$"))){
                string detail=line.Substring(start+"应用帧提交波动　".Length);
                string process=detail.Split(new[]{"（PID "},StringSplitOptions.None)[0];
                if(detail.Contains(ProcessTraffic.Short)){
                    types.Add(ProcessTraffic.Short);
                    conclusions.Add("前台帧提交出现一次明显停顿，前后帧稳定。无法仅凭这次停顿判断诱因。");
                    evidence.Add(detail);continue;
                }
                types.Add(Software);
                conclusions.Add("本机应用出现长帧"+(process==detail?"":"："+process)+(detail.Contains("前台画面冻结")?"。前台渲染在连续提交帧后停顿，随后恢复。":"。同一交换链反复出现长帧。")+"具体诱因尚未确定。");
                evidence.Add(detail);
            }
        }
        if(!lines.Any(l=>l.StartsWith("本次判断　"))){
            var network=evidence.FirstOrDefault(l=>l.Contains("网络探测波动"));
            if(network!=null){
                string finding=Historical("",network);
                types.Insert(0,NetworkType(ref finding));conclusions.Insert(0,finding);
            }
        }
        if(memory==PagingEvidence.Pressure || memory==PagingEvidence.Storage){
            types.Remove(Software);types.Insert(0,memory);
        }
        if(conclusions.Count==0)conclusions.Add("原因未定。报告没有保存足以归因的触发证据。");
        category="本次归因　"+(types.Count==0?Unknown:string.Join(" ＋ ",types.Distinct()));
        var compare=lines.LastOrDefault(l=>l.StartsWith("进程对照　"));
        if(memory!=null && compare!=null)evidence.Add(compare);
        return category+"\r\n\r\n"+(compare==null || memory!=null?"":compare+"\r\n\r\n")+string.Join("\r\n\r\n",conclusions.Distinct())+
            (evidence.Count==0?"":"\r\n\r\n现场证据\r\n\r\n"+string.Join("\r\n",evidence.Distinct().Take(memory==null?3:10)))+"\r\n\r\n厂商服务端　未验证，本次记录没有游戏服务器端遥测。";
    }
}
