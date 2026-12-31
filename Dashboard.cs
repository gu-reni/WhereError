using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Dashboard : Form {
    readonly Label status=new Label(), detail=new Label(), sensors=new Label();
    readonly FlatActionButton action=new FlatActionButton(), startup=new FlatActionButton(), report=new FlatActionButton();
    readonly ComboBox incidents=new ComboBox();
    readonly ComboBox category=new ComboBox();
    string sensorScope="全部分类";
    readonly TextBox sensorSearch=new TextBox();
    readonly Label matchCount=new Label();
    Dictionary<string,double> sensorValues=new Dictionary<string,double>();
    readonly FlatActionButton currentReport=new FlatActionButton(),networkReport=new FlatActionButton();
    static string NetworkPath{get{return Path.Combine(Recorder.DefaultRoot,NetworkMonitor.ReportName);}}
    static string CurrentPath{get{return Path.Combine(Recorder.DefaultRoot,RunReports.CurrentName);}}
    string[] reportPaths=new string[0];
    DateTime nextCatalog;
    readonly NotifyIcon tray=new NotifyIcon();
    readonly Timer refresh=new Timer();
    bool busy,running,installed,exit;
    readonly SensorList readings=new SensorList();
    string latestFile;
    long latestLength;
    DateTime lastReading;
    bool startHidden,surfaceReady;
    internal Dashboard(bool enableFirstRun=true,bool trayOnly=false){
        startHidden=trayOnly;
        using(var stream=typeof(Dashboard).Assembly.GetManifestResourceStream("mark.ico"))
            trayMark=new Icon(stream,SystemInformation.SmallIconSize);
        if(!trayOnly)EnsureSurface();
        var menu=new ContextMenuStrip();menu.Items.Add("打开 WhereError",null,(o,e)=>Reveal());
        menu.Items.Add(RecentReview.Title,null,(o,e)=>ReviewRecent());
        menu.Items.Add("查看自动卡顿记录",null,(o,e)=>{Reveal();Navigate(3);});
        menu.Items.Add("移除后台服务…",null,(o,e)=>{
            if(App.Exists() && MessageBox.Show("停止记录并移除开机自启和开始菜单快捷方式？历史数据将保留。","WhereError",MessageBoxButtons.YesNo)==DialogResult.Yes){EnsureSurface();Change("remove");}
        });
        menu.Items.Add("退出界面",null,(o,e)=>{exit=true;Close();});
        tray.Icon=trayMark;tray.Text="WhereError";tray.ContextMenuStrip=menu;tray.Visible=true;tray.DoubleClick+=(o,e)=>Reveal();
        FormClosing+=(o,e)=>{if(!exit && e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}};
        refresh.Interval=4000;refresh.Tick+=(o,e)=>UpdateView();VisibleChanged+=(o,e)=>{refresh.Enabled=Visible;if(Visible)UpdateView();};
        Shown+=(o,e)=>{if(enableFirstRun && (!installed || !App.HasSensors()))BeginInvoke(new Action(()=>Change("install")));};
        FormClosed+=(o,e)=>{refresh.Dispose();tray.Dispose();trayMark.Dispose();};
    }
    void EnsureSurface(){
        if(surfaceReady)return;
        surfaceReady=true;BuildSurface();
    }
    protected override void SetVisibleCore(bool value){
        if(value && startHidden){startHidden=false;if(!IsHandleCreated)CreateHandle();value=false;}
        if(value)EnsureSurface();
        base.SetVisibleCore(value);
    }
    protected override void WndProc(ref Message m){if(m.Msg==App.ShowWindowMessage && App.ShowWindowMessage!=0){Reveal();return;}base.WndProc(ref m);}
    void Reveal(){Show();WindowState=FormWindowState.Normal;Activate();UpdateView();}
    void Change(string setting){
        if(busy)return;
        busy=true;action.Enabled=startup.Enabled=false;
        try{
            var p=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"settings "+setting){UseShellExecute=true,Verb="runas"});
            var wait=new Timer{Interval=250};
            wait.Tick+=(o,e)=>{if(p.HasExited){wait.Stop();wait.Dispose();p.Dispose();busy=false;UpdateView();}};wait.Start();
        }catch(Win32Exception e){busy=false;if(e.NativeErrorCode!=1223)MessageBox.Show(e.Message,Text);UpdateView();}
    }
    void UpdateView(){
        if(busy)return;
        try{
            installed=App.Exists();running=false;
            if(installed)using(var svc=new ServiceController(App.ServiceName))running=svc.Status==ServiceControllerStatus.Running;
            bool ready=installed && App.HasSensors();
            action.Text=!installed?"启用后台记录":!ready?"更新服务":running?"暂停记录":"继续记录";
            action.Enabled=true;startup.Enabled=installed;startup.Text="开机自启 · "+(App.Automatic()?"已开启":"已关闭");
            status.Text=!installed?"尚未启用记录":running?"正在后台记录":"记录已暂停";
            action.Glyph=running && ready?UiIcon.Pause:UiIcon.Play;
            detail.Text=!installed?"首次启用将安装记录服务和 PawnIO 硬件驱动，需要管理员确认。":running?"关闭窗口后继续采样。异常重启后可在下方查看分析。":"点击继续记录，开始保存新的系统采样。";
            if(installed && !ready)detail.Text="更新桌面程序后可继续使用已有记录和报告。";
            ReadLatest();
            if(running && lastReading!=default(DateTime) && DateTime.UtcNow-lastReading>TimeSpan.FromSeconds(30))status.Text="服务运行中 · 等待新采样";
            detail.Visible=!installed || !ready;
            if(installed && ready){
                bool fresh=running && lastReading>=Recorder.Boot() && DateTime.UtcNow-lastReading<TimeSpan.FromSeconds(30);
                detail.Text="监控自检　日志"+(fresh?"已写入":running?"等待新样本":"已暂停")+"　CPU 温度"+(fresh && Metrics.Temperature(sensorValues,true)!="暂无读数"?"可用":"未就绪")+
                    "　GPU 温度"+(fresh && Metrics.Temperature(sensorValues,false)!="暂无读数"?"可用":"未就绪")+"　自启"+(App.Automatic()?"已开启":"已关闭");
            }
            currentReport.Enabled=File.Exists(CurrentPath);
            networkReport.Enabled=File.Exists(NetworkPath);
            if(DateTime.UtcNow>=nextCatalog){
                OverviewHealth();
                string recentCaption;
                var paths=ReportFiles.Reports(Recorder.DefaultRoot).OrderByDescending(p=>Path.GetFileName(p),StringComparer.Ordinal).ToArray();
                latestIncidentPath=FaultChart.Latest(paths,out recentCaption);

                ShowRecent(recentCaption);
                if(currentPage==3 && refreshDiagnosis!=null)refreshDiagnosis();
                bool app=category.SelectedIndex==0;
                string folder=Path.Combine(Recorder.DefaultRoot,"reports");
                if(category.SelectedIndex==2)folder=Path.Combine(folder,StutterReports.Folder);
                if(app)folder=Path.Combine(folder,RunReports.AppFolder);
                reportPaths=Directory.Exists(folder)?Directory.GetFiles(folder,"*.txt",app?SearchOption.AllDirectories:SearchOption.TopDirectoryOnly).OrderByDescending(FaultChart.Occurred).ToArray():new string[0];
                string[] names=reportPaths.Select(FaultChart.ArchiveCaption).ToArray();
                if(names.Length==0)names=new[]{app?"暂无软件故障报告":category.SelectedIndex==2?"暂无自动检测到的卡顿":"暂无整机异常中断报告"};
                if(!incidents.Items.Cast<string>().SequenceEqual(names)){
                    string selected=incidents.Text;incidents.Items.Clear();incidents.Items.AddRange(names);
                    incidents.SelectedIndex=Math.Max(0,Array.IndexOf(names,selected));
                }
                report.Enabled=incidents.Enabled=reportPaths.Length>0;nextCatalog=DateTime.UtcNow.AddSeconds(15);
            }
            var error=Path.Combine(Recorder.DefaultRoot,"analysis-error.txt");
            if(File.Exists(error)){detail.Visible=true;detail.Text="系统事件分析遇到问题："+File.ReadAllText(error);}
        }catch(Exception e){detail.Visible=true;detail.Text="读取状态失败："+e.Message;}
        RefreshShell();UpdateOverview();
    }
    void ReadLatest(){
        string sessions=Path.Combine(Recorder.DefaultRoot,"sessions");
        string dir=Directory.Exists(sessions)?Directory.GetDirectories(sessions).OrderByDescending(x=>x).FirstOrDefault():null;
        string path=dir==null?null:Directory.GetFiles(dir,"*.log").OrderByDescending(x=>x).FirstOrDefault();
        if(path==null){
            sensors.Text="等待第一批采样写入。";lastReading=default(DateTime);through=0;trendFile=null;trend.Clear();
            if(sensorValues.Count>0 || emptySensors.Text==""){sensorValues.Clear();latestFile=null;RenderReadings();}
            return;
        }
        long length=new FileInfo(path).Length;
        if(latestFile==path && latestLength==length){
            if(currentPage==2 && readingsFresh!=(running && lastReading>=Recorder.Boot() && DateTime.UtcNow-lastReading<TimeSpan.FromSeconds(30)))RenderReadings();
            return;
        }
        Sample last=null;
        var values=new System.Collections.Generic.Dictionary<string,double>();
        bool hardware=false;
        foreach(var segment in Directory.GetFiles(dir,"*.log").OrderByDescending(x=>x).Take(2)){
            string tail;
            using(var f=new FileStream(segment,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                f.Position=Math.Max(0,f.Length-SensorService.Capacity*2);
                using(var reader=new StreamReader(f))tail=reader.ReadToEnd();
            }
            foreach(var line in tail.Split('\n').Reverse()){
                var s=Recorder.Decode(line);if(s==null)continue;
                if(s.scene!=null && s.scene.to>frameCheckedAt){latestScene=s.scene;frameCheckedAt=s.scene.to;lastFrameState=s.scene.state+" · "+RunReports.Stamp(new DateTime(s.scene.to,DateTimeKind.Utc));}
                if(last==null){last=s;foreach(var p in s.metrics)values[p.Key]=p.Value;}
                if(last.utc-s.utc>20*TimeSpan.TicksPerSecond)break;
                if(s.sensorUtc>0 && last.utc-s.sensorUtc<=20*TimeSpan.TicksPerSecond){
                    foreach(var p in s.metrics.Where(p=>p.Key.Contains(" | ")))values[p.Key]=p.Value;
                    foreach(var p in s.metrics.Where(p=>p.Key=="CPU DPC %" || p.Key=="CPU ISR %"))values[p.Key]=p.Value;
                    hardware=true;break;
                }
            }
            if(hardware)break;
        }
        if(last==null)return;
        latestFile=path;latestLength=length;lastReading=new DateTime(last.utc,DateTimeKind.Utc);
        sensors.Text="最近采样　"+lastReading.ToLocalTime().ToString("MM-dd HH:mm:ss");
        if(!string.IsNullOrWhiteSpace(last.sensorStatus))sensors.Text+="\n"+last.sensorStatus;
        SetReadings(values);
    }
    internal void SetReadings(Dictionary<string,double> values){
        sensorValues=values;RenderReadings();
    }
    bool readingsFresh;
    void RenderReadings(){
        string scope=sensorScope;
        string[] words=sensorSearch.Text.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
        var matches=sensorValues.Keys.Select(k=>new {Key=k,Category=SensorIndex.Category(k),Label=SensorLabels.Name(k)})
            .Where(s=>(scope=="全部分类" || scope==s.Category) && SensorIndex.Matches(s.Category,s.Label,s.Key,words))
            .OrderBy(s=>Array.IndexOf(SensorIndex.Categories,s.Category)).ThenBy(s=>s.Key,StringComparer.OrdinalIgnoreCase).ToList();
        bool emptyScope=scope!="全部分类" && !sensorValues.Keys.Any(k=>SensorIndex.Category(k)==scope);
        matchCount.Text=matches.Count==0 && sensorValues.Count>0?(emptyScope?"此分类暂无读数":"没有匹配的指标"):matches.Count+" / "+sensorValues.Count+" 项";
        emptySensors.Text=scope=="主板与散热"?"当前样本没有主板或风扇读数。可读取的项目取决于主板、固件和驱动。":
            scope=="其他"?"当前样本中的指标均已归入具体分类。":"当前样本中没有这一类读数。";
        if(!emptyScope)emptySensors.Text=sensorValues.Count==0?"等待传感器采样":"没有匹配的指标";
        emptySensors.Visible=matches.Count==0;
        bool same=readings.Items.Cast<SensorList.Reading>().Select(r=>r.key).SequenceEqual(matches.Select(s=>s.Key));
        var selected=readings.SelectedItem as SensorList.Reading;
        bool fresh=running && lastReading>=Recorder.Boot() && DateTime.UtcNow-lastReading<TimeSpan.FromSeconds(30);
        readingsFresh=fresh;
        readings.BeginUpdate();
        try{
            if(!same)readings.Items.Clear();
            for(int i=0;i<matches.Count;i++){
                var s=matches[i];double value=sensorValues[s.Key];
                var row=same?(SensorList.Reading)readings.Items[i]:new SensorList.Reading{key=s.Key,title=s.Label,category=s.Category};
                row.value=Metrics.Display(s.Key,value);
                bool high=((s.Key=="Memory load %" || s.Key=="Memory commit %") && value>=90) ||
                    (Metrics.Unit(s.Key)=="°C" && (s.Category=="CPU" && value>=90 || s.Category=="显卡" && value>=85));
                row.state=!fresh?"上次读数":row.value=="暂无读数"?"无读数":s.Key.EndsWith("thermal limit") && value==1?"已触发":high?"偏高":"已采样";
                if(!same){readings.Items.Add(row);if(selected!=null && row.key==selected.key)readings.SelectedIndex=i;}
            }
        }finally{readings.EndUpdate();}
    }
    // Only load matching history while an application report is open.
    Action<string> ApplicationPage(TabControl tabs,string path,ComboBox episodes,Func<ReportEpisodes> source){
        var page=new TabPage("重复故障分析"){Padding=new Padding(14),BackColor=Theme.CanvasBg};
        var analysis=OutputBox();analysis.BackColor=Theme.Surface;analysis.ForeColor=Theme.TextPrimary;
        var list=new ListBox{Dock=DockStyle.Fill,IntegralHeight=false,HorizontalScrollbar=true,Font=Font,BorderStyle=BorderStyle.None};
        list.BackColor=Theme.Surface;list.ForeColor=Theme.TextPrimary;
        var bottom=new Panel{Dock=DockStyle.Bottom,Height=185,Padding=new Padding(0,10,0,0)};
        bottom.Controls.Add(list);
        bottom.Controls.Add(new Label{Dock=DockStyle.Top,Height=30,Text="同一程序的历史事件 · 双击打开对应记录",ForeColor=Theme.TextPrimary});
        page.Controls.Add(analysis);page.Controls.Add(bottom);tabs.TabPages.Add(page);
        list.DoubleClick+=(sender,args)=>{
            var item=list.SelectedItem as ApplicationIncident;
            if(item==null)return;
            try{
                bool same=item.path==path;
                var data=same?source():new ReportEpisodes(item.path,RunReports.Read(item.path));
                for(int i=0;i<data.Count;i++){
                    var other=ApplicationIncident.Parse(item.path,data[i]);
                    if(other==null || other.id!=item.id)continue;
                    if(same){if(episodes!=null)episodes.SelectedIndex=i;}
                    else ReadReport(item.path,false,i);
                    return;
                }
                MessageBox.Show("该事件已不在报告中。");
            }catch(IOException){MessageBox.Show("对应报告已移动或删除。");}
            catch(UnauthorizedAccessException){MessageBox.Show("无法读取对应报告。");}
        };
        int revision=0;
        return async text=>{
            int requested=++revision;
            list.Items.Clear();
            var current=ApplicationIncident.Parse(path,text);
            if(current==null){analysis.Text="此记录缺少可识别的应用信息，请查看报告原文。";return;}
            analysis.Text=current.Finding()+"\r\n正在对照历史记录…";
            try{
                var selected=source();
                var related=await Task.Run(()=>current.Related(Enumerable.Range(0,selected.Count)
                    .Select(i=>ApplicationIncident.Parse(path,selected[i])).Where(e=>e!=null)
                    .Concat(ApplicationIncident.Read(Recorder.DefaultRoot,current.at.AddDays(-30),current.at))));
                if(requested!=revision || page.IsDisposed)return;
                analysis.Text=current.Explain(related);analysis.Select(0,0);
                list.Items.AddRange(related);
            }catch(Exception ex){if(!page.IsDisposed && requested==revision)analysis.Text="无法完成历史对照。"+ex.Message;}
        };
    }
    void ReadReport(string path,bool live,int episodeIndex=0,string selectedLabel=null){
        try{
            var window=new Form{BackColor=paper,ForeColor=charcoal,Padding=new Padding(16),AutoScaleMode=AutoScaleMode.Dpi,Text=Path.GetFileNameWithoutExtension(path)+" · WhereError",Size=new Size(996,736),MinimumSize=new Size(850,630),AutoScaleDimensions=new SizeF(96,96),Owner=this,StartPosition=FormStartPosition.CenterParent,Icon=Icon};
            var box=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,BackColor=Color.White,ForeColor=charcoal,Dock=DockStyle.Fill,Font=Font,Text=RunReports.Read(path)};
            bool game=GameArchive.IsGame(path);
            var sectionsDaily=new ReportEpisodes(path,box.Text);
            ComboBox episodes=null;
            if((game || FaultChart.Daily(path)) && sectionsDaily.Count>0){
                episodes=new ComboBox{Dock=DockStyle.Top,DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName=game?"选择卡顿现场":"选择事件"};
                box.Text=sectionsDaily[0];
            }
            Action<string> updateChart=null;
            TabPage graph=null;
            DiagnosisView diagnosis=null;
            TextBox brief=null;
            bool network=path==NetworkPath;
            bool stutter=Path.GetFileName(path).EndsWith("_自动卡顿线索.txt");
            if(live && !network){
                var liveTabs=new TabControl{Dock=DockStyle.Fill};
                var reading=new TabPage("阅读视图");
                var raw=new TabPage("完整原文");raw.Controls.Add(box);
                var formatted=new ReportReader(Theme,"当前运行报告",box.Text);
                reading.Controls.Add(formatted);liveTabs.TabPages.Add(reading);liveTabs.TabPages.Add(raw);
                box.TextChanged+=(o,e)=>{if(liveTabs.SelectedTab==reading)formatted.SetReport(box.Text);};
                liveTabs.SelectedIndexChanged+=(o,e)=>{if(liveTabs.SelectedTab==reading)formatted.SetReport(box.Text);};
                window.Controls.Add(liveTabs);
            }
            else{
                var tabs=new TabControl{Dock=DockStyle.Fill};
                if(!live)graph=new TabPage("故障曲线");
                var original=new TabPage("报告原文");original.Controls.Add(box);
                if(stutter){
                    diagnosis=new DiagnosisView();
                    var intro=new TabPage("卡顿诊断"){Padding=new Padding(12),BackColor=Theme.CanvasBg};
                    intro.Controls.Add(diagnosis);tabs.TabPages.Add(intro);original.Text="详细报告";
                }else if(network){
                    var intro=new TabPage(stutter?"卡顿诊断":"简单分析"){BackColor=Color.White,Padding=new Padding(22)};
                    brief=new TextBox{ReadOnly=true,Multiline=true,BorderStyle=BorderStyle.None,ScrollBars=ScrollBars.Vertical,BackColor=Color.White,Dock=DockStyle.Fill,ForeColor=charcoal,Font=new Font(Font.FontFamily,12),Text=ReportBrief.Read(box.Text,network)};
                    intro.Controls.Add(brief);tabs.TabPages.Add(intro);original.Text="详细报告";
                }
                var reading=new TabPage("阅读视图");
                ReportReader formatted=null;
                box.TextChanged+=(o,e)=>{if(formatted!=null && tabs.SelectedTab==reading)formatted.SetReport(box.Text);};
                tabs.SelectedIndexChanged+=(o,e)=>{
                    if(tabs.SelectedTab!=reading)return;
                    if(formatted==null){
                        formatted=new ReportReader(Theme,network?"网络观测报告":game?"游戏诊断报告":ApplicationIncident.FileKind(path)?"软件故障报告":"系统诊断报告",box.Text);
                        reading.Controls.Add(formatted);
                    }else formatted.SetReport(box.Text);
                };
                Action<string> history=!live && ApplicationIncident.FileKind(path)?ApplicationPage(tabs,path,episodes,()=>sectionsDaily):null;
                if(!live && Path.GetFileName(path).Contains("_整机诊断报告_")){
                    string[] sections=box.Text.Split(new[]{"近期异常重启对比"},2,StringSplitOptions.None);
                    string comparison=sections.Length==2?"近期异常重启对比"+sections[1].Split(new[]{"—— 上次运行报告快照","上次会话软件事件索引"},StringSplitOptions.None)[0]:
                        Analysis.CompareReboots(Path.GetDirectoryName(path),path,box.Text);
                    var comparisonPage=new TabPage("重启对比");
                    comparisonPage.Controls.Add(new TextBox{Text=comparison.Trim(),Multiline=true,ReadOnly=true,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical,BackColor=Color.White,Font=Font});
                    var scenePage=new TabPage("重启前现场");
                    int begin=box.Text.IndexOf(Analysis.SceneTitle,StringComparison.Ordinal);
                    string scene="旧版报告没有记录前台应用。请查看故障曲线和重启对比。";
                    if(begin>=0)scene=box.Text.Substring(begin).Split(new[]{"\r\n\r\n","\n\n"},2,StringSplitOptions.None)[0];
                    scenePage.Controls.Add(new TextBox{Text=scene,ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,Font=Font,BackColor=Color.White});
                    if(begin>=0)tabs.TabPages.Add(scenePage);
                    tabs.TabPages.Add(graph);tabs.TabPages.Add(comparisonPage);
                    if(begin<0)tabs.TabPages.Add(scenePage);
                }else if(!live)tabs.TabPages.Add(graph);
                tabs.TabPages.Add(original);tabs.TabPages.Add(reading);window.Controls.Add(tabs);
                if(!live){
                    updateChart=content=>{
                        if(history!=null)history(content);
                        if(diagnosis!=null)diagnosis.Bind(path,content);
                        if(diagnosis==null || tabs.SelectedTab==graph)FaultChart.Show(graph,path,content);
                        else graph.Tag=null;
                    };
                    tabs.SelectedIndexChanged+=(o,e)=>{if(tabs.SelectedTab==graph && graph.Tag==null)FaultChart.Show(graph,path,box.Text);};
                    if(episodes==null)updateChart(box.Text);
                }
            }
            if(episodes!=null){
                episodes.SelectedIndexChanged+=(o,e)=>{
                    if(episodes.SelectedIndex<0)return;
                    box.Text=sectionsDaily[episodes.SelectedIndex];
                    if(brief!=null)brief.Text=ReportBrief.Read(box.Text,false);
                    updateChart(box.Text);
                };
                episodes.Items.AddRange(sectionsDaily.labels);
                if(selectedLabel!=null)episodeIndex=episodes.Items.IndexOf(selectedLabel);
                episodes.SelectedIndex=Math.Max(0,Math.Min(episodeIndex,episodes.Items.Count-1));window.Controls.Add(episodes);
            }
            if(live || episodes!=null || Path.GetDirectoryName(path)==Path.Combine(Recorder.DefaultRoot,"reports",StutterReports.Folder)){
                DateTime seen=File.GetLastWriteTimeUtc(path);
                var timer=new Timer{Interval=4000};
                timer.Tick+=(o,e)=>{try{
                    var changed=File.GetLastWriteTimeUtc(path);if(changed==seen)return;
                    string content=RunReports.Read(path);
                    if(episodes!=null && content.Length>0){
                        string old=game || episodes.SelectedIndex>0?episodes.Text:null;
                        sectionsDaily=new ReportEpisodes(path,content);
                        if(sectionsDaily.Count==0)return;
                        episodes.Items.Clear();episodes.Items.AddRange(sectionsDaily.labels);
                        episodes.SelectedIndex=old==null?0:Math.Max(0,episodes.Items.IndexOf(old));seen=changed;return;
                    }
                    if(box.Text!=content){int pos=box.SelectionStart;box.Text=content;box.SelectionStart=Math.Min(pos,box.TextLength);}
                    if(brief!=null)brief.Text=ReportBrief.Read(content,network);
                    if(updateChart!=null)updateChart(content);
                    seen=changed;
                }catch(IOException){}};
                window.FormClosed+=(o,e)=>timer.Dispose();timer.Start();
            }
            var actions=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,WrapContents=true,Padding=new Padding(0,6,0,0)};
            var copy=new FlatActionButton{Text=episodes==null?"复制完整报告":"复制本次记录"};
            StyleButton(copy,true);
            copy.Click+=(sender,evt)=>{
                try{Clipboard.SetText(box.Text);copy.Text="已复制";}
                catch(System.Runtime.InteropServices.ExternalException){MessageBox.Show("剪贴板正忙，请再试一次。",Text);}
            };
            actions.Controls.Add(copy);
            var export=new FlatActionButton{Text=live?"导出当前快照…":episodes!=null?"导出本次记录…":"导出报告…"};StyleButton(export,false);
            export.Click+=(sender,evt)=>{
                string contents=box.Text;
                using(var dialog=new SaveFileDialog{Title="导出报告",Filter="文本报告 (*.txt)|*.txt",DefaultExt="txt",AddExtension=true,
                    OverwritePrompt=true,RestoreDirectory=true,InitialDirectory=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    FileName=live?RunReports.FileStamp(DateTime.UtcNow)+"_"+Path.GetFileName(path):episodes!=null?"事件_"+(sectionsDaily.Count-episodes.SelectedIndex)+"_"+Path.GetFileName(path):Path.GetFileName(path)}){
                    if(dialog.ShowDialog(window)!=DialogResult.OK)return;
                    try{ReportFiles.Export(Recorder.DefaultRoot,dialog.FileName,contents);export.Text="已导出 · 再次导出…";}
                    catch(IOException e){MessageBox.Show(window,e.Message,"导出失败");}
                    catch(UnauthorizedAccessException e){MessageBox.Show(window,e.Message,"导出失败");}
                }
            };
            actions.Controls.Add(export);
            if(!live){
                var pack=new FlatActionButton{Text="导出故障包…"};StyleButton(pack,true);actions.Controls.Add(pack);
                pack.Click+=(sender,evt)=>{
                    try{
                        Control source=diagnosis!=null && !graph.Visible?(Control)diagnosis.Chart:graph;
                        FaultPackage.Preview(window,path,box.Text,(FaultChart.Plot)source.Tag,source.Controls.OfType<ComboBox>().Select(c=>c.Text).FirstOrDefault());
                    }
                    catch(Exception ex){MessageBox.Show(window,ex.Message,"故障包生成失败");}
                };
                if(diagnosis!=null){
                    var pages=window.Controls.OfType<TabControl>().Single();
                    copy.Visible=pack.Visible=false;
                    pages.SelectedIndexChanged+=(o,e)=>{copy.Visible=pack.Visible=pages.SelectedIndex!=0;};
                }
                var delete=new FlatActionButton{Text=episodes==null?"删除报告…":game?"删除整场报告…":"删除当日汇总…"};StyleButton(delete,false);delete.Variant=ActionStyle.Danger;
                delete.Click+=async (sender,evt)=>{
                    if(MessageBox.Show(window,(episodes==null?"永久删除以下历史报告？":"永久删除这份汇总中的全部 "+sectionsDaily.Count+" 条记录？")+"\n\n"+Path.GetFileName(path)+"\n\n当前运行时间线和已导出的副本会保留。","删除报告",
                        MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                    delete.Enabled=false;
                    try{
                        string id=ReportFiles.Id(Recorder.DefaultRoot,path);
                        bool elevate=false;
                        try{ReportFiles.Delete(Recorder.DefaultRoot,id);}catch(UnauthorizedAccessException){elevate=true;}
                        if(elevate){
                            using(var helper=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"delete-report "+id){UseShellExecute=true,Verb="runas"})){
                                await Task.Run(()=>helper.WaitForExit());
                                if(helper.ExitCode!=0)return;
                            }
                        }
                        if(!window.IsDisposed)window.Close();
                        nextCatalog=DateTime.MinValue;
                        if(!IsDisposed){
                            UpdateView();
                            if(currentPage==3 || currentPage==5)Navigate(currentPage);
                        }
                    }catch(Win32Exception e){if(e.NativeErrorCode!=1223)MessageBox.Show(e.Message,"删除失败");}
                    catch(IOException e){MessageBox.Show(e.Message,"删除失败");}
                    catch(UnauthorizedAccessException e){MessageBox.Show(e.Message,"删除失败");}
                    finally{if(!delete.IsDisposed)delete.Enabled=true;}
                };
                actions.Controls.Add(delete);
            }
            window.Controls.Add(actions);
            window.BackColor=Theme.CanvasBg;window.ForeColor=Theme.TextPrimary;
            box.BackColor=Theme.Surface;box.ForeColor=Theme.TextPrimary;
            window.ActiveControl=diagnosis==null?copy:export;
            FadeIn(window);window.Show(this);
            if(diagnosis!=null)diagnosis.Apply();
            box.Select(0,0);
        }catch(IOException e){MessageBox.Show(e.Message,Text);}
    }
}



