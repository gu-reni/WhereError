using System;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;

internal abstract class RecordList : ListBox {
    int hover=-1;
    protected int Px(int n){return UiTheme.Px(this,n);}
    protected abstract int RowHeight {get;}
    protected RecordList(){
        BorderStyle=BorderStyle.None;Dock=DockStyle.Fill;IntegralHeight=false;
        DrawMode=DrawMode.OwnerDrawFixed;
    }
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);ItemHeight=Px(RowHeight);}
    void Hover(int index){
        if(hover==index)return;
        if(hover>=0 && hover<Items.Count)Invalidate(GetItemRectangle(hover));
        hover=index;if(index>=0 && index<Items.Count)Invalidate(GetItemRectangle(index));
    }
    protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);Hover(IndexFromPoint(e.Location));}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);Hover(-1);}
    protected override void OnDrawItem(DrawItemEventArgs e){
        if(e.Index<0 || e.Index>=Items.Count)return;
        var t=UiPaint.Palette(this);var g=e.Graphics;UiPaint.Begin(g);
        var state=g.Save();g.TranslateTransform(e.Bounds.X,e.Bounds.Y);
        var rect=new Rectangle(0,0,e.Bounds.Width,e.Bounds.Height);
        using(var brush=new SolidBrush(t.Surface))g.FillRectangle(brush,rect);
        if(e.Index==SelectedIndex || hover==e.Index)
            UiPaint.Box(g,Rectangle.Inflate(rect,-1,-1),Px(8),e.Index==SelectedIndex?t.AccentTealSoft:t.SurfaceHover);
        PaintRow(g,t,e.Index,rect);g.Restore(state);
    }
    protected abstract void PaintRow(Graphics g,UiTheme t,int i,Rectangle rect);
    internal static void Label(Graphics g,string value,Rectangle r,Color ink,float size=12,bool bold=false,bool right=false){
        using(var f=UiTheme.Type(size,bold))TextRenderer.DrawText(g,value,f,r,ink,TextFormatFlags.NoPadding|TextFormatFlags.PreserveGraphicsTranslateTransform|TextFormatFlags.PreserveGraphicsClipping|TextFormatFlags.NoPrefix|
            TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|(right?TextFormatFlags.Right:TextFormatFlags.Left));
    }
    internal static void Badge(Graphics g,string value,Rectangle r,Color ink,Color bg){
        UiPaint.Box(g,r,r.Height,bg);
        using(var f=UiTheme.Type(11.5f,true))UiPaint.Caption(g,value,f,r,ink);
    }
}

internal sealed class ArchiveList : RecordList {
    sealed class Entry {
        internal string title,path,group;
        internal int count;
        public override string ToString(){return title;}
    }
    readonly HashSet<string> folded=new HashSet<string>();
    readonly Entry[] reports;
    readonly string empty;
    string filter="";
    bool similar;
    protected override int RowHeight {get{return 42;}}
    internal string SelectedPath {get{return SelectedIndex<0?null:((Entry)SelectedItem).path;}}
    internal ArchiveList(IEnumerable<string> files,string message){
        empty=message;AccessibleName="报告目录";
        reports=files.Select(p=>new Entry{path=p,title=FaultChart.ArchiveCaption(p)}).OrderByDescending(x=>x.title,StringComparer.Ordinal).ToArray();
        Filter("",false);
    }
    internal void Filter(string text,bool mode){
        similar=mode;filter=text.Trim();folded.Clear();
        if(filter=="" && !similar)foreach(string key in reports.Select(Month).Distinct().Skip(1))folded.Add(key);
        Render();
    }
    static string Month(Entry row){return row.title.Length>=7?row.title.Substring(0,7):"日期未知";}
    static string Subject(Entry row){return row.title.Length>20?row.title.Substring(20):row.title;}
    void Render(){
        string selected=SelectedPath;int top=TopIndex;
        BeginUpdate();
        try{
            Items.Clear();
            var match=reports.Where(x=>x.title.IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0);
            foreach(var group in match.GroupBy(x=>similar?Subject(x).Replace(" · 当日汇总",""):Month(x))){
                Items.Add(new Entry{group=group.Key,title=group.Key,count=group.Count()});
                if(folded.Contains(group.Key))continue;
                foreach(var day in group.GroupBy(x=>x.title.Length>=10?x.title.Substring(0,10):"日期未知")){
                    if(!similar)Items.Add(new Entry{title=day.Key+"  ·  "+day.Count()+" 份"});
                    foreach(var row in day){
                        int i=Items.Add(row);
                        if(row.path==selected || SelectedIndex<0)SelectedIndex=i;
                    }
                }
            }
            if(Items.Count==0)Items.Add(new Entry{title=empty});
            TopIndex=filter.Length>0?0:Math.Max(0,Math.Min(top,Items.Count-1));
        }finally{EndUpdate();}
    }
    void Toggle(int i){
        if(i<0 || i>=Items.Count)return;
        var row=(Entry)Items[i];
        if(row.group==null)return;
        if(!folded.Add(row.group))folded.Remove(row.group);
        Render();SelectedIndex=i;
    }
    protected override void OnMouseClick(MouseEventArgs e){base.OnMouseClick(e);if(e.Button==MouseButtons.Left)Toggle(IndexFromPoint(e.Location));}
    protected override void OnKeyDown(KeyEventArgs e){
        if((e.KeyCode==Keys.Space || e.KeyCode==Keys.Enter) && SelectedPath==null){Toggle(SelectedIndex);e.SuppressKeyPress=true;return;}
        base.OnKeyDown(e);
    }
    protected override void PaintRow(Graphics g,UiTheme t,int i,Rectangle r){
        var row=(Entry)Items[i];int h=Px(22),y=(r.Height-h)/2;
        if(row.group!=null){
            UiPaint.Box(g,r,Px(7),i==SelectedIndex?t.AccentTealSoft:t.SurfaceSub);
            Label(g,(folded.Contains(row.group)?"▸   ":"▾   ")+row.title,new Rectangle(Px(14),0,r.Width-Px(120),r.Height),t.TextPrimary,13,true);
            Badge(g,row.count+" 份",new Rectangle(r.Width-Px(84),y,Px(70),h),t.TextSecondary,t.SurfaceHover);
        }else if(row.path==null)Label(g,row.title,Rectangle.Inflate(r,-Px(18),0),t.TextMuted,12,true);
        else{
            string title=Subject(row);
            var kind=IncidentButton.Classify(title);
            Color ink,bg;IncidentButton.Colors(t,kind,out ink,out bg);
            Label(g,row.title.Length>19?row.title.Substring(0,19):"",new Rectangle(Px(16),0,Px(150),r.Height),t.TextMuted,11.5f);
            Badge(g,kind,new Rectangle(Px(171),y,Px(74),h),ink,bg);
            Label(g,title,new Rectangle(Px(264),0,r.Width-Px(302),r.Height),t.TextPrimary,13,true);
            Label(g,"›",new Rectangle(r.Width-Px(26),0,Px(20),r.Height),t.AccentTeal,18,true);
        }
    }
}

internal sealed class CategoryChip : FlatActionButton {
    internal bool Selected;
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;var t=UiPaint.Palette(this);UiPaint.Begin(g);g.Clear(t.CanvasBg);
        UiPaint.Box(g,ClientRectangle,Height,Selected?t.AccentTeal:hovered?t.AccentTealSoft:t.Surface,Selected||Focused?t.AccentTeal:t.BorderStrong);
        UiPaint.Caption(g,Text,Font,ClientRectangle,Selected?(t.Dark?t.BrandInk:t.OnPrimary):t.TextSecondary);
    }
}

internal sealed class SensorList : RecordList {
    internal sealed class Reading {
        internal string key,title,category,value,state;
        public override string ToString(){return title+"  "+value;}
    }
    protected override int RowHeight {get{return 53;}}
    internal static void Cells(Control c,Graphics g,UiTheme t,Rectangle r,Reading row){
        Func<int,int> p=n=>UiTheme.Px(c,n);
        int w=r.Width,x=w-p(355),h=p(22),y=(r.Height-h)/2;
        if(row==null){
            RecordList.Label(g,"指标 / 设备",new Rectangle(p(14),0,x,r.Height),t.TextMuted,12,true);
            RecordList.Label(g,"分类",new Rectangle(x+p(22),0,p(90),r.Height),t.TextMuted,12,true);
            RecordList.Label(g,"最近读数",new Rectangle(x+p(94),0,p(145),r.Height),t.TextMuted,12,true,true);
            RecordList.Label(g,"状态",new Rectangle(w-p(105),0,p(77),r.Height),t.TextMuted,12,true,true);
            return;
        }
        RecordList.Label(g,row.title,new Rectangle(p(14),p(4),x-p(24),p(23)),t.TextPrimary,13,true);
        var raw=row.key.Split(new[]{" | "},StringSplitOptions.None);
        RecordList.Label(g,raw.Last()+(raw.Length>1?"  ·  "+raw[0]:""),new Rectangle(p(14),p(26),x-p(24),p(21)),t.TextMuted,11.5f);
        RecordList.Badge(g,row.category,new Rectangle(x,y,p(88),h),t.TextSecondary,t.SurfaceHover);
        RecordList.Label(g,row.value,new Rectangle(x+p(94),0,p(145),r.Height),t.TextPrimary,13,true,true);
        bool warn=row.state=="偏高" || row.state=="已触发",ok=row.state=="已采样";
        RecordList.Badge(g,row.state,new Rectangle(w-p(95),y,p(82),h),warn?t.Warn:ok?t.Ok:t.TextMuted,warn?t.WarnBg:ok?t.OkBg:t.SurfaceHover);
        using(var pen=new Pen(t.Border))g.DrawLine(pen,p(12),r.Height-1,w-p(12),r.Height-1);
    }
    protected override void PaintRow(Graphics g,UiTheme t,int i,Rectangle rect){Cells(this,g,t,rect,(Reading)Items[i]);}
}
internal sealed class SensorHeader : UiGraphic {
    protected override void Draw(Graphics g,UiTheme t){
        g.Clear(t.SurfaceSub);var r=ClientRectangle;r.Width-=SystemInformation.VerticalScrollBarWidth;
        SensorList.Cells(this,g,t,r,null);
    }
}
