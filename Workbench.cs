using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Dashboard {
    readonly Label healthSummary=new Label{AutoSize=true,ForeColor=muted,Margin=new Padding(0,4,0,8)};
    static readonly Color accent=Color.FromArgb(0,110,105);
    static Button Command(string label,Action run,bool primary=false){
        var button=new Button{Text=label};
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
        var panel=new Panel{Padding=new Padding(16),BackColor=Color.White,Dock=DockStyle.Fill};
        panel.Controls.Add(content);page.Controls.Add(panel);page.Controls.Add(toolbar);tabs.TabPages.Add(page);return page;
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
            lines.Add("帧探测　"+(lastFrameState??"等待窗口完成"));
        }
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
    string lastFrameState;
    long frameCheckedAt;
    void OverviewHealth(){
        string[] issues=CheckHealth().Split('\n').Where(s=>s.StartsWith("关注　") || s.StartsWith("异常　")).ToArray();
        healthSummary.ForeColor=issues.Length>0?Color.FromArgb(156,68,24):muted;
        string line=issues.Length>0?issues.Length+" 项需关注　"+issues[0].Substring(3).Trim():"健康检查　"+(File.Exists(Path.Combine(Recorder.DefaultRoot,Health.FileName))?"查看最近检查与数据覆盖":"等待首批检查结果");
        healthSummary.Text=line.Length>60?line.Substring(0,60)+"…":line;
    }
    void OpenTools(int index){
        var existing=OwnedForms.FirstOrDefault(w=>w.Name=="tools");
        if(existing!=null){existing.Controls.OfType<TabControl>().Single().SelectedIndex=index;existing.Activate();return;}
        var window=new Form{Name="tools",Text="诊断中心 · WhereError",Size=new Size(960,680),MinimumSize=new Size(700,490),StartPosition=FormStartPosition.CenterParent,
            BackColor=paper,Font=Font,Icon=Icon,Padding=new Padding(18)};
        var tabs=new TabControl{Dock=DockStyle.Fill,Padding=new Point(14,8)};
        window.Controls.Add(tabs);
        var health=OutputBox();var bar=Toolbar();
        Action reload=()=>{UpdateView();health.Text=CheckHealth();health.Select(0,0);};
        bar.Controls.Add(Command("刷新状态",reload,true));
        bar.Controls.Add(Command("查看传感器",()=>{window.Close();switchPage(true);}));
        bar.Controls.Add(Command("打开故障包…",()=>ImportPackage(window)));
        ToolPage(tabs,"健康检查",health,bar);

        var results=OutputBox();var query=Toolbar();var time=ClockPicker();
        var symptom=Choice("游戏卡顿","突然关机或重启","软件闪退","网络异常","黑屏或蓝屏","电脑运行缓慢","USB 设备异常");
        query.Controls.Add(symptom);query.Controls.Add(time);
        query.Controls.Add(Command("分析前后 10 分钟",()=>{
            string what=symptom.Text;var when=time.Value;
            Compute(results,()=>Tracking.Diagnose(what,when,Recorder.DefaultRoot));
        },true));
        results.Text="选择遇到的问题和发生时间，查看同期故障报告、驱动变化和系统事件。";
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
        deep.Text="用于短时间复现问题。下一轮生效，帧探测间隔从约 30 秒缩短到约 9 秒，硬件传感器刷新间隔从 5 秒缩短到 2 秒。到期自动恢复日常记录。\r\n\r\n卡顿记录和游戏档案会保留采样结果。深度模式会记录 DPC 与硬件中断的 CPU 时间占比，可在传感器和故障曲线里查看。蓝屏后可以选择本机 .dmp 文件，按需读取停止码、参数与可用的调用栈。";
        var deepPage=ToolPage(tabs,"深度诊断",deep,deepBar);
        var countdown=new Timer{Interval=2000};
        Action countdownTick=()=>{
            var end=Tracking.DeepUntil();
            deepStatus.Text=!running?"记录未运行":end==DateTime.MinValue?"日常记录":"深度诊断至 "+end.ToLocalTime().ToString("HH:mm:ss");
        };
        countdown.Tick+=(o,e)=>countdownTick();window.FormClosed+=(o,e)=>countdown.Dispose();
        var profile=BuildProfiles(tabs);
        Action selected=()=>{
            countdown.Enabled=tabs.SelectedTab==deepPage;
            if(countdown.Enabled)countdownTick();
            if(tabs.SelectedTab==changePage && timeline.TextLength==0)history();
            if(tabs.SelectedTab==profile && profile.Tag!=null){var load=(Action)profile.Tag;profile.Tag=null;load();}
        };
        tabs.SelectedIndexChanged+=(o,e)=>selected();tabs.SelectedIndex=index;
        reload();window.Show(this);selected();
    }
    void ImportPackage(Form owner){
        using(var dialog=new OpenFileDialog{Filter="WhereError 故障包 (*.zip)|*.zip"}){
            if(dialog.ShowDialog(owner)==DialogResult.OK)
                FaultPackage.Preview(owner,null,null,null,null,FaultPackage.Import(dialog.FileName));
        }
    }
    TabPage BuildProfiles(TabControl tabs){
        var box=OutputBox();var bar=Toolbar();var app=Choice();app.Width=190;
        var when=ClockPicker();var statusBox=Choice("待验证","已解决","暂时改善","仍然存在","暂未复现");
        var rounds=new Tracking.Round[0];
        var notes=new Dictionary<string,string>();
        string file=Path.Combine(Tracking.Folder,"repairs.tsv");
        Action show=()=>{
            var items=rounds.Where(r=>r.name==app.Text).OrderByDescending(r=>r.at).ToArray();
            if(items.Length==0){box.Text="尚无可比的前台 DXGI 应用记录。更新服务并运行游戏后再查看。";return;}
            box.Text=app.Text+"　"+Tracking.Stats(items)+"\r\n\r\n以 "+when.Value.ToString("yyyy-MM-dd HH:mm")+" 为修复分界\r\n"+
                Tracking.Compare(items,when.Value.ToUniversalTime())+"\r\n近期会话（按进程启动区分）\r\n"+
                string.Join("\r\n",items.GroupBy(r=>r.session).Take(30).Select(g=>RunReports.Stamp(g.Last().at)+"　"+Tracking.Stats(g)));
        };
        app.SelectedIndexChanged+=(o,e)=>{
            string data;long ticks;
            if(notes.TryGetValue(app.Text,out data) && long.TryParse(data.Split('\t')[0],out ticks) && ticks>when.MinDate.Ticks && ticks<when.MaxDate.Ticks){
                when.Value=new DateTime(ticks);statusBox.SelectedItem=data.Split('\t').Last();
            }else{when.Value=DateTime.Now;statusBox.SelectedIndex=0;}
            show();
        };
        when.ValueChanged+=(o,e)=>show();
        Action load=()=>{
            try{
                if(File.Exists(file))foreach(string line in File.ReadLines(file)){
                    var parts=line.Split('\t');if(parts.Length==3)notes[parts[0]]=parts[1]+"\t"+parts[2];
                }
                rounds=Tracking.Rounds(Recorder.DefaultRoot).ToArray();app.Items.Clear();
                app.Items.AddRange(rounds.OrderByDescending(r=>r.at).Select(r=>r.name).Distinct().ToArray());
                if(app.Items.Count>0)app.SelectedIndex=0;else show();
            }catch(Exception ex){box.Text=ex.Message;}
        };
        bar.Controls.Add(app);bar.Controls.Add(when);bar.Controls.Add(statusBox);
        bar.Controls.Add(Command("保存修复标记",()=>{
            if(app.SelectedIndex<0)return;
            Directory.CreateDirectory(Tracking.Folder);
            notes[app.Text]=when.Value.Ticks+"\t"+statusBox.Text;
            RunReports.Write(file,string.Join("\r\n",notes.Select(p=>p.Key+"\t"+p.Value)));
            show();box.Text="已保存　"+statusBox.Text+"\r\n\r\n"+box.Text;
        },true));bar.Controls.Add(Command("刷新",load));
        var page=ToolPage(tabs,"游戏与修复追踪",box,bar);
        page.Tag=load;return page;
    }
}
