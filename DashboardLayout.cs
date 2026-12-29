using System.Linq;
using System.IO;
using System.Diagnostics;
using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

internal sealed partial class Dashboard {
    static readonly Color paper=Color.FromArgb(241,245,249);
    static readonly Color charcoal=Color.FromArgb(22,42,64);
    static readonly Color muted=Color.FromArgb(72,92,113);

    readonly Label cpuValue=new Label(),gpuValue=new Label(),countValue=new Label();
    void ShowArchive(string root=null){
        string dir=root??Recorder.DefaultRoot;
        using(var window=new Form{Text="历史报告 · WhereError",StartPosition=FormStartPosition.CenterParent,Width=910,Height=610,Font=Font,Padding=new Padding(16),BackColor=paper})
        using(var tree=new TreeView{Dock=DockStyle.Fill,HideSelection=false,FullRowSelect=true,BorderStyle=BorderStyle.None,ItemHeight=30,ForeColor=charcoal}){
            var search=new TextBox{Width=200,Margin=new Padding(6,6,12,0),AccessibleName="搜索历史报告"};
            var groupBy=Choice("按日期","按相似故障");
            var bar=Toolbar();
            bar.Controls.Add(groupBy);bar.Controls.Add(Heading("搜索",10,muted));bar.Controls.Add(search);
            var rows=ReportFiles.Reports(dir).Select(p=>new {path=p,title=FaultChart.ArchiveCaption(p)}).OrderByDescending(r=>r.title,StringComparer.Ordinal).ToArray();
            Action render=()=>{
                tree.BeginUpdate();tree.Nodes.Clear();
                var matched=rows.Where(r=>r.title.IndexOf(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0 && File.Exists(r.path));
                if(groupBy.SelectedIndex==0){
                    foreach(var month in matched.GroupBy(r=>r.title.Length>=7?r.title.Substring(0,7):"日期未知")){
                        var parent=tree.Nodes.Add(month.Key+"（"+month.Count()+" 份）");
                        foreach(var day in month.GroupBy(r=>r.title.Length>=10?r.title.Substring(0,10):"日期未知")){
                            var group=parent.Nodes.Add(day.Key+"（"+day.Count()+" 份）");
                            foreach(var row in day)group.Nodes.Add(row.title).Tag=row.path;
                        }
                    }
                }else{
                    foreach(var set in matched.GroupBy(r=>r.title.Length>20?r.title.Substring(20).Replace(" · 当日汇总",""):r.title)){
                        var group=tree.Nodes.Add(set.Key+"（"+set.Count()+" 份）");
                        foreach(var item in set)group.Nodes.Add(item.title).Tag=item.path;
                    }
                }
                if(tree.Nodes.Count==0)tree.Nodes.Add("没有匹配的历史报告");
                else if(search.Text.Length>0)tree.ExpandAll();
                else{tree.Nodes[0].Expand();if(tree.Nodes[0].Nodes.Count>0)tree.Nodes[0].Nodes[0].Expand();}
                tree.EndUpdate();
            };
            search.TextChanged+=(o,e)=>render();groupBy.SelectedIndexChanged+=(o,e)=>render();
            Action open=()=>{var node=tree.SelectedNode;if(node!=null && node.Tag is string)ReadReport((string)node.Tag,false);};
            tree.NodeMouseDoubleClick+=(o,e)=>{tree.SelectedNode=e.Node;open();};
            tree.KeyDown+=(o,e)=>{if(e.KeyCode==Keys.Enter){open();e.Handled=true;}};
            bar.Controls.Add(Command("打开报告",open,true));
            if(root==null)bar.Controls.Add(Command("清理旧报告…",()=>{Cleanup(window);render();nextCatalog=DateTime.MinValue;UpdateView();}));
            window.Controls.Add(tree);window.Controls.Add(bar);render();window.ShowDialog(this);
        }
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
    readonly Button latestIncident=new Button();
    string latestIncidentPath;
    readonly Label emptySensors=new Label();
    readonly ListView recentList=new ListView{View=View.Details,FullRowSelect=true,MultiSelect=false,HeaderStyle=ColumnHeaderStyle.None,BorderStyle=BorderStyle.None,Dock=DockStyle.Fill};
    readonly Label historyEmpty=new Label{Text="还没有已记录的异常。",TextAlign=ContentAlignment.MiddleCenter,Dock=DockStyle.Fill};
    Action<bool> switchPage;
    Icon trayMark;

    static Label Heading(string value,float points,Color color){
        return new Label{Text=value,AutoSize=true,ForeColor=color,Font=new Font("Microsoft YaHei UI",points,FontStyle.Bold),Margin=Padding.Empty,Anchor=AnchorStyles.Left};
    }
    static TableLayoutPanel Grid(int columns){
        return new TableLayoutPanel{ColumnCount=columns,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Fill,Margin=Padding.Empty,Padding=Padding.Empty};
    }
    static void StyleButton(Button button,bool primary){
        button.AutoSize=true;button.AutoSizeMode=AutoSizeMode.GrowAndShrink;button.FlatStyle=FlatStyle.Flat;
        button.Padding=new Padding(10,3,10,3);button.Margin=new Padding(0,0,8,0);
        button.BackColor=primary?accent:Color.White;button.ForeColor=primary?Color.White:charcoal;
        button.FlatAppearance.BorderColor=primary?accent:Color.FromArgb(202,214,226);
        button.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(0,85,81):Color.FromArgb(225,239,247);
    }
    static void Metric(TableLayoutPanel strip,int column,string title,Label reading){
        var stack=Grid(1);stack.Padding=new Padding(16,8,8,9);stack.BackColor=column==2?Color.FromArgb(222,244,239):Color.White;
        stack.Controls.Add(Heading(title,9,muted),0,0);
        reading.Text="—";reading.AutoSize=true;reading.Font=new Font("Segoe UI",18,FontStyle.Bold);reading.ForeColor=charcoal;
        reading.Margin=Padding.Empty;stack.Controls.Add(reading,0,1);strip.Controls.Add(stack,column,0);
    }
    void BuildSurface(){
        SuspendLayout();
        Text="WhereError";AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        Font=new Font("Microsoft YaHei UI",10);ForeColor=charcoal;BackColor=paper;
        ClientSize=new Size(948,705);MinimumSize=new Size(770,610);StartPosition=FormStartPosition.CenterScreen;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("mark.ico")){
            Icon=new Icon(stream,32,32);
        }
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("mark.ico")){
            trayMark=new Icon(stream,SystemInformation.SmallIconSize);
        }
        var layout=Grid(1);layout.AutoSize=false;layout.RowCount=2;
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        Controls.Add(layout);
        var header=Grid(3);header.BackColor=charcoal;header.Padding=new Padding(24,15,18,15);
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("mark.ico"))
        using(var mark=new Icon(stream,128,128)){
            var logo=new PictureBox{Image=mark.ToBitmap(),SizeMode=PictureBoxSizeMode.Zoom,Size=new Size(32,32),Margin=new Padding(0,0,12,0),Anchor=AnchorStyles.Left};
            logo.Disposed+=(sender,e)=>logo.Image.Dispose();header.Controls.Add(logo,0,0);
        }
        var name=new Label{Text="WhereError",Font=new Font("Segoe UI",16,FontStyle.Bold),AutoSize=true,ForeColor=Color.White,Anchor=AnchorStyles.Left,Margin=Padding.Empty};header.Controls.Add(name,1,0);
        var nav=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=Padding.Empty};
        var overview=new Button{Text="运行概览"};var hardware=new Button{Text="传感器"};
        StyleButton(overview,false);StyleButton(hardware,false);nav.Controls.Add(overview);nav.Controls.Add(hardware);
        nav.Controls.Add(Command("诊断中心",()=>OpenTools(0),true));
        foreach(var shortcut in new[]{Command("游戏档案",()=>OpenTools(4)),Command("历史报告",()=>ShowArchive())}){
            shortcut.BackColor=charcoal;shortcut.ForeColor=Color.White;shortcut.FlatAppearance.MouseOverBackColor=accent;
            shortcut.FlatAppearance.BorderColor=Color.FromArgb(84,105,129);nav.Controls.Add(shortcut);
        }
        header.Controls.Add(nav,2,0);layout.Controls.Add(header,0,0);

        var body=Grid(1);body.AutoSize=false;body.Padding=new Padding(22,14,22,14);layout.Controls.Add(body,0,1);
        var sensorsPage=Grid(1);sensorsPage.AutoSize=false;sensorsPage.Padding=body.Padding;
        var pages=new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty};layout.Controls.Remove(body);layout.Controls.Add(pages,0,1);
        pages.Controls.Add(body);pages.Controls.Add(sensorsPage);
        sensorsPage.RowStyles.Add(new RowStyle(SizeType.AutoSize));sensorsPage.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        sensorsPage.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        switchPage=showSensors=>{
            sensorsPage.Visible=showSensors;body.Visible=!showSensors;
            overview.FlatAppearance.MouseOverBackColor=showSensors?accent:Color.White;hardware.FlatAppearance.MouseOverBackColor=showSensors?Color.White:accent;
            overview.BackColor=showSensors?charcoal:Color.White;overview.ForeColor=showSensors?Color.White:charcoal;
            hardware.BackColor=showSensors?Color.White:charcoal;hardware.ForeColor=showSensors?charcoal:Color.White;
        };
        overview.Click+=(o,e)=>switchPage(false);hardware.Click+=(o,e)=>switchPage(true);switchPage(false);
        for(int i=0;i<8;i++)body.RowStyles.Add(i==5?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.AutoSize));
        var stateBar=Grid(2);stateBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));stateBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        status.AutoSize=true;status.Font=new Font(Font.FontFamily,15,FontStyle.Bold);status.Anchor=AnchorStyles.Left;status.Margin=Padding.Empty;
        stateBar.Controls.Add(status,0,0);
        var actions=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=Padding.Empty,Anchor=AnchorStyles.Right};
        StyleButton(action,true);StyleButton(startup,false);startup.Margin=Padding.Empty;
        actions.Controls.Add(action);actions.Controls.Add(startup);stateBar.Controls.Add(actions,1,0);body.Controls.Add(stateBar,0,0);
        detail.AutoSize=true;detail.Dock=DockStyle.Fill;detail.ForeColor=muted;detail.Margin=new Padding(0,5,0,13);var summary=Grid(1);summary.Controls.Add(detail,0,0);summary.Controls.Add(healthSummary,0,1);
        detail.Margin=new Padding(0,5,0,0);body.Controls.Add(summary,0,1);
        StyleButton(latestIncident,false);latestIncident.Text="最近一次异常　暂无记录";latestIncident.Enabled=false;
        latestIncident.BackColor=Color.FromArgb(228,238,250);latestIncident.ForeColor=Color.FromArgb(27,67,119);latestIncident.Padding=new Padding(12,7,8,7);
        latestIncident.Dock=DockStyle.Fill;latestIncident.TextAlign=ContentAlignment.MiddleLeft;latestIncident.Margin=new Padding(0,0,0,10);
        latestIncident.Click+=(o,e)=>{if(latestIncidentPath!=null)ReadReport(latestIncidentPath,false);};
        body.Controls.Add(latestIncident,0,2);
        var strip=Grid(3);strip.CellBorderStyle=TableLayoutPanelCellBorderStyle.Single;strip.BackColor=Color.FromArgb(217,226,217);
        foreach(int percent in new[]{36,36,28})strip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,percent));
        Metric(strip,0,"CPU 温度",cpuValue);Metric(strip,1,"GPU 温度",gpuValue);Metric(strip,2,"采样指标",countValue);body.Controls.Add(strip,0,3);
        var historyTitle=Heading("近期异常",12,charcoal);historyTitle.Margin=new Padding(0,14,0,6);var historyBar=Grid(2);historyBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));historyBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var archive=Command("按症状诊断",()=>OpenTools(1));archive.Margin=new Padding(0,10,0,8);
        historyBar.Controls.Add(historyTitle,0,0);historyBar.Controls.Add(archive,1,0);body.Controls.Add(historyBar,0,4);
        var rowsHeight=new ImageList{ImageSize=new Size(1,32)};recentList.SmallImageList=rowsHeight;
        recentList.Disposed+=(o,e)=>rowsHeight.Dispose();
        var history=new Panel{BackColor=Color.White,Dock=DockStyle.Fill,Padding=new Padding(10)};
        recentList.Columns.Add("时间",195);recentList.Columns.Add("事件",420);recentList.ForeColor=charcoal;
        recentList.SizeChanged+=(o,e)=>recentList.Columns[1].Width=Math.Max(140,recentList.ClientSize.Width-218);
        recentList.ItemActivate+=(o,e)=>{if(recentList.SelectedItems.Count==1)ReadReport((string)recentList.SelectedItems[0].Tag,false);};
        history.Controls.Add(recentList);history.Controls.Add(historyEmpty);body.Controls.Add(history,0,5);
        var listHeading=Grid(2);listHeading.Margin=new Padding(0,12,0,4);listHeading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));listHeading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        listHeading.Controls.Add(Heading("传感器 · 双击查看指标说明",12,charcoal),0,0);
        sensors.AutoSize=true;sensors.Anchor=AnchorStyles.Right;sensors.ForeColor=muted;listHeading.Controls.Add(sensors,1,0);sensorsPage.Controls.Add(listHeading,0,0);
        var filters=Grid(4);filters.Margin=new Padding(0,0,0,6);
        filters.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));filters.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));filters.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        sensorCategory.Name="sensorCategory";sensorCategory.AccessibleName="硬件分类";sensorCategory.DropDownStyle=ComboBoxStyle.DropDownList;sensorCategory.Width=112;
        sensorCategory.Items.Add("全部分类");sensorCategory.Items.AddRange(SensorIndex.Categories);sensorCategory.SelectedIndex=0;
        filters.Controls.Add(sensorCategory,0,0);filters.Controls.Add(Heading("搜索",9,muted),1,0);
        sensorSearch.Name="sensorSearch";sensorSearch.AccessibleName="搜索指标或设备";sensorSearch.Dock=DockStyle.Fill;filters.Controls.Add(sensorSearch,2,0);
        matchCount.AutoSize=true;matchCount.Anchor=AnchorStyles.Right;matchCount.ForeColor=muted;matchCount.Text="0 / 0 项";filters.Controls.Add(matchCount,3,0);
        sensorSearch.TextChanged+=(o,e)=>RenderReadings();sensorCategory.SelectedIndexChanged+=(o,e)=>RenderReadings();
        sensorSearch.KeyDown+=(o,e)=>{if(e.KeyCode==Keys.Escape){sensorSearch.Clear();e.SuppressKeyPress=true;}};
        sensorsPage.Controls.Add(filters,0,1);
        readings.Dock=DockStyle.Fill;readings.Margin=Padding.Empty;readings.BorderStyle=BorderStyle.FixedSingle;readings.BackColor=Color.White;
        readings.ForeColor=charcoal;readings.HeaderStyle=ColumnHeaderStyle.Nonclickable;
        readings.Name="sensorReadings";readings.ShowItemToolTips=true;
        readings.ItemActivate+=(o,e)=>{if(readings.SelectedItems.Count==1){
            MetricGuide.Show(this,readings.SelectedItems[0].Name);
        }};
        readings.Columns.Add("指标 / 设备");readings.Columns.Add("最近读数",125,HorizontalAlignment.Right);
        readings.SizeChanged+=(o,e)=>{int width=readings.ClientSize.Width-SystemInformation.VerticalScrollBarWidth-4;
            int valueWidth=Math.Max(80,width/4);readings.Columns[1].Width=valueWidth;readings.Columns[0].Width=Math.Max(100,width-valueWidth);};
        var sensorPanel=new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty};
        sensorPanel.Controls.Add(readings);emptySensors.Dock=DockStyle.Fill;emptySensors.BackColor=Color.White;emptySensors.ForeColor=muted;
        emptySensors.TextAlign=ContentAlignment.MiddleCenter;emptySensors.Visible=false;sensorPanel.Controls.Add(emptySensors);emptySensors.BringToFront();
        sensorsPage.Controls.Add(sensorPanel,0,2);
        var reportBar=Grid(4);reportBar.Margin=new Padding(0,10,0,6);reportBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));reportBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));reportBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        reportBar.Controls.Add(Heading("本地报告",12,charcoal),0,0);
        StyleButton(networkReport,false);networkReport.Text="网络诊断";reportBar.Controls.Add(networkReport,1,0);
        var markButton=new Button{Text="卡顿记录"};StyleButton(markButton,false);markButton.Click+=(o,e)=>{category.SelectedIndex=2;if(report.Enabled && incidents.SelectedIndex>=0)ReadReport(reportPaths[incidents.SelectedIndex],false); };reportBar.Controls.Add(markButton,3,0);
        StyleButton(currentReport,false);currentReport.Text="当前运行报告";reportBar.Controls.Add(currentReport,2,0);body.Controls.Add(reportBar,0,6);
        var foot=Grid(3);foot.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));foot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));foot.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        category.DropDownStyle=ComboBoxStyle.DropDownList;category.Width=104;category.Items.AddRange(new[]{"软件故障","整机异常中断","自动卡顿"});category.SelectedIndex=0;foot.Controls.Add(category,0,0);
        incidents.DropDownStyle=ComboBoxStyle.DropDownList;incidents.Dock=DockStyle.Top;incidents.Margin=new Padding(0,3,8,0);
        StyleButton(report,false);report.Text="查看";report.Margin=Padding.Empty;foot.Controls.Add(incidents,1,0);foot.Controls.Add(report,2,0);body.Controls.Add(foot,0,7);
        action.Click+=(o,e)=>Change(!installed || !App.HasSensors()?"install":running?"stop":"start");startup.Click+=(o,e)=>Change(App.Automatic()?"disable":"enable");
        currentReport.Click+=(o,e)=>ReadReport(CurrentPath,true);
        networkReport.Click+=(o,e)=>ReadReport(NetworkPath,true);
        report.Click+=(o,e)=>{if(incidents.SelectedIndex>=0 && incidents.SelectedIndex<reportPaths.Length)ReadReport(reportPaths[incidents.SelectedIndex],false);};
        category.SelectedIndexChanged+=(o,e)=>{nextCatalog=DateTime.MinValue;UpdateView();};
        ResumeLayout(true);
    }
}

