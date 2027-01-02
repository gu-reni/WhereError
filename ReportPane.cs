using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

// Presentation only. Raw text remains authoritative for selection, copy and export.
internal sealed class ReportPane : UserControl {
    readonly TextBoxBase raw;
    readonly Cards cards;
    readonly Button toggle;
    internal ReportPane(TextBoxBase source=null){
        Dock=DockStyle.Fill;Margin=Padding.Empty;
        raw=source??new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,BorderStyle=BorderStyle.None};
        raw.Dock=DockStyle.Fill;raw.Visible=false;
        cards=new Cards(raw);
        toggle=new Button{Dock=DockStyle.Top,Height=26,FlatStyle=FlatStyle.Flat,TextAlign=ContentAlignment.MiddleRight,
            Text="查看原文  ↗",AccessibleName="切换卡片与原文",Cursor=Cursors.Hand};
        toggle.FlatAppearance.BorderSize=0;
        toggle.Click+=(s,e)=>{
            bool show=cards.Visible;
            cards.Visible=!show;raw.Visible=show;toggle.Text=show?"返回卡片  ↙":"查看原文  ↗";
            if(show)raw.Focus();else cards.Focus();
        };
        Controls.Add(cards);Controls.Add(raw);Controls.Add(toggle);
        raw.TextChanged+=(s,e)=>{cards.Reset();OnTextChanged(e);};
        VisibleChanged+=(s,e)=>{
            if(!Visible)return;
            var t=UiPaint.Palette(this);
            toggle.BackColor=raw.BackColor=t.Surface;toggle.ForeColor=t.AccentTeal;raw.ForeColor=t.TextSecondary;
            toggle.Height=UiTheme.Px(this,24);
        };
    }
    public override string Text {get{return raw==null?"":raw.Text;}set{if(raw!=null)raw.Text=value;}}
    internal int TextLength {get{return raw.TextLength;}}
    internal bool ReadOnly {get{return raw.ReadOnly;}}
    internal void Select(int start,int length){raw.Select(start,length);cards.Jump(start);}
    internal void Jump(int start){cards.Jump(start);}
    sealed class Cards : Panel {
        sealed class Row {
            internal string label,value;
            internal int offset,top,height;
            internal bool warning,title;
        }
        readonly List<Row> rows=new List<Row>();
        readonly TextBoxBase source;
        readonly Font normal=UiTheme.Type(14),bold=UiTheme.Type(15,true),small=UiTheme.Type(12,true);
        const TextFormatFlags Wrap=TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.TextBoxControl|TextFormatFlags.NoPadding;
        int width=-1,target=-1;
        internal Cards(TextBoxBase raw){
            source=raw;Dock=DockStyle.Fill;AutoScroll=true;TabStop=true;Name="reportCards";
            SetStyle(UiPaint.Styles|ControlStyles.Selectable,true);
            AccessibleName="报告卡片";AccessibleRole=AccessibleRole.Document;
        }
        internal void Reset(){width=-1;target=0;Invalidate();}
        internal void Jump(int start){target=start;Invalidate();}
        int P(int n){return UiTheme.Px(this,n);}
        void LayoutRows(Graphics g,int w){
            rows.Clear();int y=P(6),index=0;bool section=true;
            string input=source.Text;
            bool limited=input.Length>131072;
            if(limited)input=input.Substring(0,131072);
            var lines=input.Split('\n');
            for(int k=0;k<lines.Length;k++){
                string part=lines[k];
                int pos=index;index+=part.Length+1;
                string line=part.Trim();
                if(line.Length==0){section=true;continue;}
                if(rows.Count>=600){limited=true;break;}
                if(line.Length>4096){limited=true;break;}
                int split=line.IndexOfAny(new[]{'　','：','\t'});

                if(split<0)split=line.IndexOf("   ",StringComparison.Ordinal);
                string label="",value=line.Replace("（","（\u2060").Replace("）","\u2060）");
                if(split>0 && split<=22 && split<line.Length-1){
                    label=line.Substring(0,split);value=line.Substring(split+1).TrimStart();
                    if(value.StartsWith("/ "))value=value.Substring(2).TrimStart();
                }
                bool warn=line.StartsWith("关注") || line.StartsWith("异常") || line.StartsWith("失败");
                if(label.Length==2 && char.IsDigit(label[0]) && char.IsDigit(label[1])){
                    label+="    "+value;value="";
                    while(k+1<lines.Length && lines[k+1].Trim().Length>0 && lines[k+1].Length<512 && value.Length<900){
                        string next=lines[k+1].Trim();
                        if(next.Length>2 && char.IsDigit(next[0]) && char.IsDigit(next[1]) && char.IsWhiteSpace(next[2]))break;
                        value+=(value==""?"":"\n")+next;
                        index+=lines[++k].Length+1;
                    }
                    if(value==""){value=label;label="";}
                    warn=value.Contains("同负载区间温度升高") || value.Contains("损耗升高") || value.Contains("频率下降");
                }
                bool title=section && label=="" && line.Length<=26 && !line.EndsWith("。");
                var row=new Row{label=label,value=value,offset=pos,top=y,warning=warn,title=title};
                int available=Math.Max(30,w-P(38));
                int h=TextRenderer.MeasureText(g,value,title?bold:normal,new Size(available,int.MaxValue),Wrap).Height;
                if(label.Length>0)h+=TextRenderer.MeasureText(g,label,small,new Size(available,int.MaxValue),Wrap).Height+P(5);
                row.height=h+P(20);
                rows.Add(row);y+=row.height+P(6);section=false;
            }
            if(limited){rows.Add(new Row{value="预览已截断，请查看原文。",label="",warning=true,top=y,height=P(66),offset=index});y+=P(72);}
            width=w;AutoScrollMinSize=new Size(0,y);
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key){
            int y=-AutoScrollPosition.Y;
            switch(key){
                case Keys.Home:y=0;break;
                case Keys.End:y=AutoScrollMinSize.Height;break;
                case Keys.PageDown:y+=Height;break;
                case Keys.PageUp:y-=Height;break;
                case Keys.Up:y-=P(32);break;
                case Keys.Down:y+=P(32);break;
                default:return base.ProcessCmdKey(ref msg,key);
            }
            AutoScrollPosition=new Point(0,Math.Max(0,y));return true;
        }
        protected override void OnPaint(PaintEventArgs e){
            var t=UiPaint.Palette(this);var g=e.Graphics;g.Clear(t.CanvasBg);UiPaint.Begin(g);
            int w=Width-SystemInformation.VerticalScrollBarWidth-P(12);
            if(w<P(60))return;
            if(width!=w)LayoutRows(g,w);
            if(target>=0){
                int at=0;foreach(var r in rows)if(r.offset<=target)at=r.top;
                target=-1;AutoScrollPosition=new Point(0,Math.Max(0,at-P(6)));
            }
            foreach(var r in rows){
                int y=r.top+AutoScrollPosition.Y;
                if(y>Height)break;if(y+r.height<0)continue;
                Color ink=r.warning?t.Warn:t.AccentTeal;
                UiPaint.Box(g,new Rectangle(P(6),y,w,r.height),P(9),r.title?UiTheme.Over(t.AccentTealSoft,t.Surface):t.Surface,t.Border);
                UiPaint.Box(g,new Rectangle(P(14),y+P(12),P(3),P(14)),P(1),r.title||r.warning||r.label.Length>0?ink:t.BorderStrong);
                var rect=new Rectangle(P(26),y+P(10),w-P(38),r.height-P(15));
                if(r.label.Length>0){
                    TextRenderer.DrawText(g,r.label,small,rect,ink,Wrap);
                    int d=TextRenderer.MeasureText(g,r.label,small,new Size(rect.Width,int.MaxValue),Wrap).Height+P(5);
                    rect.Y+=d;rect.Height-=d;
                }
                TextRenderer.DrawText(g,r.value,r.title?bold:normal,rect,r.title?t.AccentTeal:t.TextPrimary,Wrap);
            }
        }
        protected override void Dispose(bool disposing){
            if(disposing){normal.Dispose();bold.Dispose();small.Dispose();}
            base.Dispose(disposing);
        }
    }
}
