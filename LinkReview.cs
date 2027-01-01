using System;
using System.IO;
using System.Net.NetworkInformation;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Linq;
using System.Text;
using Microsoft.Win32;

internal static class LinkReview {
    [DllImport("wlanapi.dll")] static extern int WlanOpenHandle(int version,IntPtr reserved,out int negotiated,out IntPtr client);
    [DllImport("wlanapi.dll")] static extern int WlanCloseHandle(IntPtr client,IntPtr reserved);
    [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr p);
    [DllImport("wlanapi.dll")] static extern int WlanQueryInterface(IntPtr client,ref Guid id,int opcode,IntPtr reserved,out int size,out IntPtr data,IntPtr kind);
    internal static string Signal(){
        try{
            int version;IntPtr client;
            if(WlanOpenHandle(2,IntPtr.Zero,out version,out client)!=0)return "无线接口不可用。";
            try{
                var result=new List<string>();
                foreach(var adapter in NetworkInterface.GetAllNetworkInterfaces().Where(a=>a.OperationalStatus==OperationalStatus.Up && a.NetworkInterfaceType==NetworkInterfaceType.Wireless80211)){
                    Guid id;int size;IntPtr data;
                    if(!Guid.TryParse(adapter.Id,out id) || WlanQueryInterface(client,ref id,7,IntPtr.Zero,out size,out data,IntPtr.Zero)!=0){
                        result.Add("当前无线连接的信号读数不可用，可能受权限限制。");continue;
                    }
                    try{
                        // WLAN_CONNECTION_ATTRIBUTES + WLAN_ASSOCIATION_ATTRIBUTES.wlanSignalQuality.
                        // Read only the quality score. No SSID, BSSID or profile is copied.
                        if(size>=580 && Marshal.ReadInt32(data,0)==1){
                            int q=Marshal.ReadInt32(data,576);
                            if(q>=0 && q<=100)result.Add("当前 Wi-Fi 信号质量   "+q+"%   ·   单次快照，不能还原此前信号。");
                        }
                    }finally{WlanFreeMemory(data);}
                }
                return result.Count==0?"未检测到可读取的活动 Wi-Fi 连接。":string.Join("\r\n",result);
            }finally{WlanCloseHandle(client,IntPtr.Zero);}
        }catch(Exception){return "未取得信号质量。";}
    }
    internal static string Event(Fact e){
        if(e.provider=="Microsoft-Windows-DNS-Client" && e.id==1014)return "DNS 解析超时，核对解析器可用性与网络连接。";
        if(e.provider=="Microsoft-Windows-WLAN-AutoConfig"){
            if(e.id==8003)return "无线连接断开，可能是正常切换。";
            if(e.id==8001)return "已建立无线连接。";
            if(e.id==8002)return "无线连接尝试失败。";
        }
        if(e.provider=="Microsoft-Windows-NDIS" && e.id==10400)return "网卡开始重置，核对网卡驱动与电源管理。";
        if(e.provider=="RasClient" && e.id==20226)return "远程访问连接断开，核对 VPN 或拨号切换。";
        return "";
    }
    internal static string Report(string root,DateTime now){
        var b=new StringBuilder("最近链路   /   本机 → 网关 → 公网").AppendLine();
        string text=Health.Load(root,NetworkMonitor.ReportName);
        var rows=text.Split('\n').Where(s=>s.Contains("  网关 ") && s.Contains(" / 公网 A ")).ToArray();
        if(rows.Length>0){
            var stamp=SymptomReport.Time(rows[0]).ToUniversalTime();
            b.AppendLine("最近记录　"+rows[0].Trim());
            if(stamp>now || now-stamp>TimeSpan.FromMinutes(2))b.AppendLine("数据已过期，不能说明当前网络。");
            b.AppendLine(NetworkScene.Explain(rows[0]));
            b.AppendLine("记录中双目标波动 "+rows.Count(x=>x.Contains("双目标波动"))+" 轮，单目标未应答 "+rows.Count(x=>x.Contains("单一公网目标未应答"))+" 轮。");
        }else b.AppendLine("缺少网关和公网探测记录。");
        try{
            using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings")){
                if(key!=null)b.AppendLine("当前用户手动代理　"+(Convert.ToString(key.GetValue("ProxyEnable"))=="1"?"开启":"未开启")+"   ·   不代表应用实际使用的代理。");
            }
        }catch(Exception){b.AppendLine("当前代理状态不可读。");}
        var events=new List<Fact>();
        Action<string,string> read=(channel,q)=>{
            try{events.AddRange(Analysis.Events(now.AddHours(-24),now,q,64,channel));}
            catch(Exception){b.AppendLine(channel+" 日志不可用。");}
        };
        read("System","(Provider[@Name='Microsoft-Windows-DNS-Client'] and EventID=1014) or (Provider[@Name='Microsoft-Windows-NDIS'] and EventID=10400)");
        read("Microsoft-Windows-WLAN-AutoConfig/Operational","EventID=8001 or EventID=8002 or EventID=8003");
        read("Application","Provider[@Name='RasClient'] and EventID=20226");
        b.AppendLine().AppendLine("近 24 小时   /   DNS、Wi-Fi、网卡与远程访问");
        foreach(var e in events.OrderByDescending(x=>x.time).Take(32)){
            string hint=Event(e);
            if(hint=="")continue;
            b.AppendLine(RunReports.Stamp(e.time)+"   "+hint);
            var near=rows.FirstOrDefault(x=>Math.Abs((SymptomReport.Time(x).ToUniversalTime()-e.time).TotalSeconds)<=10);
            if(near!=null)b.AppendLine("同期探测　"+NetworkScene.Explain(near));
        }
        if(!events.Any(e=>Event(e)!=""))b.AppendLine("已读取的日志中未见匹配记录。");
        return b.AppendLine().Append("网关正常、双目标异常时再排查路由器出口和上游。只有特定应用异常时，需另行核对其代理与服务端。未额外发起网络探测。").ToString();
    }
}
