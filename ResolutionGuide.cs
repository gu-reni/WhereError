using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

// The wizard uses the same incident filter, observation windows and user marks as Followup.
// Only the fallback suggestion is separate: skipping advice is never evidence of a repair.
internal sealed partial class Followup {
    internal string[] GuideValues(Change attempt){
        var same=related.Where(f=>f.version==target.version).ToArray();
        if(attempt==null)return new[]{same.Length+" 次","待记录","待复测"};
        long cut=attempt.utc.Ticks;
        var rows=usage.Where(r=>r.version==target.version && r.from>=cut);
        string exposure=starts.Count>0 ? starts.Count(t=>t>attempt.utc)+" 次设备启动":
            rounds!=null ? rounds.Count(r=>r.at.Ticks-r.ms*TimeSpan.TicksPerMillisecond>=cut)+" 个同名窗口":
            rows.Any() ? (rows.Sum(r=>r.to-r.from)/(double)TimeSpan.TicksPerSecond).ToString("0.#")+" 秒前台":"无有效观测";
        return new[]{same.Count(f=>f.occurred<cut)+" 次",specific?same.Count(f=>f.occurred>cut)+" 次":"无法匹配",exposure};
    }
    internal bool GuideIncomplete {get{return incomplete;}}
}

internal sealed class ResolutionGuide {
    const string Tried="向导尝试 · ",Closed="向导确认解决";
    readonly ProblemFact target;
    readonly Followup model;
    readonly string key,choices,history;
    readonly bool strong;
    internal bool alternate {get;private set;}
    internal readonly string state;
    internal readonly Followup.Change latest,attempt;
    internal readonly string[] values;
    internal ResolutionGuide(string root,string folder,RecentProblems data,ProblemFact target,bool system){
        this.target=target;
        strong=Followup.Specific(data,target);
        key=Followup.Key(target,strong);
        history=Path.Combine(folder,"followup.tsv");
        choices=Path.Combine(folder,"guide-choices.tsv");
        model=new Followup(data,target,folder);
        model.Load(root,system);
        var marks=model.items.Where(m=>m.manual).OrderByDescending(m=>m.utc).ToArray();
        latest=marks.FirstOrDefault();
        attempt=marks.FirstOrDefault(m=>!m.resolved);
        state=model.State(latest);
        values=model.GuideValues(attempt);
        alternate=(latest==null || !latest.resolved || Reopened) && File.Exists(choices) && File.ReadLines(choices).Take(512).Contains(Choice);
    }
    internal bool Reopened {get{return state.StartsWith("仍有复发",StringComparison.Ordinal);}}
    internal int Stage {get{return latest==null || Reopened || alternate ? 0 : latest.resolved ? 2 : 1;}}
    internal bool Changing {get{return latest!=null && !latest.resolved && !Reopened;}}
    internal string Title {get{
        if(Stage==2)return "已按你的确认归档";
        if(Reopened)return latest.resolved?"确认后又出现同类问题":"复测中再次出现同类问题";
        if(Stage==0)return alternate?"换一个验证方法":"先验证一项";
        if(state=="暂未复现" && !model.GuideIncomplete)return "现有样本中暂未复现";
        return "复测数据不足";
    }}
    internal string Advice {get{
        if(Stage==2)return strong?"若记录到同一版本、同一签名的故障，向导会重新打开此问题。":"本次只标记所选记录。身份信息不足，无法自动识别复发。";
        if(Stage==1){
            if(target.kind=="游戏卡顿")return "在相同画质、地图与采样模式下复测。请在对照明细中核对前后各至少 10 个有效窗口。";
            if(!strong)return "请按出现问题时的操作复测并自行确认。缺少可靠身份或签名，程序无法自动判断复发。";
            if(model.GuideIncomplete)return "部分记录未加载。请在最近问题中加载更早记录，核对同一场景是否再次出现故障。";
            if(state=="暂未复现")return "目前的样本还不能证明故障已经解决。请在原场景中复测，确认问题不再出现后再标记。";
            if(!string.IsNullOrEmpty(target.version))return "保存工作后重新打开同版本软件，在原场景中复测。需观察到新启动及至少 30 秒有效前台使用。";
            return "请核对原场景中的运行结果。缺少有效观测时，请根据实际复测结果自行确认。";
        }
        if(!alternate || (latest!=null && latest.label.StartsWith(Tried,StringComparison.Ordinal) && latest.label!=Tried+target.Next))return target.Next;
        switch(target.kind){
            case "软件闪退":case "软件无响应":return "核对软件版本及最近更改过的一项设置。记录原值，再用默认设置重复相同操作。";
            case "游戏卡顿":return "保持画质和地图不变，暂停自己的后台下载，再重复同一路线。";
            case "网络波动":return "使用同一网络对照另一个应用，观察两者是否同时受影响。";
            case "启动失败":return "记录系统显示的完整错误代码，对照软件发布方给出的系统要求。保留原有安全设置。";
            case ResourceGrowth.Kind:return "等当前任务完成，再比较同一进程的内存、句柄或线程是否继续增加。";
            default:return "从共同现场核对故障前后的系统变化。下一次只改变一个可还原的条件，再比较相同场景。";
        }
    }}
    internal string Details {get{return model.View(attempt??latest);}}
    internal string Note {get{
        string coverage=strong?"只统计已加载的同版本同签名故障。":"仅跟踪当前记录，无法自动判断复发。";
        if(model.GuideIncomplete)coverage+=" 部分记录未加载。";
        if(attempt==null)return coverage;
        return "对照起点　"+RunReports.Stamp(attempt.utc)+"　"+coverage;
    }}
    string Choice {get{return key+"\t"+(latest==null?0:latest.utc.Ticks);}}
    internal void Skip(){
        if(Stage==2)throw new InvalidOperationException("当前已确认解决。");
        var lines=File.Exists(choices)?File.ReadLines(choices).Where(s=>!s.StartsWith(key+"\t",StringComparison.Ordinal)).Take(511).ToList():new List<string>();
        if(!alternate)lines.Insert(0,Choice);
        Directory.CreateDirectory(Path.GetDirectoryName(choices));
        RunReports.Write(choices,string.Join("\r\n",lines));
        alternate=!alternate;
    }
    internal bool CanUndo {get{
        return latest!=null && (latest.label==Closed || latest.label.StartsWith(Tried,StringComparison.Ordinal));
    }}
    void CheckLatest(){
        var current=Tracking.History(history).FirstOrDefault(m=>m.name==key);
        if((latest==null)!=(current==null) || current!=null && (current.time.Ticks!=latest.utc.Ticks || current.action!=latest.label ||
            current.status!=(latest.resolved?"closed":"open")))throw new InvalidOperationException("已有更新的记录，请刷新后重试。");
    }
    internal void Record(DateTime utc){
        CheckLatest();
        if(Stage==2 || (latest!=null && utc<=latest.utc))throw new InvalidOperationException("该步骤已完成，或本机时间发生变化。请核对记录。");
        bool done=Stage==1;
        model.Record(utc,done?Closed:Tried+Advice,done);
    }
    internal void Undo(){
        if(!CanUndo)throw new InvalidOperationException("只能撤销向导写入的最后一条记录。");
        CheckLatest();
        string match=string.Join("\t",key,latest.utc.Ticks,latest.label,latest.resolved?"closed":"open");
        var lines=File.ReadAllLines(history).ToList();
        if(lines.Count(x=>x==match)!=1)throw new InvalidOperationException("记录已变化，请刷新后核对。");
        lines.Remove(match);
        RunReports.Write(history,string.Join("\r\n",lines));
    }
}

internal sealed class GuideSteps : UiGraphic {
    internal int stage;
    internal UiTheme palette;
    static readonly string[] titles={"记录尝试","复测对照","确认结果"};
    protected override void Draw(Graphics g,UiTheme unused){
        var t=palette;
        g.Clear(t.CanvasBg);
        int w=Width/3,d=Px(26),y=(Height-d)/2;
        using(var number=UiTheme.Type(13,true,true))
        using(var caption=UiTheme.Type(14,true)){
            for(int i=0;i<3;i++){
                int x=i*w+(w-Px(100))/2;
                var disk=new Rectangle(x,y,d,d);
                UiPaint.Box(g,disk,d,i<=stage?t.AccentTeal:t.Surface,i<=stage?t.AccentTeal:t.BorderStrong);
                UiPaint.Caption(g,(i+1).ToString(),number,disk,i<=stage?(t.Dark?t.BrandInk:t.OnPrimary):t.TextMuted);
                UiPaint.Caption(g,titles[i],caption,new Rectangle(x+d+Px(9),0,Px(72),Height),i==stage?t.AccentTeal:i<stage?t.TextPrimary:t.TextMuted,true);
                if(i!=2)UiPaint.Box(g,new Rectangle(x+Px(113),Height/2,w-Px(126),Px(2)),2,i<stage?t.AccentTeal:t.BorderStrong);
            }
        }
    }
}

internal sealed partial class Dashboard {
    internal Form GuideWindow(string root,string folder,RecentProblems data,ProblemFact target,bool system){
        var t=Theme;
        var dialog=new Form{Name="resolutionGuide",Text="解决向导 · WhereError",Icon=Icon,Font=Font,BackColor=t.CanvasBg,ForeColor=t.TextPrimary,
            AutoScaleDimensions=new SizeF(96,96),AutoScaleMode=AutoScaleMode.Dpi,Padding=new Padding(24),StartPosition=FormStartPosition.CenterParent,
            MinimumSize=new Size(720,555),Size=new Size(810,610)};
        Func<string,float,bool,Color,Label> label=(text,size,bold,color)=>{
            var type=UiTheme.Type(size,bold);
            var l=new Label{Text=text,Font=type,UseMnemonic=false,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,
                ForeColor=color,Dock=DockStyle.Fill,Margin=Padding.Empty};
            l.Disposed+=(o,e)=>type.Dispose();
            return l;
        };
        var title=label(target.kind+"    ·    "+target.app+(string.IsNullOrEmpty(target.version)?"":"    v"+target.version),20,true,t.TextPrimary);
        title.Dock=DockStyle.Top;title.Height=37;
        var rail=new GuideSteps{Height=66,Dock=DockStyle.Top,palette=t};
        var card=new RoundedPanel{Dock=DockStyle.Fill,Padding=new Padding(22,16,22,16),BackColor=t.Surface,Edge=t.Border};
        var focus=label("正在核对本机记录…",19,true,t.TextPrimary);focus.Name="guideHeading";focus.Dock=DockStyle.Top;focus.Height=37;
        var advice=label("",15,false,t.TextSecondary);advice.Name="guideAdvice";
        var context=label("",13,false,t.TextMuted);context.Name="guideContext";context.Dock=DockStyle.Bottom;context.Height=32;
        card.Controls.Add(advice);card.Controls.Add(focus);card.Controls.Add(context);
        var value=new Label[3];var captions=new Label[3];var panels=new Control[3];
        for(int i=0;i<3;i++){
            panels[i]=new RoundedPanel{BackColor=t.Surface,Edge=t.Border,Padding=new Padding(17,10,17,10)};
            captions[i]=label("",13,false,t.TextMuted);captions[i].Dock=DockStyle.Top;captions[i].Height=26;
            value[i]=label("—",18,true,t.TextPrimary);
            panels[i].Controls.Add(value[i]);panels[i].Controls.Add(captions[i]);
        }
        var stats=EqualCards(panels);stats.Dock=DockStyle.Bottom;stats.Height=108;stats.Padding=new Padding(0,12,0,0);
        var note=label("",12.5f,false,t.TextMuted);note.Name="guideNote";note.Dock=DockStyle.Bottom;note.Height=42;
        var actions=Toolbar();actions.Dock=DockStyle.Bottom;actions.Padding=new Padding(0,4,0,0);
        actions.Enabled=false;
        dialog.Controls.Add(card);dialog.Controls.Add(stats);dialog.Controls.Add(note);dialog.Controls.Add(actions);
        dialog.Controls.Add(rail);dialog.Controls.Add(title);

        ResolutionGuide model=null;
        Action render=null;
        Func<bool,Task> load=async refresh=>{
            actions.Enabled=false;
            try{
                var index=data;
                model=await Task.Run(()=>{
                    if(refresh && system){
                        index=new RecentProblems(folder);
                        index.Load(root,Math.Max(64,Math.Min(10000,data.facts.Count)),false);
                        index.HealthEvents(DateTime.UtcNow);
                        new DesktopHistory(root,Recorder.Boot()).Include(index);
                    }
                    return new ResolutionGuide(root,folder,index,target,system);
                });
                if(!dialog.IsDisposed){data=index;render();}
            }catch(Exception ex){
                if(dialog.IsDisposed)return;
                focus.Text="暂时无法读取向导";advice.Text=ex.Message;context.Text="请关闭向导后重新打开。";
            }
        };
        var main=Command("已操作，开始复测",async ()=>{
            if(model.Stage==2){dialog.Close();return;}
            if(model.Stage==1 && MessageBox.Show(dialog,"你已在原场景中复测，并确认问题已经解决吗？\n这会保存你的判断，仍可撤销。","确认解决",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            try{model.Record(DateTime.UtcNow);await load(false);}
            catch(Exception ex){if(!dialog.IsDisposed)MessageBox.Show(dialog,ex.Message,"未能保存");}
        },true);
        main.Name="guideRecord";
        var skip=Command("跳过此建议",()=>{model.Skip();render();});skip.Name="guideSkip";
        var reload=Command("刷新对照",async ()=>await load(true));reload.Name="guideRefresh";
        var details=Command("对照明细",()=>{
            using(var view=new Form{Text="复测对照 · WhereError",Icon=Icon,Font=Font,Size=new Size(770,500),MinimumSize=new Size(550,350),
                BackColor=t.Surface,Padding=new Padding(20),StartPosition=FormStartPosition.CenterParent}){
                var box=OutputBox();box.BackColor=t.Surface;box.ForeColor=t.TextPrimary;box.Text=model.Details;
                view.Controls.Add(box);view.ShowDialog(dialog);
            }
        });
        var undo=Command("撤销记录",async ()=>{
            if(MessageBox.Show(dialog,"只撤销最近一次向导标记，保留原始故障记录。继续吗？","撤销记录",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            try{model.Undo();await load(false);}
            catch(Exception ex){if(!dialog.IsDisposed)MessageBox.Show(dialog,ex.Message,"未能撤销");}
        });
        undo.Name="guideUndo";
        actions.Controls.AddRange(new Control[]{main,skip,reload,details,undo});
        render=()=>{
            rail.stage=model.Stage;rail.AccessibleName="解决向导，第 "+(model.Stage+1)+" 步，共 3 步";rail.Invalidate();
            focus.Text=model.Title;focus.ForeColor=model.Reopened?t.Warn:model.Stage==2?t.Ok:t.TextPrimary;
            advice.Text=model.Advice;
            card.Stripe=model.Reopened?t.Warn:t.AccentTeal;card.Invalidate();
            context.Text=model.latest==null?"这里只保存你的操作记录。不会修改系统设置或关闭程序。":
                RunReports.Stamp(model.latest.utc)+"    "+model.latest.label;
            note.Text=model.Note;
            captions[0].Text=model.attempt==null?"已加载故障":"尝试前的故障";
            captions[1].Text="尝试后的故障";captions[2].Text="尝试后的观测";
            for(int i=0;i<3;i++)value[i].Text=model.values[i];
            main.Text=model.Stage==2?"完成":model.Stage==1?"我已确认解决":"已操作，开始复测";
            skip.Visible=model.Stage!=2;
            skip.Text=model.Changing?(model.alternate?"返回复测":"换个方法"):(model.alternate?"恢复首个建议":"跳过此建议");
            undo.Visible=model.CanUndo;actions.Enabled=true;
        };
        dialog.Shown+=async (o,e)=>await load(false);
        return dialog;
    }
}
