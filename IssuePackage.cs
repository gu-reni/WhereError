using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

// No free text in the interchange format. Both sides render the same bounded numeric record.
internal sealed class IssuePackage {
    internal const string FileName="issue.we3";
    internal const int Limit=128*1024;
    internal static readonly string[] Kinds={"其他问题","软件闪退","软件无响应","启动失败","游戏卡顿","网络波动","蓝屏","整机异常中断",
        DesktopPressure.Loaded,DesktopPressure.Tight,DesktopPressure.Paging,DesktopPressure.Disk,"资源耗尽","设备驱动异常","硬件错误记录","存储设备异常","显卡驱动恢复","设备启动失败","更新失败","服务意外退出","桌面帧间隔",ResourceGrowth.Kind};
    internal static readonly string[] States={"数据不足","仍有复发","仍有复发（确认后自动重开）","暂未复现","用户确认解决"};
    static readonly string[] Events={"故障","记录变更","确认解决","首次观察版本","系统更新","驱动观察","游戏调整"};
    internal int category,kind,state,pivot,successful;
    internal bool strong,gaps;
    internal long[] seconds=new long[2];
    internal int[] launches=new int[2];
    internal readonly List<Tuple<long,int>> timeline=new List<Tuple<long,int>>();
    internal Dictionary<string,byte[]> Files(){
        using(var buffer=new MemoryStream())
        using(var w=new BinaryWriter(buffer)){
            w.Write(0x31494557);w.Write(category);w.Write(kind);w.Write(state);w.Write(pivot);
            w.Write(strong);w.Write(gaps);w.Write(successful);
            for(int i=0;i<2;i++){w.Write(seconds[i]);w.Write(launches[i]);}
            w.Write(timeline.Count);
            foreach(var e in timeline){w.Write(e.Item1);w.Write((byte)e.Item2);}
            var bytes=buffer.ToArray();
            Read(bytes);
            return new Dictionary<string,byte[]>{{FileName,bytes}};
        }
    }
    static void Require(bool valid){
        if(!valid)throw new InvalidDataException("匿名问题包内容不完整、格式不支持或超出限制。");
    }
    internal static IssuePackage Read(byte[] data){
        Require(data.Length>=54 && data.Length<=Limit);
        using(var r=new BinaryReader(new MemoryStream(data,false))){
            Require(r.ReadInt32()==0x31494557);
            var p=new IssuePackage{category=r.ReadInt32(),kind=r.ReadInt32(),state=r.ReadInt32(),pivot=r.ReadInt32()};
            Require(p.category>=1 && p.category<ProblemCard.Categories.Length && p.kind>=0 && p.kind<Kinds.Length &&
                p.state>=0 && p.state<States.Length && p.pivot>=0 && p.pivot<Events.Length);
            Require(data[20]<=1 && data[21]<=1);
            p.strong=r.ReadBoolean();p.gaps=r.ReadBoolean();p.successful=r.ReadInt32();
            Require(p.successful>=0 && p.successful<=128);
            for(int i=0;i<2;i++){
                p.seconds[i]=r.ReadInt64();p.launches[i]=r.ReadInt32();
                Require(p.seconds[i]>=0 && p.seconds[i]<=1000000 && p.launches[i]>=0 && p.launches[i]<=p.seconds[i]);
            }
            int n=r.ReadInt32();
            Require(n>0 && n<=11000 && data.Length==54+9*n);
            long last=long.MinValue;
            for(int i=0;i<n;i++){
                long t=r.ReadInt64();int k=r.ReadByte();
                Require(t>=last && t>=-315537897600L && t<=315537897600L && k<Events.Length);
                last=t;p.timeline.Add(Tuple.Create(t,k));
            }
            Require(p.timeline.Any(e=>e.Item2==0) && p.timeline.Any(e=>e.Item1==0 && e.Item2==p.pivot));
            bool recurrence=p.strong && p.pivot!=0 && p.timeline.Any(e=>e.Item2==0 && e.Item1>0);
            int expected=recurrence?(p.pivot==2?2:1):p.pivot==2?4:
                p.pivot!=0 && (p.successful>0 || (p.launches[1]>0 && p.seconds[1]>=30))?3:0;
            Require(p.state==expected);
            return p;
        }
    }
    internal string Render(){
        var b=new StringBuilder();
        var faults=timeline.Where(x=>x.Item2==0).ToArray();
        b.AppendLine("问题 01　"+ProblemCard.Categories[category]+" · "+Kinds[kind]+"　"+faults.Length+" 次");
        b.AppendLine("证据　"+(strong?"同一身份和故障签名":"单条记录，无法判断同类复发"));
        b.AppendLine("复测　"+States[state]);
        if(pivot!=0){
            b.AppendLine("对照点　"+Events[pivot]+"（0 秒）");
            b.AppendLine("故障　之前 "+faults.Count(x=>x.Item1<0)+" 次　同刻 "+faults.Count(x=>x.Item1==0)+" 次　之后 "+faults.Count(x=>x.Item1>0)+" 次");
            for(int i=0;i<2;i++)
                b.AppendLine((i==0?"之前":"之后")+"　"+(seconds[i]==0?"无有效前台样本":"前台 "+seconds[i]+" 秒，观察到启动 "+launches[i]+" 次"));
            if(successful>0)b.AppendLine("此后同设备启动成功 "+successful+" 次");
        }else b.AppendLine("未选变更，以首次故障为 0 秒。");
        if(gaps)b.AppendLine("存在证据缺口或未加载的记录。");
        b.AppendLine("仅含所选问题的已加载记录。前台采样有间隔，不能推算故障率。时间相近不能证明原因。");
        b.AppendLine().AppendLine("相对时间线 · 秒");
        foreach(var e in timeline)b.AppendLine((e.Item1>0?"+":"")+e.Item1+"　"+Events[e.Item2]);
        return b.ToString();
    }
}
internal sealed partial class Followup {
    static int Code(Change c){
        return c==null?0:c.manual?(c.resolved?2:1):c.version!=null?3:
            c.label.StartsWith("Windows 更新")?4:c.label.StartsWith("驱动观察")?5:6;
    }
    internal Dictionary<string,byte[]> Export(Change pivot){
        var group=related.Where(f=>f.version==target.version).ToArray();
        if(group.Length==0)throw new InvalidDataException("请先刷新问题记录。");
        long zero=pivot==null?group.Min(f=>f.occurred):pivot.utc.Ticks;
        var p=new IssuePackage{category=ProblemCard.Category(target),strong=specific,pivot=Code(pivot),
            kind=target.kind.EndsWith(" 启动失败")?17:Math.Max(0,Array.IndexOf(IssuePackage.Kinds,target.kind)),
            state=Array.IndexOf(IssuePackage.States,State(pivot)),gaps=group.Any(f=>!string.IsNullOrEmpty(f.gap)) || incomplete};
        if(pivot!=null){
            p.successful=starts.Count(t=>t>pivot.utc);
            for(int i=0;i<2;i++){
                var rows=usage.Where(r=>r.version==target.version && (i==0?r.to<=zero:r.from>=zero)).ToArray();
                p.seconds[i]=rows.Sum(r=>r.to-r.from)/TimeSpan.TicksPerSecond;
                p.launches[i]=rows.Where(r=>i==0?r.born<zero:r.born>=zero).Select(r=>r.born).Distinct().Count();
            }
        }
        // Round away from zero so a later fault never becomes simultaneous with a mark.
        Func<long,long> delta=t=>Math.Sign(t-zero)*((Math.Abs(t-zero)+TimeSpan.TicksPerSecond-1)/TimeSpan.TicksPerSecond);
        p.timeline.AddRange(group.Select(f=>Tuple.Create(delta(f.occurred),0)));
        p.timeline.AddRange(items.Where(c=>c.manual || c==pivot).Select(c=>Tuple.Create(delta(c.utc.Ticks),Code(c))));
        p.timeline.Sort((x,y)=>x.Item1.CompareTo(y.Item1));
        return p.Files();
    }
}
