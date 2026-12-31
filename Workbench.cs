using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Dashboard {
    static readonly Color accent=UiTheme.LightMode.AccentTeal;
    static Button Command(string label,Action run,bool primary=false){
        var button=new FlatActionButton{Text=label};
        StyleButton(button,primary);
        button.Click+=(o,e)=>{try{run();}catch(Exception ex){MessageBox.Show(button.FindForm(),ex.Message,"操作未完成");}};
        return button;
    }
    static ComboBox Choice(params string[] choices){
        var box=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=142,Margin=new Padding(0,5,10,4)};
        box.Items.AddRange(choices);if(choices.Length>0)box.SelectedIndex=0;
        return box;
    }
    static DateTimePicker ClockPicker(){
        return new DateTimePicker{Format=DateTimePickerFormat.Custom,CustomFormat="yyyy-MM-dd HH:mm",Width=185,Margin=new Padding(0,5,10,4)};
    }
    static TextBox OutputBox(){
        return new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,BorderStyle=BorderStyle.None,
            BackColor=Color.White,ForeColor=charcoal,Font=new Font("Microsoft YaHei UI",11)};
    }
    static FlowLayoutPanel Toolbar(){
        return new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(0,4,0,12),WrapContents=true};
    }
    static TabPage ToolPage(TabControl tabs,string title,Control content,Control toolbar){
        var page=new TabPage(title){Padding=new Padding(16),BackColor=paper};
        if(content is Sheet)page.Controls.Add(content);
        else{
            var panel=new RoundedPanel{Padding=new Padding(16),BackColor=Color.White,Dock=DockStyle.Fill};
            panel.Controls.Add(content);page.Controls.Add(panel);
        }
        page.Controls.Add(toolbar);tabs.TabPages.Add(page);return page;
    }
    static async void Compute(TextBox output,Func<string> read){
        if(output.Tag!=null)return;
        output.Tag=true;output.Text="正在读取本机记录…";
        try{
            string result=await Task.Run(read);
            if(!output.IsDisposed){output.Text=result;output.Select(0,0);}
        }catch(Exception e){if(!output.IsDisposed)output.Text="读取未完成　"+e.Message;}
        finally{if(!output.IsDisposed)output.Tag=null;}
    }
    void ShowCoverage(){
        var since=DateTime.UtcNow.AddMinutes(-5).Ticks;
        var windows=trend.Where(p=>p.Frame>=since).GroupBy(p=>p.Frame).Select(g=>g.First()).OrderByDescending(p=>p.Frame).ToArray();
        var lines=new List<string>{running?AutoStatus():"记录未运行","近 5 分钟 · "+windows.Length+" 个帧探测窗口","帧探测为间歇采样，未覆盖的时段不能判断是否流畅。"};
        if(windows.Length==0)lines.Add("暂无近期窗口，请等待传感器服务刷新。");
        foreach(var group in windows.GroupBy(p=>p.FrameState))lines.Add(group.Key+"　"+group.Count()+" 个");
        lines.Add("");
        lines.Add("窗口结束时间　采样结果　本轮模式 → 下轮模式");
        foreach(var point in windows){
            var scene=point.Scene;
            string mode=scene==null?"":scene.mode==null?"历史记录":scene.mode+" → "+scene.nextMode;
            lines.Add(new DateTime(point.Frame,DateTimeKind.Utc).ToLocalTime().ToString("HH:mm:ss")+"　"+point.FrameState+"　"+mode+
                (scene==null || string.IsNullOrEmpty(scene.app)?"":" · "+scene.app));
        }
        using(var form=new Form{Width=740,Height=560,Font=Font,Text="采样覆盖与记录自检",StartPosition=FormStartPosition.CenterParent}){
            var details=OutputBox();details.Text=string.Join("\r\n",lines)+"\r\n\r\n"+CheckHealth();
            details.Select(0,0);form.Controls.Add(details);form.ShowDialog(this);
        }
    }
    string CheckHealth(){
        var lines=new List<string>();
        bool fresh=running && lastReading>=Recorder.Boot() && DateTime.UtcNow-lastReading<TimeSpan.FromSeconds(30);
        lines.Add("监控自检　"+(fresh?"日志正常写入":running?"等待日志更新":"后台记录未运行"));
        if(fresh){
            lines.Add("CPU　"+Metrics.Temperature(sensorValues,true)+"　　 GPU　"+Metrics.Temperature(sensorValues,false));
            double value;
            if(sensorValues.TryGetValue("Memory load %",out value))lines.Add((value>=90?"关注　":"")+"物理内存已用 "+value+"%");
            if(sensorValues.TryGetValue("Memory commit %",out value))lines.Add((value>=90?"关注　":"")+"系统提交量占上限 "+value+"%");
            lines.Add("网络记录　"+(File.Exists(NetworkPath) && DateTime.UtcNow-File.GetLastWriteTimeUtc(NetworkPath)<TimeSpan.FromSeconds(45)?"近期已更新":"等待有效探测"));
            lines.Add("自动采样　"+AutoStatus());
            lines.Add("帧探测　"+(frameCheckedAt>DateTime.UtcNow.AddMinutes(-1).Ticks?lastFrameState:"等待窗口完成"));
            try{
                if(File.GetLastWriteTimeUtc(CurrentPath)>DateTime.UtcNow.AddSeconds(-90))
                using(var stream=File.Open(CurrentPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var reader=new StreamReader(stream)){
                    for(int i=0;i<12;i++){
                        var line=reader.ReadLine();
                        if(line==null || line=="最近采样")break;
                        if(line.StartsWith("记录自检　") || line.StartsWith("关注　"))lines.Add(line);
                    }
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        else if(running)lines.Add("关注　近期没有系统记录，请检查后台服务和磁盘空间。");
        foreach(var reading in sensorValues.Where(p=>SensorIndex.Category(p.Key)=="存储" && (p.Key.Contains("Remaining Life") || p.Key.Contains("Percentage Used") || p.Key.Contains("Available Spare"))))
            if(fresh)lines.Add("存储　"+SensorLabels.Name(reading.Key)+"　"+Metrics.Display(reading.Key,reading.Value));
        string cache=Health.Load(Recorder.DefaultRoot,Health.FileName);
        lines.Add("");
        if(cache.Length==0)lines.Add("等待健康检查。首次使用请更新并启动记录服务。");
        else{
            if(DateTime.UtcNow-File.GetLastWriteTimeUtc(Path.Combine(Recorder.DefaultRoot,Health.FileName))>TimeSpan.FromMinutes(3))lines.Add("以下是上次检查结果，可能已过期。");
            lines.AddRange(cache.Split('\n').Select(l=>l.TrimEnd()));
        }
        return string.Join("\r\n\r\n",lines);
    }
    FrameScene latestScene;
    string AutoStatus(){
        return AutoMonitor.Active(latestScene,DateTime.UtcNow.Ticks)?latestScene.automatic+" · "+latestScene.app:"自动监控 · 日常记录";
    }
    string lastFrameState;
    long frameCheckedAt;
    void OverviewHealth(){
        string[] issues=CheckHealth().Split('\n').Where(s=>s.StartsWith("关注　") || s.StartsWith("异常　")).ToArray();
        SetAttention(issues.Length);
        if(issues.Length==0){
            bool cached=File.Exists(Path.Combine(Recorder.DefaultRoot,Health.FileName));
            healthSummary.Set("健康检查",cached?"查看最近检查与数据覆盖":"等待首批检查结果");
            return;
        }
        var parts=issues[0].Substring(3).Trim().Split('　');
        string title=parts.Length>=3?parts[1]:parts[0];
        string note=parts.Length>=3?parts[0].Split('，')[0]+"  "+parts[2]:"查看检查结果与采集状态";
        healthSummary.Set(issues.Length+" 项需关注 · "+title,note);
    }
    readonly TabControl tabs=new TabControl{Dock=DockStyle.Fill,Padding=new Point(12,7)};
    Action refreshHealth;
    void OpenTools(int index){
        if(tabs.Visible && tabs.SelectedIndex!=index){tabs.SelectedIndex=index;return;}
        tabs.SelectedIndex=index;
        Navigate(index==4?4:1);
    }
    void BuildTools(){
        var window=this;
        var bar=Toolbar();
        var health=new HealthSheet(Command("打开故障包…",()=>ImportPackage(window)),Command("重新检查",()=>refreshHealth(),true));
        Action reload=()=>{nextCatalog=DateTime.MinValue;UpdateView();health.ShowData(CheckHealth());};
        refreshHealth=reload;
        bar.Controls.Add(Command("查看传感器",()=>switchPage(true)));
        bar.Controls.Add(Command("全部检查结果",()=>{
            using(var form=new Form{Width=820,Height=620,Font=Font,Text="检查明细",StartPosition=FormStartPosition.CenterParent}){
                var details=OutputBox();details.Text=CheckHealth();details.Select(0,0);form.Controls.Add(details);form.ShowDialog(this);
            }
        }));
        ToolPage(tabs,"健康检查",health,bar);

        var results=OutputBox();var query=Toolbar();var time=ClockPicker();
        time.CustomFormat="yyyy-MM-dd HH:mm:ss";time.Width=206;
        var symptom=Choice("游戏卡顿","突然关机或重启","软件闪退","软件无响应","软件启动失败","网络异常","黑屏后恢复","蓝屏","整机无响应后重启","存储设备异常","硬件错误记录","电脑运行缓慢","USB 设备异常");
        symptom.Width=174;
        var target=new TextBox{Width=142,Margin=new Padding(0,5,10,4),AccessibleName="可选应用进程名"};
        query.Controls.Add(symptom);query.Controls.Add(time);
        query.Controls.Add(new Label{Text="进程名（选填）",AutoSize=true,Margin=new Padding(0,8,0,4)});query.Controls.Add(target);
        query.Controls.Add(Command("分析前后 10 分钟",()=>{
            string what=symptom.Text,app=target.Text;var when=time.Value;
            Compute(results,()=>Tracking.Diagnose(what,when,Recorder.DefaultRoot,app));
        },true));
        results.Text="选择症状和发生时间。可输入进程名（如 TslGame.exe），留空查看所有应用。闪退分析会对比此前 30 天内保存的记录。";
        ToolPage(tabs,"按症状诊断",results,query);

        var timeline=OutputBox();var timeBar=Toolbar();var days=Choice("最近 24 小时","最近 7 天","最近 30 天");
        Action history=()=>{
            var now=DateTime.UtcNow;var start=now.AddDays(-new[]{1,7,30}[days.SelectedIndex]);
            Compute(timeline,()=>Health.Timeline(Recorder.DefaultRoot,start,now));
        };
        timeBar.Controls.Add(days);timeBar.Controls.Add(Command("查看变化",history,true));
        timeBar.Controls.Add(Command("驱动版本",()=>Compute(timeline,()=>{string data=Health.Load(Recorder.DefaultRoot,"drivers.cache");return data.Length==0?"等待驱动快照。":data;})));
        var changePage=ToolPage(tabs,"系统时间线",timeline,timeBar);

        var deep=OutputBox();var deepBar=Toolbar();var duration=Choice("5 分钟","15 分钟","30 分钟");
        deepBar.Controls.Add(duration);
        deepBar.Controls.Add(Command("开始深度诊断",()=>{
            if(!running || !App.HasSensors())throw new IOException("请先更新并启动记录服务。");
            Change("deep"+new[]{5,15,30}[duration.SelectedIndex]);
        },true));
        deepBar.Controls.Add(Command("提前结束",()=>Change("deep0")));
        deepBar.Controls.Add(Command("解析转储…",()=>{
            using(var pick=new OpenFileDialog{Filter="Windows 转储 (*.dmp)|*.dmp",InitialDirectory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Minidump")}){
                if(pick.ShowDialog(window)!=DialogResult.OK)return;
                string file=pick.FileName;Compute(deep,()=>DumpReader.Analyze(file));
            }
        }));
        var deepStatus=new Label{AutoSize=true,Margin=new Padding(4,8,0,0),ForeColor=accent};
        deepBar.Controls.Add(deepStatus);
        deep.Text="已自动监控前台游戏和持续渲染的应用，不要求 GPU 高负载。游戏增强约每 15 秒探测一轮，发现帧异常后约每 9 秒一轮，切换前台后按下一轮结果调整。\r\n\r\n手动深度诊断用于短时间复现问题。下一轮生效，帧探测间隔从约 30 秒缩短到约 9 秒，硬件传感器刷新间隔从 5 秒缩短到 2 秒。到期后由软件自动调整采样频率。\r\n\r\n卡顿记录和游戏档案会保留采样结果。深度模式会记录 DPC 与硬件中断的 CPU 时间占比，可在传感器和故障曲线里查看。蓝屏后可以选择本机 .dmp 文件，按需读取停止码、参数与可用的调用栈。";
        var deepPage=ToolPage(tabs,"深度诊断",deep,deepBar);
        var countdown=new Timer{Interval=2000};
        Action countdownTick=()=>{
            var end=Tracking.DeepUntil();
            deepStatus.Text=!running?"记录未运行":end==DateTime.MinValue?AutoStatus():"深度诊断至 "+end.ToLocalTime().ToString("HH:mm:ss");
        };
        countdown.Tick+=(o,e)=>countdownTick();tabs.Disposed+=(o,e)=>countdown.Dispose();
        var profile=BuildProfiles(tabs);
        Action selected=()=>{
            countdown.Enabled=tabs.Visible && tabs.SelectedTab==deepPage;
            if(countdown.Enabled)countdownTick();
            if(tabs.SelectedTab==changePage && timeline.TextLength==0)history();
            if(tabs.SelectedTab==profile && profile.Tag!=null){var load=(Action)profile.Tag;profile.Tag=null;load();}
        };
        tabs.SelectedIndexChanged+=(o,e)=>{
            selected();
            if(tabs.Visible){ShowToolHeading();if(tabs.SelectedIndex==0)reload();}
        };
        tabs.VisibleChanged+=(o,e)=>selected();
    }
    void ImportPackage(Form owner){
        using(var dialog=new OpenFileDialog{Filter="WhereError 故障包 (*.zip)|*.zip"}){
            if(dialog.ShowDialog(owner)!=DialogResult.OK)return;
            var files=FaultPackage.Import(dialog.FileName);
            if(files.ContainsKey(IssuePackage.FileName)){
                using(var viewer=IssueWindow(files,true))viewer.ShowDialog(owner);
            }else FaultPackage.Preview(owner,null,null,null,null,files);
        }
    }
    TabPage BuildProfiles(TabControl tabs){
        var box=new GameSheet();var bar=Toolbar();var app=Choice();app.Width=150;
        var modeBox=Choice(Tracking.Modes);modeBox.Width=106;
        var pill=new PillLabel{Margin=new Padding(4,8,4,0)};
        string notice="";
        var when=ClockPicker();var statusBox=Choice("待验证","已解决","暂时改善","仍然存在","暂未复现");
        var rounds=new Tracking.Round[0];
        var notes=new Tracking.Mark[0];
        var marks=Choice();marks.Width=200;marks.DropDownWidth=420;marks.AccessibleName="历史变更";
        when.CustomFormat="yyyy-MM-dd HH:mm:ss";
        string action="";
        statusBox.Width=106;when.Width=196;
        Action show=()=>{
            var items=Tracking.Slice(rounds,notes,app.Text,modeBox.Text,when.Value.ToUniversalTime());
            pill.Text=statusBox.Text;pill.Fill=Theme.AccentTealSoft;pill.ForeColor=Theme.AccentTeal;
            box.Set(items,when.Value.ToUniversalTime(),app.Items.Count==0?"尚无可比的前台 DXGI 应用记录。":notice==""?action:notice);
            notice="";
        };
        statusBox.SelectedIndexChanged+=(o,e)=>show();
        modeBox.SelectedIndexChanged+=(o,e)=>show();
        marks.SelectedIndexChanged+=(o,e)=>{
            var mark=marks.SelectedItem as Tracking.Mark;
            action=mark==null?"":mark.action;
            when.Value=mark==null || mark.time<when.MinDate || mark.time>when.MaxDate?DateTime.Now:mark.time;
            statusBox.SelectedItem=mark==null?"待验证":mark.status;
            show();
        };
        Action<DateTime?> reloadMarks=selected=>{
            marks.Items.Clear();marks.Items.Add("新增变更…");
            var list=notes.Where(m=>m.name==app.Text).ToArray();marks.Items.AddRange(list);
            int index=selected.HasValue?Array.FindIndex(list,m=>m.time==selected.Value):0;
            marks.SelectedIndex=list.Length==0?0:index+1;
        };
        app.SelectedIndexChanged+=(o,e)=>{
            var latest=rounds.Where(r=>r.name==app.Text).OrderBy(r=>r.mode==Tracking.Burst).ThenByDescending(r=>r.at).FirstOrDefault();
            if(latest!=null)modeBox.SelectedItem=latest.mode;
            reloadMarks(null);
        };
        when.ValueChanged+=(o,e)=>show();
        Action load=()=>{
            try{
                notes=Tracking.History(Tracking.RepairFile);
                rounds=Tracking.Rounds(Recorder.DefaultRoot).Where(r=>!AutoMonitor.Desktop(r.name) || r.mode==Tracking.Deep).ToArray();app.Items.Clear();
                app.Items.AddRange(rounds.OrderByDescending(r=>r.at).Select(r=>r.name).Distinct().ToArray());
                if(app.Items.Count>0)app.SelectedIndex=0;else show();
            }catch(Exception ex){box.Set(new Tracking.Round[0],DateTime.UtcNow,ex.Message);}
        };
        bar.Controls.Add(app);bar.Controls.Add(modeBox);bar.Controls.Add(marks);bar.Controls.Add(when);bar.Controls.Add(statusBox);
        bar.Controls.Add(Command("保存修复标记",()=>{
            if(app.SelectedIndex<0)return;
            if(when.Value>DateTime.Now)throw new IOException("请选择实际发生的变更时间。");
            Tracking.Repair(app.Text,when.Value,action,statusBox.Text);notes=Tracking.History(Tracking.RepairFile);
            reloadMarks(when.Value);
            notice="已保存 · "+statusBox.Text;show();
        },true));bar.Controls.Add(pill);bar.Controls.Add(Command("刷新",load));
        var page=ToolPage(tabs,"游戏与修复追踪",box,bar);
        page.Tag=load;return page;
    }
}
