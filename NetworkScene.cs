using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

// Reuse the monitor's already validated route and baseline. Never infer a path from an adapter display name.
internal static class NetworkScene {
    internal static string Tag(NetRound[] rounds,ProbeBurst spike,TrafficWindow traffic,bool changed){
        var n=rounds.Last();
        if(changed || !n.comparable || !n.hasRoute)return "　对照中断";
        if(n.reset!=null)return "　接口重置线索";
        if(n.errors>0 || n.drops>0)return "　接口错误或丢弃增量";
        if(spike!=null){
            string finding=ReportBrief.Network(rounds,traffic,spike);
            return "　双目标波动　"+ReportBrief.NetworkType(ref finding);
        }
        if(rounds.Length<2)return "";
        var p=rounds[rounds.Length-2];
        if(!p.comparable || p.path!=n.path || n.at<=p.at || (n.at-p.at).TotalSeconds>20)return "";
        if((n.first==-1 && p.first==-1 && n.second>=0 && p.second>=0) ||
            (n.second==-1 && p.second==-1 && n.first>=0 && p.first>=0))return "　单一公网目标未应答";
        return "";
    }
    internal static string Explain(string text){
        if(text.Contains("对照中断") || text.Contains("路由或采样窗口变化"))return "路由发生变化或采样中断，不能跨段比较。";
        if(text.Contains("接口重置线索") || text.Contains("接口错误或丢弃增量") || text.Contains("本机网卡"))
            return "本机接口或相连链路有异常线索，不能仅凭计数判断网卡损坏。";
        if(text.Contains("单一公网目标未应答"))return "只有一个探测目标连续未应答，不能据此认定整机断网。";
        if(text.Contains("双目标波动")){
            if(text.Contains("带宽争用"))return "同期流量较大，仅说明可能存在争用。";
            if(text.Contains("本机到路由器"))return "网关与两个公网目标均恶化，先对照本地链路。";
            if(text.Contains("路由器出口"))return "网关仍能快速应答，两个公网目标同步恶化。无法细分出口与上游。";
            return "两个公网目标均恶化，网关或接口证据不足。";
        }
        if(Regex.IsMatch(text,@"网关 \d+ ms / 公网 A \d+ ms / B \d+ ms"))
            return "三个探测点有应答，不代表延迟正常。若仅一个应用异常，请对照另一应用访问同一服务的表现。";
        return "部分目标未应答或无读数，可能受 ICMP 限制。";
    }
    internal static string Archive(string text){
        var lines=text.Split('\n').Select(s=>s.TrimEnd()).ToArray();
        string finding=lines.FirstOrDefault(s=>s.StartsWith("本次判断　"));
        if(finding==null)return "";
        finding=finding.Substring("本次判断　".Length);
        string type=ReportBrief.NetworkType(ref finding);
        string evidence=string.Join("\r\n",lines.Where(s=>s.StartsWith("网络对照　") || s.StartsWith("异常轮次　") ||
            s.StartsWith("进程流量覆盖　")).Take(16));
        return type+"\r\n"+finding+"\r\n"+evidence+"\r\n公共探测不能验证单个应用或服务端。";
    }
}
