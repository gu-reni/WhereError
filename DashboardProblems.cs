using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Dashboard {
    internal Form PatternsWindow(string root,string folder,RecentProblems index,ProblemFact target,bool conflicts=false){
        string title=conflicts?"软件冲突分析":"多次故障对照";
        var dialog=new Form{Text=title+" · WhereError",Size=new Size(830,550),MinimumSize=new Size(610,410),
            StartPosition=FormStartPosition.CenterParent,Padding=new Padding(20),BackColor=Theme.Surface,Font=Font,Icon=Icon};
        var box=OutputBox();box.Name="patternText";box.ForeColor=Theme.TextPrimary;box.BackColor=Theme.Surface;
        box.Text="正在核对同一场景的故障和对照窗口…";
        dialog.Controls.Add(box);
        dialog.Shown+=async (s,e)=>{
            try{
                string result=await Task.Run(()=>conflicts?SoftwareConflicts.View(root,folder,index,target):RecurringPatterns.View(root,folder,index,target));
                if(!dialog.IsDisposed){
                    box.Text=target.app+"　"+target.kind+"\r\n\r\n"+result;
                    dialog.Controls.Add(new ReportReader(Theme,title,box.Text));box.Visible=false;
                }
            }catch(Exception ex){if(!dialog.IsDisposed)box.Text="无法完成本地对照。"+ex.Message;}
        };
        FadeIn(dialog);return dialog;
    }
    internal Form FollowupWindow(string root,string folder,RecentProblems index,ProblemFact target,bool system){
        var dialog=new Form{Text="变更与复发 · WhereError",Size=new Size(860,520),MinimumSize=new Size(660,420),
            StartPosition=FormStartPosition.CenterParent,Padding=new Padding(18),BackColor=Theme.Surface,Font=Font,Icon=Icon};
        var box=OutputBox();box.Name="followupText";box.ForeColor=Theme.TextPrimary;box.BackColor=Theme.Surface;
        var bar=Toolbar();bar.Enabled=false;
        var choices=Choice();choices.Width=560;choices.DropDownWidth=760;choices.AccessibleName="选择对照时间";
        var action=Choice("调整软件设置","变更驱动","更新应用","其他变更");
        Followup model=null;
        Action refresh=()=>{
            choices.Items.Clear();
            choices.Items.AddRange(model.items.OrderByDescending(x=>x.utc).ToArray());
            if(choices.Items.Count>0)choices.SelectedIndex=Math.Max(0,Array.FindIndex(choices.Items.Cast<Followup.Change>().ToArray(),x=>x.manual));
            else box.Text=model.View(null);
        };
        choices.SelectedIndexChanged+=(s,e)=>box.Text=model.View(choices.SelectedItem as Followup.Change);
        var add=Command("记录当前变更",()=>{model.Record(DateTime.UtcNow,"用户记录 · "+action.Text,false);refresh();});
        var close=Command("确认解决",()=>{model.Record(DateTime.UtcNow,"用户确认解决",true);refresh();});
        var share=Command("预览匿名包",()=>{
            using(var preview=IssueWindow(model.Export(choices.SelectedItem as Followup.Change),false))preview.ShowDialog(dialog);
        },true);
        share.Name="previewIssue";
        bar.Controls.AddRange(new Control[]{choices,action,add,close,share});
        dialog.Controls.Add(box);dialog.Controls.Add(bar);
        box.Text="正在读取本地变更…";
        dialog.Shown+=async (s,e)=>{
            try{
                model=await Task.Run(()=>{var view=new Followup(index,target,folder);view.Load(root,system);return view;});
                if(!dialog.IsDisposed){refresh();bar.Enabled=true;}
            }catch(Exception ex){if(!dialog.IsDisposed)box.Text="读取失败。"+ex.Message;}
        };
        return dialog;
    }
    internal Form ProblemWindow(string root,string folder,bool system,string selectedKey=null){
        var window=new Form{Text="最近问题 · WhereError",Font=Font,Size=new Size(1040,710),MinimumSize=new Size(820,540),
            AutoScaleDimensions=new SizeF(96,96),AutoScaleMode=AutoScaleMode.Dpi,StartPosition=FormStartPosition.CenterParent,
            Padding=new Padding(18),Icon=Icon,BackColor=Theme.CanvasBg,ForeColor=Theme.TextPrimary};
        var list=new ListView{Name="problemList",Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,MultiSelect=false,
            HideSelection=false,BackColor=Theme.Surface,ForeColor=Theme.TextPrimary,BorderStyle=BorderStyle.None,AccessibleName="按最近一次发生时间排序的问题"};
        foreach(string title in new[]{"程序或范围","问题","次数","最近一次","首次记录"})list.Columns.Add(title);
        StyleProblems(list);FadeIn(window);
        list.Resize+=(s,e)=>{
            int w=Math.Max(720,list.ClientSize.Width-22);
            int[] sizes={26,18,8,24,24};
            for(int i=0;i<sizes.Length;i++)list.Columns[i].Width=w*sizes[i]/100;
        };
        var statusLine=new Label{Dock=DockStyle.Bottom,Height=32,TextAlign=ContentAlignment.MiddleLeft,ForeColor=Theme.TextMuted,AutoEllipsis=true};
        var body=Grid(1);body.AutoSize=false;body.RowCount=2;
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        body.RowStyles.Add(new RowStyle(SizeType.Percent,39));body.RowStyles.Add(new RowStyle(SizeType.Percent,61));
        var pane=new RoundedPanel{Dock=DockStyle.Fill,Margin=new Padding(0,12,0,0),Padding=new Padding(16),BackColor=Theme.Surface,Edge=Theme.Border};
        var records=new RoundedPanel{Dock=DockStyle.Fill,Margin=Padding.Empty,Padding=new Padding(9),BackColor=Theme.Surface,Edge=Theme.Border};
        records.Controls.Add(list);
        body.Controls.Add(records,0,0);body.Controls.Add(pane,0,1);
        var info=new RichTextBox{Dock=DockStyle.Fill,Name="problemDetail",ReadOnly=true,DetectUrls=false,
            BorderStyle=BorderStyle.None,BackColor=Theme.Surface,ForeColor=Theme.TextSecondary,ScrollBars=RichTextBoxScrollBars.Vertical};
        var regular=UiTheme.Type(14);var strong=UiTheme.Type(17,true);var emphasis=UiTheme.Type(14,true);
        info.Font=regular;
        window.Disposed+=(o,e)=>{regular.Dispose();strong.Dispose();emphasis.Dispose();};
        var top=Toolbar();var actions=Toolbar();
        var heading=Heading("最近问题",13,Theme.TextPrimary);heading.Margin=new Padding(0,2,19,0);
        var filter=Choice("全部问题","软件故障","系统与性能","游戏与网络","已排除");
        filter.Width=106;
        filter.AccessibleName="问题分类";
        var evidence=Choice();evidence.Width=245;evidence.DropDownWidth=620;evidence.AccessibleName="选择一次故障或相关证据";
        var original=Command("查看原文",()=>{
            var f=(ProblemFact)evidence.SelectedItem;
            if(f==null)return;
            string text=f.ReadOriginal();
            if(text==null)throw new IOException("记录已变化，请刷新列表。");
            using(var viewer=new Form{Text=f.ToString(),Size=new Size(850,600),Padding=new Padding(18),StartPosition=FormStartPosition.CenterParent,BackColor=Theme.Surface}){
                var tabs=new TabControl{Dock=DockStyle.Fill};
                var read=new TabPage("阅读视图");read.Controls.Add(new ReportReader(Theme,f.app+" · "+f.kind,text));
                var raw=new TabPage("完整原文");
                var box=new TextBox{ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,BackColor=Theme.Surface,ForeColor=Theme.TextPrimary,Text=text};
                raw.Controls.Add(box);tabs.TabPages.Add(read);tabs.TabPages.Add(raw);
                viewer.Controls.Add(tabs);FadeIn(viewer);viewer.ShowDialog(window);
            }
        },true);
        RecentProblems data=null;
        Action render=null;
        Action<string> change=value=>{
            var f=(ProblemFact)evidence.SelectedItem;
            if(f==null)return;
            data.Set(f,data.Choice(f)==value?"":value);render();
        };
        var split=Command("拆分本次",()=>change("split"));
        var hide=Command("排除证据",()=>change("hide"));
        var scene=Command("故障时间线",()=>{
            var anchor=evidence.SelectedItem as ProblemFact;
            if(anchor!=null)using(var modal=SceneWindow(root,data,anchor,system))modal.ShowDialog(window);
        },true);
        scene.Name="openScene";
        var follow=Command("变更与复发 · 匿名包",()=>{
            var f=evidence.SelectedItem as ProblemFact;
            if(f!=null)using(var dialog=FollowupWindow(root,folder,data,f,system))dialog.ShowDialog(window);
        });
        follow.Name="openFollowup";follow.Enabled=false;
        var patterns=Command("多次故障对照",()=>{
            var f=evidence.SelectedItem as ProblemFact;
            if(f!=null)using(var dialog=PatternsWindow(root,folder,data,f))dialog.ShowDialog(window);
        });
        patterns.Name="openPatterns";patterns.Enabled=false;
        var conflicts=Command("软件冲突分析",()=>{
            var f=evidence.SelectedItem as ProblemFact;
            if(f!=null)using(var dialog=PatternsWindow(root,folder,data,f,true))dialog.ShowDialog(window);
        });
        conflicts.Name="openConflicts";conflicts.Enabled=false;
        var recap=Command("故障复盘",()=>{
            var f=evidence.SelectedItem as ProblemFact;
            if(f!=null)using(var dialog=RecapWindow(root,f,system,null,CaseReview.Earlier(data,f)))dialog.ShowDialog(window);
        });
        recap.Name="openRecap";
        var guide=Command("解决向导",()=>{
            var f=evidence.SelectedItem as ProblemFact;
            if(f!=null)using(var dialog=GuideWindow(root,folder,data,f,system)){FadeIn(dialog);dialog.ShowDialog(window);}
        },true);
        guide.Name="openGuide";guide.Enabled=false;
        var codes=Command("查错误码",()=>{
            using(var dialog=ErrorWindow(evidence.SelectedItem as ProblemFact)){FadeIn(dialog);dialog.ShowDialog(window);}
        });
        codes.Name="openErrorCodes";
        var tools=new FlowLayoutPanel{Dock=DockStyle.Right,Width=175,AutoScroll=true,WrapContents=false,FlowDirection=FlowDirection.TopDown,Padding=new Padding(13,0,0,0)};
        ((FlatActionButton)scene).Variant=((FlatActionButton)original).Variant=ActionStyle.Secondary;
        ((FlatActionButton)split).Variant=((FlatActionButton)hide).Variant=ActionStyle.Ghost;
        foreach(Button b in new[]{guide,recap,patterns,conflicts,follow}){
            b.AutoSize=false;b.Size=new Size(152,35);b.Margin=new Padding(0,0,0,7);tools.Controls.Add(b);
        }
        foreach(var choice in new[]{filter,evidence}){choice.FlatStyle=FlatStyle.Flat;choice.BackColor=Theme.SurfaceSub;choice.ForeColor=Theme.TextPrimary;}
        actions.Controls.AddRange(new Control[]{evidence,scene,original,split,hide});
        pane.Controls.Add(new ReportPane(info));pane.Controls.Add(tools);pane.Controls.Add(actions);
        int limit=64;
        var more=new FlatActionButton{Text="加载更早记录"};
        StyleButton(more,false);
        evidence.SelectedIndexChanged+=(s,e)=>{
            var f=evidence.SelectedItem as ProblemFact;
            bool selected=f!=null && filter.SelectedIndex!=4;
            recap.Enabled=follow.Enabled=guide.Enabled=selected;
            patterns.Enabled=conflicts.Enabled=selected && (f.kind=="软件闪退" || f.kind=="软件无响应" || f.kind=="游戏卡顿");
            if(f==null)return;
            split.Text=data.Choice(f)=="split"?"撤销拆分":"拆分本次";
            split.Enabled=filter.SelectedIndex!=4 && (data.Choice(f)=="split" || evidence.Items.Count>1);
            hide.Text=data.Choice(f)=="hide"?"恢复证据":"排除证据";
            info.Clear();
            Action<string,Font,Color> part=(text,font,color)=>{
                info.Select(info.TextLength,0);info.SelectionFont=font;info.SelectionColor=color;
                info.AppendText(text);
            };
            part(f.app+(f.version==""?"":"  v"+f.version)+"   /   "+f.kind+"\n",strong,Theme.TextPrimary);
            part(f.timeBasis+" "+f.At.ToString("yyyy-MM-dd HH:mm:ss")+"     发现于 "+new DateTime(f.found,DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")+"\n\n",regular,Theme.TextMuted);
            var level=EvidenceGrade.For(f);
            part(level+"　",emphasis,EvidenceGrade.Ink(Theme,level));part(EvidenceGrade.Explain(level)+"\n",regular,Theme.TextMuted);
            part("先试　",emphasis,Theme.AccentTeal);part(f.Next+"\n",regular,Theme.TextPrimary);
            part("依据　",emphasis,Theme.TextSecondary);
            part(f.source+(f.signature==""?"":"    "+f.signature)+StartupDiagnosis.Detail(f)+ErrorGuide.Summary(f)+HangEvidence.View(folder,f)+"\n",regular,Theme.TextSecondary);
            if(f.kind=="软件闪退" || f.kind=="软件无响应")part(Reproduction.Status(root,f)+"\n",regular,Theme.TextSecondary);
            part("限制　"+(f.gap==""?"相同签名只能说明现象相似，不能确认根因。":f.gap)+
                (f.boot==""?"":"\n启动标识（UTC） "+f.boot),regular,Theme.TextMuted);
            info.Select(0,0);info.ScrollToCaret();
        };
        list.SelectedIndexChanged+=(s,e)=>{
            evidence.Items.Clear();info.Clear();actions.Enabled=false;
            if(list.SelectedItems.Count==0)return;
            var group=(ProblemFact[])list.SelectedItems[0].Tag;
            var ids=new System.Collections.Generic.HashSet<string>(group.Where(f=>data.Choice(f)!="split").Select(f=>f.incident));
            var rows=group.Concat(data.facts.Where(f=>ids.Contains(f.incident) && data.Choice(f)=="" && filter.SelectedIndex!=4))
                .GroupBy(f=>f.key).Select(g=>g.First()).OrderByDescending(f=>f.occurred).ToArray();
            evidence.Items.AddRange(rows);actions.Enabled=true;evidence.SelectedIndex=0;
        };
        render=()=>{
            if(data==null)return;
            list.BeginUpdate();list.Items.Clear();evidence.Items.Clear();actions.Enabled=false;
            info.Text="当前范围没有已记录的问题。没有日志的故障可能无法识别。";
            var groups=data.Groups(filter.SelectedIndex==4);
            foreach(var group in groups){
                var f=group[0];
                int category=f.app=="Windows" || f.kind==ResourceGrowth.Kind || f.kind=="桌面帧间隔"?2:f.boot!=""?1:3;
                if(filter.SelectedIndex>0 && filter.SelectedIndex<4 && filter.SelectedIndex!=category)continue;
                list.Items.Add(new ListViewItem(new[]{f.app+(f.version==""?"":"  v"+f.version),f.kind+(category==1 && f.signature==""?" · 待核对":""),
                    group.Length.ToString(),f.At.ToString("yyyy-MM-dd HH:mm:ss"),group.Last().At.ToString("yyyy-MM-dd HH:mm:ss")}){Tag=group});
            }
            list.EndUpdate();
            var selected=selectedKey==null?null:list.Items.Cast<ListViewItem>().FirstOrDefault(item=>((ProblemFact[])item.Tag).Any(f=>f.key==selectedKey));
            bool missing=selectedKey!=null && selected==null;
            selectedKey=null;
            if(selected!=null){selected.Selected=true;selected.EnsureVisible();}
            else if(!missing && list.Items.Count>0)list.Items[0].Selected=true;
            if(missing)info.Text="该问题已变化或不在当前范围，请刷新或加载更早记录。";
            more.Enabled=data.skipped>0 && limit<10000;
            statusLine.Text="已加载范围内共 "+list.Items.Count+" 组  ·  "+data.skipped+" 份报告未加载。"+data.warning+"  排除仅影响此视图，原报告保留。";
        };
        Button performance=null;
        Func<bool,Task> reload=async rebuild=>{
            body.Enabled=top.Enabled=false;statusLine.Text="正在核对本地记录…";
            try{
                var next=await Task.Run(()=>{
                    var index=new RecentProblems(folder);
                    index.Load(root,limit,rebuild);
                    if(system){
                        index.HealthEvents(DateTime.UtcNow);
                        new DesktopHistory(root,Recorder.Boot()).Include(index);
                    }
                    return index;
                });
                if(window.IsDisposed)return;
                data=next;render();performance.Enabled=true;
            }catch(Exception ex){if(!window.IsDisposed)statusLine.Text="读取未完成。"+ex.Message;}
            finally{if(!window.IsDisposed)body.Enabled=top.Enabled=true;}
        };
        filter.SelectedIndexChanged+=(s,e)=>render();
        more.Click+=async (s,e)=>{limit=Math.Min(10000,limit*2);await reload(false);};
        performance=Command("性能与启动",()=>{
            using(var dialog=new Form{Text="性能与启动 · WhereError",Size=new Size(920,660),MinimumSize=new Size(640,400),
                StartPosition=FormStartPosition.CenterParent,Padding=new Padding(20),BackColor=Theme.Surface,Icon=Icon}){
                var box=OutputBox();box.Name="performanceText";box.ForeColor=Theme.TextPrimary;box.BackColor=Theme.Surface;
                box.Text=new DesktopHistory(root,Recorder.Boot()).View(data.facts.Where(f=>data.Choice(f)!="hide"));
                box.Visible=false;dialog.Controls.Add(box);
                dialog.Controls.Add(new ReportReader(Theme,"性能与启动",box.Text));FadeIn(dialog);dialog.ShowDialog(window);
            }
        });
        performance.Enabled=false;performance.Name="openPerformance";
        top.Controls.AddRange(new Control[]{heading,filter,performance,codes,Command("刷新",async ()=>await reload(false)),more,
            Command("重建索引",async ()=>await reload(true))});
        window.Controls.Add(body);window.Controls.Add(statusLine);window.Controls.Add(top);
        window.Shown+=async (s,e)=>await reload(false);
        return window;
    }
}
