using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Dashboard {
    internal Form SceneWindow(string root,RecentProblems index,ProblemFact anchor,bool live){
        var window=new Form{Text="共同现场 · WhereError",Size=new Size(920,650),MinimumSize=new Size(760,530),
            Font=Font,Icon=Icon,Padding=new Padding(18),AutoScaleMode=AutoScaleMode.Dpi,AutoScaleDimensions=new SizeF(96,96),
            StartPosition=FormStartPosition.CenterParent,ForeColor=Theme.TextPrimary,BackColor=Theme.CanvasBg};
        var header=new Label{Dock=DockStyle.Top,Height=64,Text=anchor.kind+"   "+anchor.app+"   "+anchor.timeBasis+" "+anchor.At.ToString("yyyy-MM-dd HH:mm:ss")+
            "\r\n发现于 "+new DateTime(anchor.found,DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")+"   ·   前后 90 秒内的本地记录，时间相近不能证明因果。",AutoEllipsis=true};
        var rows=new ListBox{Name="sceneRows",Dock=DockStyle.Fill,IntegralHeight=false,HorizontalScrollbar=true,BorderStyle=BorderStyle.None,
            BackColor=Theme.Surface,ForeColor=Theme.TextPrimary,AccessibleName="现场时间线"};
        var detail=OutputBox();detail.Name="sceneDetail";detail.BackColor=Theme.Surface;detail.ForeColor=Theme.TextPrimary;
        var status=new Label{Dock=DockStyle.Bottom,Height=44,Text="正在核对同期记录…",ForeColor=Theme.TextMuted,AutoEllipsis=true};
        var sheet=Grid(1);sheet.AutoSize=false;sheet.RowCount=3;sheet.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        sheet.RowStyles.Add(new RowStyle(SizeType.Percent,55));sheet.RowStyles.Add(new RowStyle(SizeType.AutoSize));sheet.RowStyles.Add(new RowStyle(SizeType.Percent,45));
        var bar=Toolbar();
        var detached=new CheckBox{AutoSize=true,Text="查看已拆开的记录",Margin=new Padding(8,8,4,4)};
        var model=new IncidentScene(index,anchor);
        ProblemFact[] visible=new ProblemFact[0];
        Action render=null;
        var change=Command("拆开关联",()=>{
            if(rows.SelectedIndex<0)return;
            index.ToggleLink(anchor,visible[rows.SelectedIndex]);render();
        });
        change.Name="toggleLink";detached.Name="showDetached";
        bar.Controls.AddRange(new Control[]{change,detached});bar.Enabled=false;
        rows.SelectedIndexChanged+=(o,e)=>{
            int i=rows.SelectedIndex;
            if(i<0)return;
            var f=visible[i];
            detail.Text=f.source+"\r\n"+f.gap+(f.original==null || f.original==f.source?"":"\r\n\r\n"+f.original);
        };
        render=()=>{
            var all=model.Rows();
            visible=all.Where(f=>index.Detached(anchor,f)==detached.Checked).ToArray();
            rows.BeginUpdate();rows.Items.Clear();
            foreach(var f in visible)rows.Items.Add(model.Label(f));
            rows.EndUpdate();
            change.Text=detached.Checked?"恢复关联":"拆开关联";change.Enabled=visible.Length>0;
            if(visible.Length>0)rows.SelectedIndex=0;
            else detail.Text=detached.Checked?"没有已拆开的关联。":"当前范围没有可展示的同期记录。缺少日志不代表没有发生故障。";
            status.Text="当前显示 "+visible.Length+" 条，已拆开 "+all.Count(f=>index.Detached(anchor,f))+" 条。拆开只影响这两条记录的关联。"+model.note;
        };
        detached.CheckedChanged+=(o,e)=>render();
        sheet.Controls.Add(rows,0,0);sheet.Controls.Add(bar,0,1);sheet.Controls.Add(detail,0,2);
        window.Controls.Add(sheet);window.Controls.Add(status);window.Controls.Add(header);
        window.Shown+=async (o,e)=>{
            try{
                await Task.Run(()=>model.Load(root,live));
                if(window.IsDisposed)return;
                bar.Enabled=true;render();
            }catch(Exception error){if(!window.IsDisposed)status.Text="现场读取未完成。"+error.Message;}
        };
        return window;
    }
}
