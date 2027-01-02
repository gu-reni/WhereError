using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

internal sealed class Recap {
    internal const string Cpu="CPU load %",Memory="Memory commit %",Dpc="CPU DPC %",Isr="CPU ISR %";
    internal readonly List<Sample> points=new List<Sample>();
    internal readonly List<string> notes=new List<string>();
    internal readonly ProblemFact target;
    internal string dump,episode;
    internal readonly List<FrameScene> scenes=new List<FrameScene>();
    internal Recap(ProblemFact f){target=f;}
    internal void Load(string root,bool live){
        if(target.timeBasis=="仅发现时间"){
            notes.Add("仅有发现时间，无法确定故障前后的采样范围。");return;
        }
        var at=new DateTime(target.occurred,DateTimeKind.Utc);
        if(at.Year<2000 || at.Year>9998){notes.Add("记录时间无效。");return;}
        try{
            var session=SymptomReport.Session(root,at);
            if(session!=null)StutterReports.ReadWindow(at.AddMinutes(-5),at.AddSeconds(60),session,points,scenes);
            points.RemoveAll(s=>s.metrics==null);
            points.Sort((a,b)=>a.utc.CompareTo(b.utc));
            if(points.Count>720){points.RemoveRange(0,points.Count-720);notes.Add("仅展示最近 720 个样本。");}
            if(target.kind=="游戏卡顿" || target.kind=="网络波动" || target.kind=="桌面帧间隔")episode=target.ReadOriginal();
        }catch(Exception){notes.Add("采样记录读取不完整。");}
        if(target.kind=="蓝屏")notes.Add(SystemReview.Stop(target.errorCode));
        if(live){
            notes.AddRange(SystemReview.Read(at));
            if(target.kind=="蓝屏"){
                dump=SystemReview.Mini(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Minidump"),at);
                notes.Add(dump==null?"未找到可读的同期小转储。":"发现时间相近的小转储，可在本机按需解析。时间匹配不能确认同一次故障。");
            }
        }
    }
    internal static double? Value(Sample s,string key){
        double n;
        if(s.metrics==null || !s.metrics.TryGetValue(key,out n) || !(n>=0 && n<=100))return null;
        return n;
    }
    internal string Peak(string key,int side=0){
        var values=points.Where(s=>side==0 || (side<0?s.utc<=target.occurred:s.utc>target.occurred)).Select(s=>Value(s,key));
        var v=values.Max();
        return v.HasValue?v.Value.ToString("0.##",CultureInfo.InvariantCulture)+"%":"—";
    }
    internal string Compare(string key){
        return Peak(key,-1)+"  →  "+Peak(key,1);
    }
    internal string Summary(){
        return "中断占用峰值   DPC "+Peak(Dpc)+"    ISR "+Peak(Isr)+"\r\n"+
            (Peak(Dpc)=="—" && Peak(Isr)=="—"?"缺少中断计数，可开启一次手动深度诊断后复测。":"中断计数为全机采样均值，不能将延迟直接归给同期出现的驱动。")+
            "\r\n\r\n"+string.Join("\r\n\r\n",notes);
    }
    internal void Plot(Graphics g,Rectangle area,Color grid,Color cpu,Color memory,Color marker,bool zoom=false){
        if(area.Width<2 || area.Height<2)return;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var pen=new Pen(grid)){
            for(int i=0;i<=4;i++)g.DrawLine(pen,area.X,area.Y+i*area.Height/4,area.Right,area.Y+i*area.Height/4);
        }
        using(var pen=new Pen(marker,1.5f){DashStyle=DashStyle.Dash}){
            int x=area.X+(zoom?area.Width/2:area.Width*5/6);g.DrawLine(pen,x,area.Y,x,area.Bottom);
        }
        foreach(var key in new[]{Cpu,Memory})using(var pen=new Pen(key==Cpu?cpu:memory,2.4f))using(var brush=new SolidBrush(pen.Color)){
            Sample last=null;PointF prev=new PointF();
            foreach(var s in points){
                var v=Value(s,key);
                if(!v.HasValue){last=null;continue;}
                if(zoom && Math.Abs(s.utc-target.occurred)>60*TimeSpan.TicksPerSecond)continue;
                var pt=new PointF(area.Left+area.Width*((zoom ? .5f:5f/6)+(float)(s.utc-target.occurred)/((zoom?120:360)*TimeSpan.TicksPerSecond)),area.Bottom-area.Height*(float)v/100);
                if(last!=null && s.utc-last.utc<=8*TimeSpan.TicksPerSecond)g.DrawLine(pen,prev,pt);
                g.FillEllipse(brush,pt.X-2,pt.Y-2,4,4);
                last=s;prev=pt;
            }
        }
    }
    // Public exports contain only allowlisted categories, relative times and numerical percentages.
    internal string Category {
        get{switch(target.kind){
            case "软件闪退":case "软件无响应":case "蓝屏":case "启动失败":case "游戏卡顿":case "显卡驱动恢复":case "网络波动":return target.kind;
            default:return "系统与应用问题";
        }}
    }
    internal string Advice {
        get{
            if(Category=="游戏卡顿")return "对照相同场景下的帧间隔、资源压力和后台活动。";
            if(Category=="蓝屏" || Category=="显卡驱动恢复")return "核对系统事件、驱动变更与转储记录。";
            if(Category=="网络波动")return "分别检查网关、外网和目标服务的连通性。";
            return "对照近期变更，每次只改变一个条件并记录复测结果。";
        }
    }
    internal Bitmap Image(){
        var b=new Bitmap(1120,730);
        using(var g=Graphics.FromImage(b))using(var font=UiTheme.Type(20))using(var bold=UiTheme.Type(36,true))
        using(var ink=new SolidBrush(Color.FromArgb(24,44,62)))using(var teal=new SolidBrush(Color.Teal)){
            g.Clear(Color.White);
            g.DrawString("WhereError     /     匿名复盘",font,teal,48,40);
            g.DrawString(Category+"    ·    "+EvidenceGrade.For(target),bold,ink,46,90);
            g.DrawString("故障前 5 分钟至后 1 分钟   /   峰值对照   /   缺失项显示为横线",font,ink,48,155);
            g.DrawString("CPU    "+Compare(Cpu),font,teal,48,211);
            g.DrawString("内存提交率    "+Compare(Memory),font,Brushes.RoyalBlue,525,211);
            Plot(g,new Rectangle(55,275,1000,195),Color.Gainsboro,Color.Teal,Color.RoyalBlue,Color.DarkOrange);
            g.DrawString("提前 5 分钟",font,ink,47,484);g.DrawString("故障点",font,ink,849,484);g.DrawString("之后 60 秒",font,ink,945,484);
            g.DrawString("DPC  "+Peak(Dpc)+"     ISR  "+Peak(Isr)+"       ·       "+points.Count+" 个样本",font,ink,48,550);
            g.DrawString(Advice,font,ink,48,605);
            g.DrawString("等级针对记录中的现象。同期发生不等于存在因果关系。",font,teal,48,654);
        }
        return b;
    }
    internal string Html(){
        using(var image=Image())using(var stream=new MemoryStream()){
            image.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
            var html=new StringBuilder("<!doctype html><html lang='zh-CN'><meta charset='utf-8'><meta name='viewport' content='width=device-width'><meta http-equiv='Content-Security-Policy' content=\"default-src 'none'; img-src data:; style-src 'unsafe-inline'\"><title>WhereError · 匿名复盘</title><style>body{background:#edf3f8;color:#183044;max-width:960px;margin:4% auto;font:16px/2 system-ui}img,details{width:100%;border-radius:18px;background:white}details{margin-top:16px;text-align:center;padding:16px 0}summary{cursor:pointer;color:teal}table{margin:auto;width:90%;font-variant-numeric:tabular-nums}tbody tr:hover{background:#d6f6ed}summary{font-weight:600}td{padding:5px}details{box-sizing:border-box}tr.event{background:#ffefd2;color:#633b13}@media(prefers-color-scheme:dark){body{background:#101d2d;color:#deedf8}details{background:#192c41}summary{color:#76ead8}tbody tr:hover{background:#255257;color:white}}@media(prefers-reduced-motion:no-preference){details[open] table{animation:rise .18s ease-out}@keyframes rise{from{opacity:.3;transform:translateY(6px)}}}td{border-top:1px solid #e3ebef}</style><img alt='匿名复盘图' src='data:image/png;base64,");
            html.Append(Convert.ToBase64String(stream.ToArray())).Append("'><details><summary>查看相对时间与逐次采样</summary><table><tr><th>秒</th><th>CPU</th><th>内存提交率</th><th>DPC</th><th>ISR</th><th>GPU 峰值通道</th></tr>");
            foreach(var s in points){
                html.Append(Math.Abs(s.utc-target.occurred)<=TimeSpan.TicksPerSecond?"<tr class=event><td>":"<tr><td>").Append(((s.utc-target.occurred)/(double)TimeSpan.TicksPerSecond).ToString("0.0",CultureInfo.InvariantCulture)).Append("</td>");
                foreach(string key in new[]{Cpu,Memory,Dpc,Isr})html.Append("<td>").Append(Value(s,key).HasValue?Value(s,key).Value.ToString("0.##",CultureInfo.InvariantCulture)+"%":"—").Append("</td>");
                var gpu=EvidenceReview.Gpu(s);
                html.Append("<td>").Append(gpu.HasValue?gpu.Value.ToString("0.##",CultureInfo.InvariantCulture)+"%":"—").Append("</td></tr>");
            }
            return html.Append("</table></details></html>").ToString();
        }
    }
}
