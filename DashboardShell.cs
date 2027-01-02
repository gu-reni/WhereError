using System;
using System.Drawing;
using System.Windows.Forms;

internal sealed partial class Dashboard {
    internal UiTheme Theme=UiTheme.LightMode;
    Panel rail;
    Panel header;
    Panel stage;
    Label stageTitle,stageSub,sampleState;
    PillLabel serviceDot;
    RoundedPanel serviceCard;
    readonly NavButton[] navigation=new NavButton[6];
    FlatActionButton mode;
    readonly string[] titles={"运行概览","健康检查","传感器","卡顿诊断","游戏与修复追踪","历史报告"};
    readonly string[] summaries={"","检查后台采样状态、内存趋势、存储健康及设备异常",
        "按分类与中英文关键字检索实时读数，双击可查看说明","打开卡顿记录，查看原因分析、现场证据和故障曲线",
        "按修复时间对比卡顿窗口占比，验证优化效果","按日期或相似故障查找软件、卡顿和整机中断报告"};
    Control homePage,sensorPage,archivePage;
    int currentPage;

    static Label RailText(string text,int x,int y,float size,bool bold=false,bool latin=false){
        return new Label{Text=text,Location=new Point(x,y),AutoSize=true,Font=UiTheme.Type(size,bold,latin),
            ForeColor=bold?UiTheme.LightMode.SidebarTextActive:UiTheme.LightMode.SidebarSub};
    }
    void BuildShell(Control home,Control sensorsView){
        homePage=home;sensorPage=sensorsView;
        Controls.Add(stage);Controls.Add(header);Controls.Add(rail);
        rail.Controls.Add(new BrandMark{Bounds=new Rectangle(22,22,30,30)});
        rail.Controls.Add(RailText("WhereError",61,17,16.5f,true,true));
        rail.Controls.Add(RailText("Windows 诊断助手",62,39,11,false,true));
        rail.Controls.Add(RailText("监控",22,78,11));
        rail.Controls.Add(RailText("诊断与归档",22,241,11));
        var icons=new[]{UiIcon.Home,UiIcon.Health,UiIcon.Sensors,UiIcon.Stutter,UiIcon.Games,UiIcon.History};
        for(int i=0;i<navigation.Length;i++){
            int page=i;
            var item=new NavButton{Text=i==4?"游戏与修复":titles[i],Glyph=icons[i],TabIndex=i,
                Bounds=new Rectangle(0,102+40*i+(i>=3?43:0),204,37)};
            item.Click+=(o,e)=>{
                if(page==1 || page==4)OpenTools(page==1?0:4);
                else Navigate(page);
            };
            navigation[i]=item;rail.Controls.Add(item);
        }
        var calendar=new NavButton{Text="稳定性日历",Glyph=UiIcon.History,Name="openInsights",Bounds=new Rectangle(0,385,204,37)};
        calendar.Click+=(o,e)=>OpenInsights();rail.Controls.Add(calendar);
        var check=new NavButton{Text="电脑体检",Name="openCheck",Glyph=UiIcon.Health,Bounds=new Rectangle(0,425,204,37)};
        check.Click+=(o,e)=>{using(var win=CheckWindow()){FadeIn(win);win.ShowDialog(this);}};
        rail.Controls.Add(check);
        var clinic=new NavButton{Text="应用档案与复测",Name="openClinic",Glyph=UiIcon.Search,Bounds=new Rectangle(0,465,204,37)};
        clinic.Click+=(o,e)=>OpenClinic();rail.Controls.Add(clinic);
        var foot=new Panel{Height=170,Dock=DockStyle.Bottom};
        rail.Controls.Add(foot);
        Action positionClinic=()=>clinic.Visible=foot.Top>=clinic.Bottom;
        foot.LocationChanged+=(o,e)=>positionClinic();positionClinic();
        foot.Controls.Add(new Panel{Height=1,Dock=DockStyle.Top,Name="divider"});
        serviceCard.Bounds=new Rectangle(12,14,180,62);
        serviceDot.Bounds=new Rectangle(12,16,9,9);
        status.Bounds=new Rectangle(27,9,150,22);status.Font=UiTheme.Type(12,true);
        status.TextAlign=ContentAlignment.MiddleLeft;status.AutoEllipsis=true;
        sampleState.Bounds=new Rectangle(10,33,166,20);sampleState.Font=UiTheme.Type(11.5f);
        serviceCard.Controls.AddRange(new Control[]{serviceDot,status,sampleState});foot.Controls.Add(serviceCard);
        startup.Bounds=new Rectangle(12,84,180,32);startup.Variant=ActionStyle.Ghost;
        foot.Controls.Add(startup);
        mode.Bounds=new Rectangle(12,124,180,32);mode.Variant=ActionStyle.Ghost;
        mode.Click+=(o,e)=>{Theme=Theme.Dark?UiTheme.LightMode:UiTheme.DarkMode;ApplyTheme();};
        foot.Controls.Add(mode);

        header.Width=ClientSize.Width-rail.Width;
        stageTitle.Bounds=new Rectangle(22,7,header.Width-442,24);stageTitle.Font=UiTheme.Type(16,true);
        stageSub.Bounds=new Rectangle(22,32,header.Width-442,20);stageSub.Font=UiTheme.Type(11.5f);
        stageTitle.Anchor=stageSub.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top;
        stageSub.AutoEllipsis=true;
        var review=new FlatActionButton{Text=RecentReview.Title,Name="recentReview",Glyph=UiIcon.History};
        review.Click+=(o,e)=>ReviewRecent();
        review.Bounds=new Rectangle(header.Width-400,12,124,34);
        var diagnose=new FlatActionButton{Text="按症状诊断",Glyph=UiIcon.Search};
        diagnose.Click+=(o,e)=>OpenTools(1);
        diagnose.Bounds=new Rectangle(header.Width-268,12,116,34);
        action.Bounds=new Rectangle(header.Width-144,12,120,34);action.Variant=ActionStyle.Primary;
        review.Anchor=diagnose.Anchor=action.Anchor=AnchorStyles.Top|AnchorStyles.Right;
        header.Controls.AddRange(new Control[]{stageTitle,stageSub,review,diagnose,action,new Panel{Dock=DockStyle.Bottom,Height=1}});
        home.Visible=sensorsView.Visible=tabs.Visible=false;
        stage.Controls.AddRange(new Control[]{home,sensorsView,tabs});
        BuildTools();
        switchPage=showSensors=>Navigate(showSensors?2:0);
    }

    void Navigate(int page,string root=null){
        Control target;
        if(page==3 || page==5){
            try{
                target=page==3?BuildDiagnosis(root):BuildArchive(root);
                float scale=UiTheme.Scale(this);
                if(scale!=1)target.Scale(new SizeF(scale,scale));
                PaintPage(target);
            }catch(Exception ex){MessageBox.Show(this,ex.Message,"读取报告失败");return;}
            if(archivePage!=null)archivePage.Dispose();
            target.Visible=false;archivePage=target;stage.Controls.Add(target);
        }else target=page==0?homePage:page==2?sensorPage:tabs;
        stage.SuspendLayout();
        foreach(Control child in stage.Controls)child.Visible=child==target;
        target.BringToFront();
        stage.ResumeLayout(true);
        if(target==tabs){
            ShowToolHeading();
            if(tabs.SelectedIndex==0)refreshHealth();
        }else SetHeading(page,titles[page],summaries[page]);
        if(page==0)UpdateOverview();
        if(page==2)RenderReadings();
    }
    void ShowToolHeading(){
        int i=tabs.SelectedIndex;
        if(i<0)return;
        string sub=i==0?summaries[1]:i==1?"选择问题和发生时间，查看前后 10 分钟的证据":
            i==2?"查看系统事件和驱动版本变化":i==3?"短时间提高采样频率，或解析本机转储文件":summaries[i];
        SetHeading(i==4?4:1,tabs.SelectedTab.Text,sub);
    }
    void SetHeading(int page,string title,string sub){
        currentPage=page;stageTitle.Text=title;stageSub.Text=sub;
        if(page==0 && homeScope!=null)RefreshHome(false);
        for(int i=0;i<navigation.Length;i++){
            var item=navigation[i];item.Active=i==page;item.Invalidate();
        }
        RefreshShell();
    }
    void RefreshShell(){
        bool fresh=running && lastReading>=Recorder.Boot() && DateTime.UtcNow-lastReading<TimeSpan.FromSeconds(30);
        serviceDot.Fill=fresh?Theme.Online:running?Theme.Badge:Theme.SidebarSub;serviceDot.Invalidate();
        sampleState.Text=!running?"未在采样":!fresh?"等待新采样":"常规采样 5 秒 · "+lastReading.ToLocalTime().ToString("HH:mm:ss");
        if(currentPage==0)stageSub.Text=detail.Visible?status.Text:detail.Text;
    }
    void SetAttention(int count){
        var item=navigation[1];item.Count=count;item.Invalidate();
        item.AccessibleName=count>0?"健康检查，"+count+" 项需关注":"健康检查";
        healthSummary.Attention=count>0;healthSummary.Invalidate();
    }
    void ApplyTheme(){
        var t=Theme;
        BackColor=stage.BackColor=t.CanvasBg;ForeColor=t.TextPrimary;
        rail.BackColor=t.SidebarBg;
        mode.Parent.Controls["divider"].BackColor=UiTheme.Over(t.SidebarHover,t.SidebarBg);
        serviceCard.BackColor=UiTheme.Over(t.SidebarHover,t.SidebarBg);
        serviceCard.Edge=UiTheme.Over(t.SidebarHover,serviceCard.BackColor);
        status.ForeColor=t.SidebarTextActive;sampleState.ForeColor=t.SidebarText;
        mode.Text=t.Dark?"切换亮色模式":"切换暗色模式";mode.Glyph=t.Dark?UiIcon.Sun:UiIcon.Moon;
        header.BackColor=t.Surface;stageSub.ForeColor=t.TextMuted;
        foreach(Control child in header.Controls)if(child is Panel)child.BackColor=UiTheme.Over(t.Border,t.Surface);
        foreach(Control page in stage.Controls)PaintPage(page);
        SetAttention(navigation[1].Count);RefreshShell();Invalidate(true);
    }
    void PaintPage(Control c){
        var t=Theme;
        var diagnosis=c as DiagnosisView;
        if(diagnosis!=null){diagnosis.Apply();return;}
        var card=c as RoundedPanel;
        if(card!=null)card.Edge=t.Border;
        if(c is TabPage || c.Parent==stage || c.Parent==null)c.BackColor=t.CanvasBg;
        else if(card!=null || c is RecordList || c is TextBox || c is ComboBox ||
            (c.Parent is TabPage && c.GetType()==typeof(Panel)))c.BackColor=t.Surface;
        if(c is ComboBox)((ComboBox)c).FlatStyle=FlatStyle.Flat;
        if(c is Label){
            bool secondary=c.ForeColor==muted || c.ForeColor==UiTheme.DarkMode.TextMuted || c==detail;
            c.ForeColor=secondary?t.TextMuted:t.TextPrimary;
            if(c==emptySensors)c.BackColor=t.Surface;
        }else c.ForeColor=t.TextPrimary;
        foreach(Control child in c.Controls)PaintPage(child);
    }
}
