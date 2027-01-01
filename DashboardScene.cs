using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Dashboard {
    internal static string RelativeTime(ProblemFact anchor,ProblemFact f){
        if(f==anchor)return anchor.timeBasis=="仅发现时间"?"发现时间":"本次问题";
        long ms=(f.occurred-anchor.occurred)/TimeSpan.TicksPerMillisecond;
        return ms==0?"同一时刻":(ms<0?"提前 ":"之后 ")+(Math.Abs(ms)/1000.0).ToString("0.###")+" 秒";
    }
    internal Form SceneWindow(string root,RecentProblems index,ProblemFact anchor,bool live){
        var t=Theme;
        var window=new Form{Text="故障时间线 · WhereError",Size=new Size(990,650),MinimumSize=new Size(780,520),
            Font=Font,Icon=Icon,Padding=new Padding(20),AutoScaleMode=AutoScaleMode.Dpi,AutoScaleDimensions=new SizeF(96,96),
            StartPosition=FormStartPosition.CenterParent,ForeColor=t.TextPrimary,BackColor=t.CanvasBg};
        var title=UiTheme.Type(20,true);var bold=UiTheme.Type(14,true);var small=UiTheme.Type(12);
        var digits=UiTheme.Type(13,true,true);
        window.Disposed+=(s,e)=>{title.Dispose();bold.Dispose();small.Dispose();digits.Dispose();};
        var header=new Label{Dock=DockStyle.Top,Height=35,Text=anchor.app+"   /   "+anchor.kind,Font=title,AutoEllipsis=true,UseMnemonic=false};
        var subtitle=new Label{Dock=DockStyle.Top,Height=38,ForeColor=t.TextMuted,AutoEllipsis=true,
            Text=anchor.At.ToString("yyyy-MM-dd HH:mm:ss")+"   ·   "+(anchor.timeBasis=="仅发现时间"?"仅知道发现时间，无法还原中断前现场。":"前后 90 秒   /   选择事件查看证据，同期出现不代表因果。")};
        var sheet=Grid(2);sheet.AutoSize=false;sheet.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        sheet.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,47));sheet.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,53));
        var rows=new ListBox{Name="sceneRows",DrawMode=DrawMode.OwnerDrawFixed,Dock=DockStyle.Fill,IntegralHeight=false,BorderStyle=BorderStyle.None,
            BackColor=t.Surface,ForeColor=t.TextPrimary,AccessibleName="现场时间线",ItemHeight=UiTheme.Px(this,70)};
        var left=new RoundedPanel{Dock=DockStyle.Fill,Margin=new Padding(0,0,7,0),BackColor=t.Surface,Edge=t.Border,Padding=new Padding(9)};
        var right=new RoundedPanel{Dock=DockStyle.Fill,Margin=new Padding(7,0,0,0),BackColor=t.Surface,Edge=t.Border,Padding=new Padding(20)};
        var detail=OutputBox();detail.Name="sceneDetail";detail.BackColor=t.Surface;detail.ForeColor=t.TextSecondary;
        var grade=new Label{Dock=DockStyle.Top,Height=32,Font=bold,AutoEllipsis=true,Name="sceneGrade"};
        var what=new Label{Dock=DockStyle.Top,Height=39,Font=title,AutoEllipsis=true,UseMnemonic=false};
        var when=new Label{Dock=DockStyle.Top,Height=53,ForeColor=t.TextMuted,AutoEllipsis=true,UseMnemonic=false};
        var status=new Label{Dock=DockStyle.Bottom,Height=45,TextAlign=ContentAlignment.MiddleLeft,Text="正在核对同期记录…",ForeColor=t.TextMuted,AutoEllipsis=true};
        var bar=Toolbar();bar.Dock=DockStyle.Bottom;bar.Padding=new Padding(0,10,0,0);
        var detached=new CheckBox{AutoSize=true,Text="查看已拆开",Margin=new Padding(6,8,0,4),Name="showDetached"};
        var model=new IncidentScene(index,anchor);
        ProblemFact[] visible=new ProblemFact[0];
        Action render=null;
        var change=Command("拆开关联",()=>{
            int i=rows.SelectedIndex;
            if(i<0 || i>=visible.Length || visible[i]==anchor)return;
            index.ToggleLink(anchor,visible[i]);render();
        });
        change.Name="toggleLink";
        bar.Controls.AddRange(new Control[]{change,detached});bar.Enabled=false;
        rows.DrawItem+=(s,e)=>{
            if(e.Index<0 || e.Index>=visible.Length)return;
            var f=visible[e.Index];var g=e.Graphics;var r=e.Bounds;UiPaint.Begin(g);
            Func<int,int> px=n=>UiTheme.Px(rows,n);
            bool active=(e.State&DrawItemState.Selected)!=0;
            var ink=f==anchor?t.AccentTeal:t.TextSecondary;
            using(var brush=new SolidBrush(t.Surface))g.FillRectangle(brush,r);
            if(active)UiPaint.Box(g,Rectangle.Inflate(r,-1,-1),8,UiTheme.Over(t.AccentTealSoft,t.Surface));
            int x=r.Left+px(101),cy=r.Top+r.Height/2;
            using(var pen=new Pen(t.BorderStrong,px(2)))g.DrawLine(pen,x,e.Index==0?cy:r.Top,x,e.Index==visible.Length-1?cy:r.Bottom);
            int rad=px(f==anchor?6:4);
            using(var brush=new SolidBrush(f==anchor?t.AccentTeal:t.TextMuted))g.FillEllipse(brush,x-rad,cy-rad,rad*2,rad*2);
            UiPaint.Caption(g,f.At.ToString("HH:mm:ss"),digits,new Rectangle(r.Left+px(9),cy-px(20),px(85),px(20)),ink,true);
            UiPaint.Caption(g,"."+f.At.ToString("fff"),small,new Rectangle(r.Left+px(9),cy,px(85),px(19)),t.TextMuted,true);
            var label=new Rectangle(x+px(16),cy-px(23),Math.Max(1,r.Right-x-px(24)),px(23));
            UiPaint.Caption(g,f.kind,bold,label,ink,true);
            label.Y=cy;
            UiPaint.Caption(g,model.Relation(f)+"  ·  "+f.app,small,label,t.TextMuted,true);
            if((e.State&DrawItemState.Focus)!=0)e.DrawFocusRectangle();
        };
        rows.SelectedIndexChanged+=(o,e)=>{
            int i=rows.SelectedIndex;
            if(i<0 || i>=visible.Length)return;
            var f=visible[i];var level=EvidenceGrade.For(f);
            change.Enabled=f!=anchor;
            grade.Text=level+"   /   "+model.Relation(f);grade.ForeColor=EvidenceGrade.Ink(t,level);
            what.Text=f.kind+"   ·   "+f.app;
            when.Text=f.At.ToString("yyyy-MM-dd HH:mm:ss.fff")+"   ·   "+RelativeTime(anchor,f)+"\r\n"+EvidenceGrade.Explain(level);
            detail.Text="记录依据\r\n"+f.source+"\r\n\r\n"+(string.IsNullOrEmpty(f.gap)?"":f.gap+"\r\n\r\n")+
                (string.IsNullOrEmpty(f.original) || f.original==f.source?"":f.original);
            detail.Select(0,0);
        };
        render=()=>{
            var all=model.Rows();
            var filtered=all.Where(f=>index.Detached(anchor,f)==detached.Checked);
            visible=(detached.Checked?filtered:filtered.Concat(new[]{anchor})).OrderBy(f=>f.occurred).ToArray();
            rows.BeginUpdate();rows.Items.Clear();
            foreach(var f in visible)rows.Items.Add(model.Label(f));
            rows.EndUpdate();
            change.Text=detached.Checked?"恢复关联":"拆开关联";change.Enabled=false;
            if(visible.Length>0){
                int center=Math.Max(0,Array.IndexOf(visible,anchor));
                rows.SelectedIndex=center;
                rows.TopIndex=Math.Max(0,center-rows.ClientSize.Height/(2*rows.ItemHeight));
            }else{grade.Text=what.Text=when.Text="";detail.Text="没有已拆开的关联。";}
            status.Text="同期记录 "+all.Count(f=>!index.Detached(anchor,f))+" 条    ·    已拆开 "+all.Count(f=>index.Detached(anchor,f))+
                " 条    ·    拆开只影响两条记录的关联。"+model.note;
        };
        detached.CheckedChanged+=(o,e)=>render();
        left.Controls.Add(rows);right.Controls.AddRange(new Control[]{detail,bar,when,what,grade});
        sheet.Controls.Add(left,0,0);sheet.Controls.Add(right,1,0);
        window.Controls.AddRange(new Control[]{sheet,status,subtitle,header});
        window.Shown+=async (o,e)=>{
            try{
                await Task.Run(()=>model.Load(root,live));
                if(window.IsDisposed)return;
                bar.Enabled=true;render();
            }catch(Exception error){if(!window.IsDisposed)status.Text="现场读取未完成。"+error.Message;}
        };
        FadeIn(window);return window;
    }
}
