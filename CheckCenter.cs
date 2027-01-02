using System;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Collections.Generic;

internal sealed class CheckCenter {
    internal readonly string[] pages=new string[5];
    internal ProblemFact[] events;
    internal ProblemFact follow;
    internal static bool Machine(ProblemFact f){
        return new[]{"蓝屏","整机异常中断","显卡驱动恢复","硬件错误记录","资源耗尽","存储设备异常"}.Contains(f.kind);
    }
    internal static string[] Alerts(ProblemFact[] facts,IEnumerable<string> devices,DateTime now){
        var items=RiskReview.Trends(facts,now).ToList();
        foreach(var g in facts.Where(f=>f.occurred>now.AddDays(-3).Ticks && f.occurred<=now.Ticks &&
            f.timeBasis!="仅发现时间" && (Machine(f) || f.kind==ResourceGrowth.Kind)).GroupBy(f=>f.kind)){
            if(items.Any(x=>x.Contains("· "+g.Key+"　")))continue;
            items.Add("关注　近 3 天记录到 "+g.Count()+" 次"+g.Key+"。"+g.OrderByDescending(f=>f.occurred).First().Next);
        }
        items.AddRange(devices);
        return items.Distinct().Take(24).ToArray();
    }
    internal CheckCenter(HistoryInsights model,string health,string[] disk,string memory,DateTime now){
        var facts=model.facts.Where(f=>f.occurred>0 && f.occurred<=now.Ticks).OrderByDescending(f=>f.occurred).ToArray();
        events=facts.Where(Machine).Take(64).ToArray();
        var alerts=Alerts(facts,model.deviceAlerts,now).Concat(disk.Where(RiskReview.Alert))
            .Concat(health.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Where(RiskReview.Alert)).Distinct().ToArray();
        pages[0]="本机检查　"+now.ToLocalTime().ToString("MM-dd HH:mm")+"    /    "+alerts.Length+" 项风险提示    /    "+events.Length+" 条整机线索\r\n"+
            "记录范围　已载入 "+facts.Length+" 条问题，"+model.games.Length+" 场游戏记录。"+model.warning+
            "\r\n"+(alerts.Length>0?"优先核对　"+alerts[0]:"已载入记录未触发趋势阈值，缺失的读数不参与判断。")+"\r\n\r\n"+health;
        pages[1]=(alerts.Length==0?"本次未触发预警。":string.Join("\r\n",alerts))+
            "\r\n\r\n信号来源　对比相邻两个三天窗口。整机异常和持续增长单独提示，硬件按两周同负载读数判断。\r\n"+
            "处理建议　先核对最近变更，保持应用和负载一致，再重新检查。静默期间仍保留本地记录。\r\n"+string.Join("\r\n",disk.Where(s=>!RiskReview.Alert(s)));
        var log=new StringBuilder("蓝屏、黑屏与卡死　显示恢复不代表一定黑屏，事件 41 仅说明上次未正常关机，无法单独证明断电或死机。\r\n");
        if(events.Length==0)log.AppendLine("没有可用的整机异常记录。若系统未能写入日志，仍可能缺少现场。");
        foreach(var e in events){
            var related=facts.Where(f=>f!=e && Math.Abs(f.occurred-e.occurred)<=TimeSpan.TicksPerMinute*2 &&
                (Machine(f) || f.kind=="系统唤醒" || f.kind=="进入睡眠")).Select(f=>f.kind).Distinct().ToArray();
            log.AppendLine().AppendLine(e.At.ToString("MM-dd HH:mm:ss")+"　"+e.kind+"  "+e.errorCode)
               .AppendLine("同类记录　"+events.Count(f=>f.kind==e.kind && f.errorCode==e.errorCode)+" 条    /    前后两分钟 "+(related.Length==0?"无其他关联事件":string.Join("、",related)))
               .AppendLine(e.Next);
        }
        pages[2]=log.ToString();
        var lab=new StringBuilder("后台私有提交　"+memory+"\r\n");
        foreach(var g in model.games.OrderByDescending(x=>x.Last).Take(12)){
            lab.AppendLine().AppendLine(g.name+"　"+g.Last.ToLocalTime().ToString("MM-dd HH:mm")+"    /    "+g.Count+" 个帧间隔")
               .AppendLine("1% Low　"+GamePulse.Low(g.rounds)+" FPS    ·    "+g.rounds.Length+" 个采样窗口")
               .AppendLine(GamePulse.Distribution(g));
        }
        pages[3]=lab.AppendLine("仅覆盖已采样的前台提交。到游戏性能页选择窗口，查看间隔分档、时间位置与系统峰值。").ToString();
        var fixes=new StringBuilder();
        foreach(var mark in model.fixes.OrderByDescending(m=>m.time).Take(20)){
            var related=facts.Where(f=>Followup.Key(f,false)==mark.name ||
                (!string.IsNullOrEmpty(f.signature) && !string.IsNullOrEmpty(f.identity) && Followup.Key(f,true)==mark.name)).ToArray();
            if(follow==null && related.Length>0)follow=related[0];
            int count=related.Count(f=>f.occurred>mark.time.Ticks && f.timeBasis!="仅发现时间");
            fixes.AppendLine(mark.action+"　"+DateTime.SpecifyKind(mark.time,DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm"))
                .AppendLine(related.Length==0?"缺少可配对的问题，请到游戏与修复页核对记录。":related[0].app+" · "+related[0].kind+"    /    "+(count>0?"处理后仍出现 "+count+" 次":"未见同一标识复发，需核对使用覆盖。"));
        }
        pages[4]=(fixes.Length==0?"还没有处理标记。打开最近问题，记录一次处理，再按原来的步骤复测。":fixes.ToString())+
            "\r\n验证方法　一次只改变一项。对照同版本启动次数、实际使用时长或同模式游戏采样，覆盖不足时不判定已修复。";
    }
    internal static CheckCenter Read(string health){
        var m=new HistoryInsights();var root=Recorder.DefaultRoot;m.Load(root,Tracking.Folder,true);
        var cpu=SelfMonitor.Read(root);
        string memory=cpu.complete?(cpu.items.Sum(x=>x.current.privateBytes)/1048576.0).ToString("0.0")+" MiB    /    两个服务与托盘":"后台进程数据不完整";
        return new CheckCenter(m,health,RiskReview.Storage(root),memory,DateTime.UtcNow);
    }
}

internal sealed partial class Dashboard {
    internal Form CheckWindow(CheckCenter preview=null){
        var win=ReviewShell("电脑体检");
        var bar=Toolbar();var bottom=Toolbar();bottom.Dock=DockStyle.Bottom;
        var pane=OutputBox();pane.Name="checkResult";
        var title=new Label{Text="电脑体检    /    只读分析，不会修改系统设置",Height=44,Dock=DockStyle.Top,Font=UiTheme.Type(17,true)};
        var titleFont=title.Font;win.Disposed+=(s,e)=>titleFont.Dispose();
        var tabs=new Button[5];int selected=0;CheckCenter data=preview;
        var pick=Choice("选择整机记录");pick.Width=240;
        var open=Command("查看问题",()=>{
            if(data==null || preview!=null)return;
            if(selected==2 && pick.SelectedIndex>=0 && pick.SelectedIndex<data.events.Length){
                using(var view=RecapWindow(Recorder.DefaultRoot,data.events[pick.SelectedIndex],true))view.ShowDialog(win);
            }else if(selected==3)OpenInsights(1);
            else if(selected==1)OpenInsights(5);
            else using(var view=ProblemWindow(Recorder.DefaultRoot,Tracking.Folder,true,selected==4 && data.follow!=null?data.follow.key:null))view.ShowDialog(win);
        });
        Action<int> show=i=>{
            selected=i;
            for(int j=0;j<5;j++){((FlatActionButton)tabs[j]).Variant=i==j?ActionStyle.Primary:ActionStyle.Secondary;tabs[j].Invalidate();}
            pick.Visible=i==2 && data!=null && data.events.Length>0;
            open.Text=i==3?"游戏性能":i==1?"硬件趋势":i==2 && data!=null && data.events.Length>0?"复盘现场":"查看问题";
            pane.Text=data==null?"正在核对本机记录…":data.pages[i];pane.Select(0,0);
        };
        foreach(string caption in new[]{"检查总览","智能预警","蓝屏与卡死","性能实验室","修复验证"}){
            int i=bar.Controls.Count;tabs[i]=Command(caption,()=>show(i));bar.Controls.Add(tabs[i]);
        }
        Action load=async ()=>{
            bottom.Enabled=bar.Enabled=false;data=null;show(selected);
            try{
                string health=preview==null?CheckHealth():"";
                data=preview??await Task.Run(()=>CheckCenter.Read(health));
                if(win.IsDisposed)return;
                pick.Items.Clear();foreach(var f in data.events)pick.Items.Add(f.At.ToString("MM-dd HH:mm")+"   "+f.kind);
                if(pick.Items.Count>0)pick.SelectedIndex=0;
                show(selected);
            }catch(Exception e){if(!win.IsDisposed)pane.Text="检查未完成　"+e.Message;}
            finally{if(!win.IsDisposed)bar.Enabled=bottom.Enabled=true;}
        };
        var mute=Command("静默七天",()=>{});
        Action captionMute=()=>mute.Text=RiskReview.Muted(Tracking.Folder)?"恢复提醒":"静默七天";
        captionMute();mute.Click+=(s,e)=>{if(preview==null)try{RiskReview.Toggle(Tracking.Folder);captionMute();RiskCaption();}
            catch(Exception){pane.Text="提醒设置未保存，请检查本地文件访问权限。";}};
        bottom.Controls.AddRange(new Control[]{pick,open,mute,Command("重新检查",load,true)});
        if(preview==null)bar.Controls.Add(Command("应用档案与复测",()=>OpenClinic()));
        win.Controls.AddRange(new Control[]{pane,bottom,bar,title});
        win.Shown+=(s,e)=>load();return win;
    }
}
