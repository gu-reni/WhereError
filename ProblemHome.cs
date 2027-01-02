using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

internal sealed class ProblemCard {
    internal string key,time,title,note,badge;
    internal static readonly string[] Categories={"全部问题","软件","系统","性能","设备","网络","游戏"};
    internal static int Category(ProblemFact f){
        switch(f.kind){
            case "游戏卡顿":return 6;
            case "网络波动":return 5;
            case "软件闪退":case "软件无响应":case "启动失败":return 1;
            case ResourceGrowth.Kind:case DesktopPressure.Loaded:case DesktopPressure.Tight:case DesktopPressure.Paging:case DesktopPressure.Disk:case "资源耗尽":case "桌面帧间隔":return 3;
            case "设备驱动异常":case "硬件错误记录":case "存储设备异常":case "显卡驱动恢复":return 4;
            default:return f.kind.EndsWith(" 启动失败")?4:2;
        }
    }
    internal static ProblemCard[] Build(RecentProblems data,string folder,int category){
        var marks=Tracking.History(Path.Combine(folder,"followup.tsv"));
        long week=DateTime.UtcNow.AddDays(-7).Ticks;
        var groups=data.Groups(false).Where(g=>category==0?g[0].kind!="桌面帧间隔":Category(g[0])==category).ToArray();
        // Preserve the latest item, then surface recent repeats ahead of isolated events.
        return groups.Take(1).Concat(groups.Skip(1).OrderByDescending(g=>g.Length>1 && g[1].occurred>=week)).Take(8).Select(group=>{
            var f=group[0];
            bool strong=Followup.Specific(data,f);
            string id=Followup.Key(f,strong);
            var m=marks.FirstOrDefault(x=>x.name==id);
            string status=m==null?"":strong && f.occurred>m.time.Ticks?(m.status=="closed"?"确认后复发":"变更后复发"):
                m.status=="closed"?"用户确认解决":"待复测";
            return new ProblemCard{key=f.key,time=f.At.ToString("yyyy-MM-dd HH:mm:ss"),badge=Categories[Category(f)],
                title=group.Length+" 次 · "+(status==""?"":status+" · ")+f.kind+" · "+f.app+(f.version==""?"":" v"+f.version),
                note=EvidenceGrade.For(f)+"　"+(group.Length>1?"近 7 天 "+group.Count(x=>x.occurred>=week)+" 次　":"")+"先试　"+f.Next};
        }).ToArray();
    }
}
internal sealed partial class Dashboard {
    System.Windows.Forms.ComboBox homeScope;
    DateTime homeDue;
    bool homeLoading;
    internal void BindHome(ProblemCard[] cards){
        SetRowCount(cards.Length);
        historyCount.Text=cards.Length==0?"":"近期 "+cards.Length+" 组";
        for(int i=0;i<cards.Length;i++){
            var c=cards[i];var row=rows[i];
            row.Bind(c.time,c.title,c.note,null);row.Kind=c.badge;row.Tag=c.key;
        }
    }
    async void RefreshHome(bool force){
        if(force)homeDue=DateTime.MinValue;
        if(homeLoading || !Visible || !Enabled || currentPage!=0 || DateTime.UtcNow<homeDue)return;
        homeLoading=true;homeDue=DateTime.UtcNow.AddMinutes(1);
        int category=homeScope.SelectedIndex;
        try{
            string[] trends=null,storage=null;int[][] totals=null;
            var cards=await Task.Run(()=>{
                var data=new RecentProblems(Tracking.Folder);
                data.Load(Recorder.DefaultRoot,64,false);
                data.HealthEvents(DateTime.UtcNow);
                new DesktopHistory(Recorder.DefaultRoot,Recorder.Boot()).Include(data);
                trends=CheckCenter.Alerts(data.facts.Where(f=>data.Choice(f)!="hide")
                    .GroupBy(f=>string.IsNullOrEmpty(f.incident)?f.key:f.incident).Select(g=>g.First()).ToArray(),new string[0],DateTime.UtcNow);
                storage=RiskReview.Storage(Recorder.DefaultRoot);
                totals=WeekStrip.Counts(data.Groups(false).SelectMany(g=>g).ToArray(),DateTime.Today);
                return ProblemCard.Build(data,Tracking.Folder,category);
            });
            if(!IsDisposed && Visible && homeScope.SelectedIndex==category){
                historyEmpty.Text="当前范围暂无问题，查看全部历史可核对原始报告。";
                for(int i=0;i<week.Length;i++)week[i].Set(totals[i]);
                trendLines=trends;riskLines=storage;RiskCaption();BindHome(cards);
            }else homeDue=DateTime.MinValue;
        }catch(Exception){if(!IsDisposed){historyEmpty.Text="暂时无法读取问题，请打开最近问题重试。";BindHome(new ProblemCard[0]);}}
        finally{
            homeLoading=false;
            if(!IsDisposed && homeDue==DateTime.MinValue)RefreshHome(false);
        }
    }
    void OpenHomeProblem(string key){
        using(var dialog=ProblemWindow(Recorder.DefaultRoot,Tracking.Folder,true,key))dialog.ShowDialog(this);
        RefreshHome(true);
    }
}
