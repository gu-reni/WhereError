using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

internal sealed partial class Dashboard {
    static readonly Color paper=Color.FromArgb(246,248,245);
    static readonly Color charcoal=Color.FromArgb(24,47,49);
    static readonly Color muted=Color.FromArgb(77,97,94);

    readonly Label cpuValue=new Label(),gpuValue=new Label(),countValue=new Label();
    readonly Button latestIncident=new Button();
    string latestIncidentPath;
    Icon trayMark;

    static Label Heading(string value,float points,Color color){
        return new Label{Text=value,AutoSize=true,ForeColor=color,Font=new Font("Microsoft YaHei UI",points,FontStyle.Bold),Margin=Padding.Empty,Anchor=AnchorStyles.Left};
    }
    static TableLayoutPanel Grid(int columns){
        return new TableLayoutPanel{ColumnCount=columns,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Fill,Margin=Padding.Empty,Padding=Padding.Empty};
    }
    static void StyleButton(Button button,bool primary){
        button.AutoSize=true;button.AutoSizeMode=AutoSizeMode.GrowAndShrink;button.FlatStyle=FlatStyle.Flat;
        button.Padding=new Padding(11,4,11,4);button.Margin=new Padding(0,0,8,0);
        button.BackColor=primary?charcoal:Color.White;button.ForeColor=primary?Color.White:charcoal;
        button.FlatAppearance.BorderColor=primary?charcoal:Color.FromArgb(186,202,195);
    }
    static void Metric(TableLayoutPanel strip,int column,string title,Label reading){
        var stack=Grid(1);stack.Padding=new Padding(16,8,8,9);stack.BackColor=column==2?Color.FromArgb(224,235,221):Color.White;
        stack.Controls.Add(Heading(title,9,muted),0,0);
        reading.Text="—";reading.AutoSize=true;reading.Font=new Font("Segoe UI",18,FontStyle.Bold);reading.ForeColor=charcoal;
        reading.Margin=Padding.Empty;stack.Controls.Add(reading,0,1);strip.Controls.Add(stack,column,0);
    }
    void BuildSurface(){
        SuspendLayout();
        Text="WhereError";AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        Font=new Font("Microsoft YaHei UI",10);ForeColor=charcoal;BackColor=paper;
        ClientSize=new Size(720,705);MinimumSize=new Size(550,535);StartPosition=FormStartPosition.CenterScreen;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("mark.ico")){
            Icon=new Icon(stream,32,32);
        }
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("mark.ico")){
            trayMark=new Icon(stream,SystemInformation.SmallIconSize);
        }
        var layout=Grid(1);layout.AutoSize=false;layout.RowCount=2;
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        Controls.Add(layout);
        var header=Grid(2);header.BackColor=charcoal;header.Padding=new Padding(22,14,22,16);
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("mark.ico"))
        using(var mark=new Icon(stream,128,128)){
            var logo=new PictureBox{Image=mark.ToBitmap(),SizeMode=PictureBoxSizeMode.Zoom,Size=new Size(44,44),Margin=new Padding(0,0,12,0),Anchor=AnchorStyles.Left};
            logo.Disposed+=(sender,e)=>logo.Image.Dispose();header.Controls.Add(logo,0,0);
        }
        var name=new Label{Text="WhereError",Font=new Font("Segoe UI",20,FontStyle.Bold),AutoSize=true,ForeColor=Color.White,Anchor=AnchorStyles.Left,Margin=Padding.Empty};header.Controls.Add(name,1,0);
        layout.Controls.Add(header,0,0);

        var body=Grid(1);body.AutoSize=false;body.Padding=new Padding(22,14,22,14);layout.Controls.Add(body,0,1);
        for(int i=0;i<9;i++)body.RowStyles.Add(i==6?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.AutoSize));
        var stateBar=Grid(2);stateBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));stateBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        status.AutoSize=true;status.Font=new Font(Font.FontFamily,15,FontStyle.Bold);status.Anchor=AnchorStyles.Left;status.Margin=Padding.Empty;
        stateBar.Controls.Add(status,0,0);
        var actions=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=Padding.Empty,Anchor=AnchorStyles.Right};
        StyleButton(action,true);StyleButton(startup,false);startup.Margin=Padding.Empty;
        actions.Controls.Add(action);actions.Controls.Add(startup);stateBar.Controls.Add(actions,1,0);body.Controls.Add(stateBar,0,0);
        detail.AutoSize=true;detail.Dock=DockStyle.Fill;detail.ForeColor=muted;detail.Margin=new Padding(0,5,0,13);body.Controls.Add(detail,0,1);
        StyleButton(latestIncident,false);latestIncident.Text="最近一次异常　暂无记录";latestIncident.Enabled=false;
        latestIncident.Dock=DockStyle.Fill;latestIncident.TextAlign=ContentAlignment.MiddleLeft;latestIncident.Margin=new Padding(0,0,0,10);
        latestIncident.Click+=(o,e)=>{if(latestIncidentPath!=null)ReadReport(latestIncidentPath,false);};
        body.Controls.Add(latestIncident,0,2);
        var strip=Grid(3);strip.CellBorderStyle=TableLayoutPanelCellBorderStyle.Single;strip.BackColor=Color.FromArgb(217,226,217);
        foreach(int percent in new[]{36,36,28})strip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,percent));
        Metric(strip,0,"CPU 温度",cpuValue);Metric(strip,1,"GPU 温度",gpuValue);Metric(strip,2,"采样指标",countValue);body.Controls.Add(strip,0,3);
        var listHeading=Grid(2);listHeading.Margin=new Padding(0,12,0,4);listHeading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));listHeading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        listHeading.Controls.Add(Heading("传感器读数",12,charcoal),0,0);
        sensors.AutoSize=true;sensors.Anchor=AnchorStyles.Right;sensors.ForeColor=muted;listHeading.Controls.Add(sensors,1,0);body.Controls.Add(listHeading,0,4);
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
        body.Controls.Add(filters,0,5);
        readings.Dock=DockStyle.Fill;readings.Margin=Padding.Empty;readings.BorderStyle=BorderStyle.FixedSingle;readings.BackColor=Color.White;
        readings.ForeColor=charcoal;readings.HeaderStyle=ColumnHeaderStyle.Nonclickable;
        readings.Name="sensorReadings";readings.ShowItemToolTips=true;
        readings.Columns.Add("指标 / 设备");readings.Columns.Add("最近读数",125,HorizontalAlignment.Right);
        readings.SizeChanged+=(o,e)=>{int width=readings.ClientSize.Width-SystemInformation.VerticalScrollBarWidth-4;
            int valueWidth=Math.Max(80,width/4);readings.Columns[1].Width=valueWidth;readings.Columns[0].Width=Math.Max(100,width-valueWidth);};
        body.Controls.Add(readings,0,6);
        var reportBar=Grid(4);reportBar.Margin=new Padding(0,10,0,6);reportBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));reportBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));reportBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        reportBar.Controls.Add(Heading("本地报告",12,charcoal),0,0);
        StyleButton(networkReport,false);networkReport.Text="网络诊断";reportBar.Controls.Add(networkReport,1,0);
        var markButton=new Button{Text="卡顿记录"};StyleButton(markButton,false);markButton.Click+=(o,e)=>{category.SelectedIndex=2;if(report.Enabled && incidents.SelectedIndex>=0)ReadReport(reportPaths[incidents.SelectedIndex],false); };reportBar.Controls.Add(markButton,3,0);
        StyleButton(currentReport,false);currentReport.Text="当前运行报告";reportBar.Controls.Add(currentReport,2,0);body.Controls.Add(reportBar,0,7);
        var foot=Grid(3);foot.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));foot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));foot.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        category.DropDownStyle=ComboBoxStyle.DropDownList;category.Width=104;category.Items.AddRange(new[]{"软件故障","整机异常中断","自动卡顿"});category.SelectedIndex=0;foot.Controls.Add(category,0,0);
        incidents.DropDownStyle=ComboBoxStyle.DropDownList;incidents.Dock=DockStyle.Top;incidents.Margin=new Padding(0,3,8,0);
        StyleButton(report,false);report.Text="查看";report.Margin=Padding.Empty;foot.Controls.Add(incidents,1,0);foot.Controls.Add(report,2,0);body.Controls.Add(foot,0,8);
        action.Click+=(o,e)=>Change(!installed || !App.HasSensors()?"install":running?"stop":"start");startup.Click+=(o,e)=>Change(App.Automatic()?"disable":"enable");
        currentReport.Click+=(o,e)=>ReadReport(CurrentPath,true);
        networkReport.Click+=(o,e)=>ReadReport(NetworkPath,true);
        report.Click+=(o,e)=>{if(incidents.SelectedIndex>=0 && incidents.SelectedIndex<reportPaths.Length)ReadReport(reportPaths[incidents.SelectedIndex],false);};
        category.SelectedIndexChanged+=(o,e)=>{nextCatalog=DateTime.MinValue;UpdateView();};
        ResumeLayout(true);
    }
}

