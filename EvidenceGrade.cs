using System;
using System.Drawing;

internal static class EvidenceGrade {
    internal const string Fact="已确认",Strong="高度相关",Possible="可能相关",Missing="数据不足";
    // Grade only the displayed claim. An event can be confirmed even when the cause is unknown.
    internal static string For(ProblemFact f){
        if(f==null || f.occurred<=0 || string.IsNullOrWhiteSpace(f.source) || f.timeBasis=="仅发现时间")return Missing;
        if(f.kind=="桌面帧间隔" || f.timeBasis=="估计中断" || f.timeBasis=="末次采样")return Possible;
        if(f.kind=="软件闪退" || f.kind=="软件无响应" || f.kind=="启动失败" || f.kind=="蓝屏" ||
           f.kind==ResourceGrowth.Kind || f.kind==DesktopPressure.Loaded || f.kind==DesktopPressure.Disk ||
           f.kind==DesktopPressure.Tight || f.kind==DesktopPressure.Paging ||
           (f.app=="Windows" && !string.IsNullOrEmpty(f.links) && f.source.Contains("记录号")))return Fact;
        return Possible;
    }
    internal static string Association(int hits,int samples,int controls,int controlHits,int minimum){
        if(samples<minimum || controls<10 || hits<0 || hits>samples || controlHits<0 || controlHits>controls)return Missing;
        double rate=(double)hits/samples,difference=rate-(double)controlHits/controls;
        if(hits>=5 && rate>=.7 && difference>=.4-1e-12)return Strong;
        return hits>=2 && rate>=.5 && difference>=.25-1e-12?Possible:Missing;
    }
    internal static Color Ink(UiTheme theme,string level){
        return level==Fact?theme.AccentTeal:level==Strong?theme.AccentBlue:level==Possible?theme.Warn:theme.TextMuted;
    }
    internal static string Explain(string level){
        switch(level){
            case Fact:return "记录能确认这一现象，根因仍须单独核对。";
            case Strong:return "至少 5 次命中，占比 ≥70%，比对照高至少 40 个百分点。仍需复测。";
            case Possible:return "先核对时间与条件，不能仅凭同期出现确定原因。";
            default:return "缺少可靠时间、直接记录或足量的可比窗口。";
        }
    }
}
