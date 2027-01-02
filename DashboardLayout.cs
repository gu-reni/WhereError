using System.Linq;
using System.IO;
using System.Diagnostics;
using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

internal sealed partial class Dashboard {
    static readonly Color paper=UiTheme.LightMode.CanvasBg;
    static readonly Color charcoal=UiTheme.LightMode.TextPrimary;
    static readonly Color muted=UiTheme.LightMode.TextMuted;

    Panel BuildArchive(string root=null){
        string dir=root??Recorder.DefaultRoot;
        var page=new Panel{Dock=DockStyle.Fill,Padding=new Padding(24,18,24,18)};
        var search=new TextBox{Dock=DockStyle.Fill,Margin=new Padding(8,4,18,0),AccessibleName="搜索历史报告",Name="archiveSearch"};
        var groupBy=Choice("按日期","按相似故障");groupBy.Width=120;
        var bar=Grid(5);bar.Dock=DockStyle.Top;bar.Padding=new Padding(0,4,0,12);
        for(int i=0;i<5;i++)bar.ColumnStyles.Add(i==2?new ColumnStyle(SizeType.Percent,100):new ColumnStyle(SizeType.AutoSize));
        bar.Controls.Add(groupBy,0,0);bar.Controls.Add(Heading("搜索",9,muted),1,0);bar.Controls.Add(search,2,0);
        var list=new ArchiveList(ReportFiles.Reports(dir),"没有匹配的历史报告");
        Action filter=()=>list.Filter(search.Text,groupBy.SelectedIndex==1);
        search.TextChanged+=(o,e)=>filter();groupBy.SelectedIndexChanged+=(o,e)=>filter();
        Action open=()=>{var path=list.SelectedPath;if(path!=null)ReadReport(path,false);};
        list.MouseDoubleClick+=(o,e)=>{if(list.IndexFromPoint(e.Location)>=0)open();};
        list.KeyDown+=(o,e)=>{if(e.KeyCode==Keys.Enter){open();e.SuppressKeyPress=true;}};
        if(root==null){
            var cleanup=(FlatActionButton)Command("清理旧报告…",()=>{Cleanup(this);nextCatalog=DateTime.MinValue;UpdateView();Navigate(5);});
            cleanup.Variant=ActionStyle.Danger;bar.Controls.Add(cleanup,3,0);
        }
        var launch=Command("打开选中报告",open,true);
        launch.Enabled=list.SelectedPath!=null;list.SelectedIndexChanged+=(o,e)=>launch.Enabled=list.SelectedPath!=null;
        bar.Controls.Add(launch,4,0);
        var card=new RoundedPanel{Dock=DockStyle.Fill,Padding=new Padding(6)};
        card.Controls.Add(list);page.Controls.Add(card);page.Controls.Add(bar);
        return page;
    }
    void Cleanup(Form owner){
        using(var window=new Form{Text="清理历史报告",Font=Font,Width=780,Height=520,Padding=new Padding(16),StartPosition=FormStartPosition.CenterParent}){
            var age=Choice("30 天以前","90 天以前","180 天以前","一年以前");age.SelectedIndex=1;
            var bar=Toolbar();var list=OutputBox();var count=new Label{AutoSize=true,Margin=new Padding(8,8,10,0)};
            string[] files=new string[0];int days=90;
            Action preview=()=>{
                days=new[]{30,90,180,365}[age.SelectedIndex];
                files=ReportFiles.Expired(Recorder.DefaultRoot,days).ToArray();
                count.Text=files.Length+" 份 · "+(files.Sum(p=>new FileInfo(p).Length)/1048576.0).ToString("0.0")+" MiB";
                list.Text="按文件最后更新时间筛选。整机异常报告、当前报告和原始采样保留。\r\n\r\n"+string.Join("\r\n",files.Select(FaultChart.ArchiveCaption));
            };
            age.SelectedIndexChanged+=(o,e)=>preview();
            bar.Controls.Add(age);bar.Controls.Add(count);
            bar.Controls.Add(Command("删除预览中的报告…",()=>{
                if(files.Length==0 || MessageBox.Show(window,"永久删除下列 "+files.Length+" 份报告？此操作无法撤销。","确认清理",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                string digest=ReportFiles.Selection(Recorder.DefaultRoot,files);
                using(var p=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"clean "+days+" "+digest){UseShellExecute=true,Verb="runas"})){
                    p.WaitForExit();if(p.ExitCode!=0)MessageBox.Show(window,"清理范围有变化或部分文件无法删除，已重新读取列表。");
                }
                preview();
            }));
            window.Controls.Add(list);window.Controls.Add(bar);preview();window.ShowDialog(owner);
        }
    }
    OverviewBanner healthSummary,latestIncident;
    OverviewMetric cpuCard,gpuCard,countCard;
    Label historyCount;
    readonly WeekStrip[] week={new WeekStrip("稳定性日历"),new WeekStrip("游戏卡顿"),new WeekStrip("设备异常")};
    Panel recentList;
    readonly IncidentButton[] rows=new IncidentButton[8];
    string latestIncidentPath;
    Label emptySensors;
    Label historyEmpty;
    Action<bool> switchPage;


    static Label Heading(string value,float points,Color color){
        return new Label{Text=value,AutoSize=true,ForeColor=color,Font=new Font("Microsoft YaHei UI",points,FontStyle.Bold),Margin=Padding.Empty,Anchor=AnchorStyles.Left};
    }
    static TableLayoutPanel Grid(int columns){
        return new TableLayoutPanel{ColumnCount=columns,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Fill,Margin=Padding.Empty,Padding=Padding.Empty};
    }
    static void StyleButton(Button button,bool primary){
        button.AutoSize=true;button.AutoSizeMode=AutoSizeMode.GrowAndShrink;button.FlatStyle=FlatStyle.Flat;
        button.Padding=new Padding(10,3,10,3);button.Margin=new Padding(0,0,8,0);
        var flat=button as FlatActionButton;
        if(flat!=null){flat.Variant=primary?ActionStyle.Primary:ActionStyle.Secondary;return;}
        button.BackColor=primary?accent:Color.White;button.ForeColor=primary?Color.White:charcoal;
        button.FlatAppearance.BorderColor=primary?accent:Color.FromArgb(202,214,226);
        button.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(0,85,81):Color.FromArgb(225,239,247);
    }
    static TableLayoutPanel EqualCards(params Control[] cards){
        var grid=Grid(cards.Length*2-1);grid.AutoSize=false;
        grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        for(int i=0;i<cards.Length;i++){
            if(i>0)grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,12));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/cards.Length));
            cards[i].Dock=DockStyle.Fill;cards[i].Margin=Padding.Empty;
            grid.Controls.Add(cards[i],2*i,0);
        }
        return grid;
    }
    void BuildOverview(TableLayoutPanel body){
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        foreach(int height in new[]{76,208,48,0,72})
            body.RowStyles.Add(height==0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,height));
        detail.AutoSize=true;detail.Dock=DockStyle.Fill;detail.Margin=new Padding(0,0,0,8);
        body.Controls.Add(detail,0,0);
        var alerts=EqualCards(healthSummary,latestIncident);alerts.Margin=new Padding(0,0,0,12);
        healthSummary.Click+=(o,e)=>OpenTools(0);
        latestIncident.Enabled=false;
        latestIncident.Click+=(o,e)=>{if(latestIncidentPath!=null)ReadReport(latestIncidentPath,false);};
        body.Controls.Add(alerts,0,1);
        var tips=new ToolTip();
        body.Disposed+=(o,e)=>tips.Dispose();
        tips.SetToolTip(cpuCard,"近 5 分钟的采样峰值。90 °C 起提示偏高，仅供参考，实际温限因型号而异。");
        tips.SetToolTip(gpuCard,"85 °C 起提示偏高，仅供参考。热限制状态来自显卡报告的标志。");
        countCard.Cursor=Cursors.Hand;countCard.Click+=(o,e)=>ShowCoverage();
        tips.SetToolTip(countCard,"点击查看帧采样覆盖和记录自检。柱状图显示近 5 分钟各时段采到的最多指标数。进度条为当前指标数相对峰值的比例。");
        var cards=EqualCards(cpuCard,gpuCard,countCard);
        var brief=EqualCards(week[0],week[1],week[2]);brief.Margin=new Padding(0,0,0,10);
        week[0].Click+=(o,e)=>OpenInsights();week[1].Click+=(o,e)=>OpenInsights(1);week[2].Click+=(o,e)=>OpenInsights(5);
        var summary=Grid(1);summary.AutoSize=false;summary.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        summary.RowStyles.Add(new RowStyle(SizeType.Percent,34));summary.RowStyles.Add(new RowStyle(SizeType.Percent,66));
        summary.Controls.Add(brief,0,0);summary.Controls.Add(cards,0,1);body.Controls.Add(summary,0,2);
        Action scaleHome=()=>{
            body.SuspendLayout();
            int row=1;
            foreach(int height in new[]{76,208,48,0,72}){
                if(height!=0)body.RowStyles[row].Height=UiTheme.Px(this,height);
                row++;
            }
            foreach(var grid in new[]{alerts,cards,brief})
                for(int i=1;i<grid.ColumnCount;i+=2)grid.ColumnStyles[i].Width=UiTheme.Px(this,12);
            body.ResumeLayout(true);
        };
        Load+=(o,e)=>scaleHome();DpiChanged+=(o,e)=>BeginInvoke(scaleHome);

        var bar=Grid(7);bar.AutoSize=false;bar.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        homeScope=Choice(ProblemCard.Categories);
        homeScope.Name="homeScope";homeScope.Width=112;homeScope.AccessibleName="首页问题分类";
        homeScope.SelectedIndexChanged+=(o,e)=>RefreshHome(true);
        bar.Controls.Add(homeScope,0,0);
        historyCount.Margin=new Padding(10,0,0,0);bar.Controls.Add(historyCount,1,0);
        var archive=new FlatActionButton{Text="查看全部历史  →",Variant=ActionStyle.Ghost,Width=118,Height=32,Anchor=AnchorStyles.Right,Margin=Padding.Empty};
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var problems=new FlatActionButton{Text="最近问题",Name="recentProblems",Variant=ActionStyle.Primary,Width=94,Height=32,Anchor=AnchorStyles.Right,Margin=Padding.Empty};
        problems.Click+=(o,e)=>OpenHomeProblem(null);
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var open=Command("打开故障包",()=>ImportPackage(this));open.Name="importIssue";open.Anchor=AnchorStyles.Right;
        bar.Controls.Add(open,2,0);bar.Controls.Add(problems,3,0);
        archive.Click+=(o,e)=>Navigate(5);bar.Controls.Add(archive,4,0);bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var monitor=Command("后台占用",()=>{using(var view=MonitorWindow()){FadeIn(view);view.ShowDialog(this);}});
        monitor.Name="openSelfMonitor";bar.Controls.Add(monitor,5,0);bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        riskButton=Command("风险趋势",()=>{
            using(var dialog=RiskWindow(Tracking.Folder,trendLines,riskLines)){
                if(dialog.ShowDialog(this)==DialogResult.OK)OpenHomeProblem(null);
                RiskCaption();
            }
        });
        riskButton.Name="openRisk";bar.Controls.Add(riskButton,6,0);body.Controls.Add(bar,0,3);
        var history=new RoundedPanel{Dock=DockStyle.Fill,Padding=new Padding(5),Margin=Padding.Empty};
        for(int i=rows.Length-1;i>=0;i--){
            var row=new IncidentButton{Dock=DockStyle.Top,Height=46,Visible=false,TabIndex=i};
            row.Click+=(o,e)=>{if(row.Path!=null)ReadReport(row.Path,false);else OpenHomeProblem(row.Tag as string);};
            rows[i]=row;recentList.Controls.Add(row);
        }
        history.Controls.Add(recentList);history.Controls.Add(historyEmpty);historyEmpty.BringToFront();body.Controls.Add(history,0,4);

        var quick=new RoundedPanel{Dock=DockStyle.Fill,Margin=new Padding(0,12,0,0),Padding=new Padding(14,4,14,4)};
        var foot=Grid(6);foot.AutoSize=false;foot.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        for(int i=0;i<6;i++)foot.ColumnStyles.Add(i==2?new ColumnStyle(SizeType.Percent,100):new ColumnStyle(SizeType.AutoSize));
        var label=Heading("本地报告",9.5f,charcoal);label.Margin=new Padding(0,0,10,0);foot.Controls.Add(label,0,0);
        category.DropDownStyle=ComboBoxStyle.DropDownList;category.Width=108;category.Anchor=AnchorStyles.Left;
        category.Items.AddRange(new[]{"软件故障","整机异常中断","自动卡顿"});category.SelectedIndex=0;
        incidents.DropDownStyle=ComboBoxStyle.DropDownList;incidents.Anchor=AnchorStyles.Left|AnchorStyles.Right;
        incidents.DropDownWidth=480;category.AccessibleName="报告分类";incidents.AccessibleName="本地报告";
        foot.Controls.Add(category,1,0);foot.Controls.Add(incidents,2,0);
        report.Text="打开";networkReport.Text="网络诊断";currentReport.Text="当前运行报告";
        report.Width=58;networkReport.Width=84;currentReport.Width=110;
        int column=3;
        foreach(var button in new[]{report,networkReport,currentReport}){
            button.Height=32;button.Anchor=AnchorStyles.Right;button.Margin=new Padding(8,0,0,0);
            foot.Controls.Add(button,column++,0);
        }
        quick.Controls.Add(foot);body.Controls.Add(quick,0,5);
    }
    void BuildSurface(){
        status=new Label();detail=new Label();sensors=new Label();
        action=new FlatActionButton();startup=new FlatActionButton();report=new FlatActionButton();
        incidents=new ComboBox();
        category=new ComboBox();
        sensorSearch=new TextBox();
        matchCount=new Label();
        currentReport=new FlatActionButton();networkReport=new FlatActionButton();
        readings=new SensorList();
        healthSummary=new OverviewBanner{Health=true};latestIncident=new OverviewBanner();
        cpuCard=new OverviewMetric("CPU 温度",0);gpuCard=new OverviewMetric("GPU 温度",1);countCard=new OverviewMetric("采样指标",2);
        historyCount=new Label{AutoSize=true,Anchor=AnchorStyles.Left,Font=UiTheme.Type(11.5f),ForeColor=muted};
        recentList=new Panel{Dock=DockStyle.Fill,AutoScroll=true};
        emptySensors=new Label();
        historyEmpty=new Label{Text="还没有已记录的异常。",TextAlign=ContentAlignment.MiddleCenter,Dock=DockStyle.Fill};
        rail=new Panel{Dock=DockStyle.Left,Width=204};
        header=new Panel{Dock=DockStyle.Top,Height=58};
        stage=new Panel{Dock=DockStyle.Fill};
        stageTitle=new Label();stageSub=new Label();sampleState=new Label();
        serviceDot=new PillLabel{AutoSize=false};
        serviceCard=new RoundedPanel();
        mode=new FlatActionButton();
        SuspendLayout();
        Text="WhereError";AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        Font=UiTheme.Type(13);ForeColor=charcoal;BackColor=paper;
        ClientSize=new Size(1120,736);MinimumSize=new Size(960,680);StartPosition=FormStartPosition.CenterScreen;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("mark.ico")){
            Icon=new Icon(stream,32,32);
        }
        var body=Grid(1);body.AutoSize=false;body.Padding=new Padding(24,18,24,18);
        var sensorsPage=Grid(1);sensorsPage.AutoSize=false;sensorsPage.Padding=body.Padding;
        sensorsPage.RowStyles.Add(new RowStyle(SizeType.AutoSize));sensorsPage.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        sensorsPage.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        BuildShell(body,sensorsPage);
        BuildOverview(body);
        var filters=Grid(4);filters.Margin=new Padding(0,0,0,10);
        filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        for(int i=0;i<3;i++)filters.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        sensors.AutoSize=true;sensors.Anchor=AnchorStyles.Left;sensors.ForeColor=muted;filters.Controls.Add(sensors,0,0);
        filters.Controls.Add(Heading("搜索",9,muted),1,0);
        sensorSearch.Name="sensorSearch";sensorSearch.AccessibleName="搜索指标或设备";sensorSearch.Width=215;filters.Controls.Add(sensorSearch,2,0);
        matchCount.AutoSize=true;matchCount.Anchor=AnchorStyles.Right;matchCount.ForeColor=muted;matchCount.Text="0 / 0 项";filters.Controls.Add(matchCount,3,0);
        sensorSearch.TextChanged+=(o,e)=>RenderReadings();
        sensorSearch.KeyDown+=(o,e)=>{if(e.KeyCode==Keys.Escape){sensorSearch.Clear();e.SuppressKeyPress=true;}};
        sensorsPage.Controls.Add(filters,0,0);
        var chips=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,Margin=new Padding(0,0,0,10)};
        foreach(string name in new[]{"全部分类"}.Concat(SensorIndex.Categories)){
            var chip=new CategoryChip{Text=name,Name="filter"+name,Height=30,Width=Math.Max(53,name.Length*14+22),Selected=name==sensorScope,Margin=new Padding(0,0,6,4)};
            chip.Click+=(o,e)=>{
                sensorScope=chip.Text;
                foreach(CategoryChip btn in chips.Controls){btn.Selected=btn==chip;btn.Invalidate();}
                RenderReadings();
            };
            chips.Controls.Add(chip);
        }
        sensorsPage.Controls.Add(chips,0,1);
        readings.Name="sensorReadings";readings.AccessibleName="传感器读数";
        Action explain=()=>{var item=readings.SelectedItem as SensorList.Reading;if(item!=null)MetricGuide.Show(this,item.key);};
        readings.MouseDoubleClick+=(o,e)=>{if(readings.IndexFromPoint(e.Location)>=0)explain();};
        readings.KeyDown+=(o,e)=>{if(e.KeyCode==Keys.Enter){explain();e.SuppressKeyPress=true;}};
        var sensorPanel=new RoundedPanel{Dock=DockStyle.Fill,Margin=Padding.Empty,Padding=new Padding(6)};
        sensorPanel.Controls.Add(readings);emptySensors.Dock=DockStyle.Fill;emptySensors.ForeColor=muted;
        emptySensors.TextAlign=ContentAlignment.MiddleCenter;emptySensors.Visible=false;sensorPanel.Controls.Add(emptySensors);emptySensors.BringToFront();
        sensorPanel.Controls.Add(new SensorHeader{Dock=DockStyle.Top,Height=34});
        sensorsPage.Controls.Add(sensorPanel,0,2);
        action.Click+=(o,e)=>Change(!installed || !App.HasSensors()?"install":running?"stop":"start");startup.Click+=(o,e)=>Change(App.Automatic()?"disable":"enable");
        currentReport.Click+=(o,e)=>ReadReport(CurrentPath,true);
        networkReport.Click+=(o,e)=>ReadReport(NetworkPath,true);
        report.Click+=(o,e)=>{if(incidents.SelectedIndex>=0 && incidents.SelectedIndex<reportPaths.Length)ReadReport(reportPaths[incidents.SelectedIndex],false);};
        category.SelectedIndexChanged+=(o,e)=>{nextCatalog=DateTime.MinValue;UpdateView();};
        ApplyTheme();Navigate(0);
        ResumeLayout(true);
    }
}

