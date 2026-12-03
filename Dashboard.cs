using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Windows.Forms;

internal sealed partial class Dashboard : Form {
    readonly Label status=new Label(), detail=new Label(), sensors=new Label();
    readonly Button action=new Button(), startup=new Button(), report=new Button();
    readonly ComboBox incidents=new ComboBox();
    readonly NotifyIcon tray=new NotifyIcon();
    readonly Timer refresh=new Timer();
    bool busy,running,installed,exit;
    readonly ListView readings=new ListView{View=View.Details,FullRowSelect=true,Width=510,Height=166};
    string latestFile;
    long latestLength;
    DateTime lastReading;
    internal Dashboard(bool enableFirstRun=true){
        BuildSurface();
        var menu=new ContextMenuStrip();menu.Items.Add("打开 WhereError",null,(o,e)=>Reveal());
        menu.Items.Add("移除后台服务…",null,(o,e)=>{
            if(installed && MessageBox.Show("停止记录并移除开机自启和开始菜单快捷方式？历史数据将保留。","WhereError",MessageBoxButtons.YesNo)==DialogResult.Yes)Change("remove");
        });
        menu.Items.Add("退出界面",null,(o,e)=>{exit=true;Close();});
        tray.Icon=trayMark;tray.Text="WhereError";tray.ContextMenuStrip=menu;tray.Visible=true;tray.DoubleClick+=(o,e)=>Reveal();
        FormClosing+=(o,e)=>{if(!exit && e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();tray.ShowBalloonTip(2200,"WhereError","双击托盘图标可重新打开窗口。",ToolTipIcon.Info);}};
        refresh.Interval=4000;refresh.Tick+=(o,e)=>UpdateView();VisibleChanged+=(o,e)=>{refresh.Enabled=Visible;if(Visible)UpdateView();};
        Shown+=(o,e)=>{if(enableFirstRun && (!installed || !App.HasSensors()))BeginInvoke(new Action(()=>Change("install")));};
        FormClosed+=(o,e)=>{refresh.Dispose();tray.Dispose();trayMark.Dispose();};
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
            action.Text=!installed?"启用后台记录":!App.HasSensors()?"更新 WhereError":running?"暂停记录":"继续记录";
            action.Enabled=true;startup.Enabled=installed;startup.Text="开机自启 · "+(App.Automatic()?"已开启":"已关闭");
            status.Text=!installed?"尚未启用记录":running?"正在后台记录":"记录已暂停";
            status.ForeColor=running?Color.FromArgb(25,109,78):charcoal;
            detail.Text=!installed?"首次启用将安装记录服务和 PawnIO 硬件驱动，需要管理员确认。":running?"关闭窗口后继续采样。异常重启后可在下方查看分析。":"点击继续记录，开始保存新的系统采样。";
            if(installed && !App.HasSensors())detail.Text="更新桌面程序后可继续使用已有记录和报告。";
            ReadLatest();
            if(running && lastReading!=default(DateTime) && DateTime.UtcNow-lastReading>TimeSpan.FromSeconds(30))status.Text="服务运行中 · 等待新采样";
            string folder=Path.Combine(Recorder.DefaultRoot,"reports");
            string[] names=Directory.Exists(folder)?Directory.GetFiles(folder,"*.txt").Select(Path.GetFileNameWithoutExtension).OrderByDescending(x=>x).ToArray():new string[0];
            if(names.Length==0)names=new[]{"暂无异常重启报告"};
            if(!incidents.Items.Cast<string>().SequenceEqual(names)){incidents.Items.Clear();incidents.Items.AddRange(names);incidents.SelectedIndex=0;}
            report.Enabled=incidents.Enabled=Directory.Exists(folder)&&names[0]!="暂无异常重启报告";
            var error=Path.Combine(Recorder.DefaultRoot,"analysis-error.txt");
            if(File.Exists(error))detail.Text="系统事件分析遇到问题："+File.ReadAllText(error);
        }catch(Exception e){detail.Text="读取状态失败："+e.Message;}
    }
    void ReadLatest(){
        string sessions=Path.Combine(Recorder.DefaultRoot,"sessions");
        string dir=Directory.Exists(sessions)?Directory.GetDirectories(sessions).OrderByDescending(x=>x).FirstOrDefault():null;
        string path=dir==null?null:Directory.GetFiles(dir,"*.log").OrderByDescending(x=>x).FirstOrDefault();
        if(path==null){sensors.Text="等待第一批采样写入。";return;}
        long length=new FileInfo(path).Length;
        if(latestFile==path && latestLength==length)return;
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
                if(last==null){last=s;foreach(var p in s.metrics)values[p.Key]=p.Value;}
                if(last.utc-s.utc>20*TimeSpan.TicksPerSecond)break;
                if(s.sensorUtc>0 && last.utc-s.sensorUtc<=20*TimeSpan.TicksPerSecond){
                    foreach(var p in s.metrics.Where(p=>p.Key.Contains(" | ")))values[p.Key]=p.Value;
                    hardware=true;break;
                }
            }
            if(hardware)break;
        }
        if(last==null)return;
        latestFile=path;latestLength=length;lastReading=new DateTime(last.utc,DateTimeKind.Utc);
        sensors.Text="最近采样　"+lastReading.ToLocalTime().ToString("MM-dd HH:mm:ss");
        cpuValue.Text=Metrics.Temperature(values,true);gpuValue.Text=Metrics.Temperature(values,false);countValue.Text=values.Count.ToString();
        if(!string.IsNullOrWhiteSpace(last.sensorStatus))sensors.Text+="\n"+last.sensorStatus;
        readings.BeginUpdate();
        try{
            readings.Items.Clear();
            foreach(var p in values.OrderBy(x=>x.Key)){
                var parts=p.Key.Split(new[]{" | "},StringSplitOptions.None);
                string label=parts.Length==3?parts[0]+" · "+parts[2]:p.Key;
                var row=new ListViewItem(label);if((readings.Items.Count&1)==1)row.BackColor=paper;row.SubItems.Add(p.Value.ToString("0.##")+" "+Metrics.Unit(p.Key));readings.Items.Add(row);
            }
        }finally{readings.EndUpdate();}
    }
    void ReadReport(){
        if(!report.Enabled)return;
        try{
            var window=new Form{BackColor=paper,ForeColor=charcoal,Padding=new Padding(16),AutoScaleMode=AutoScaleMode.Dpi,Text="故障报告 · WhereError",Size=new Size(850,600),StartPosition=FormStartPosition.CenterParent,Icon=Icon};
            window.Controls.Add(new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,BackColor=Color.White,ForeColor=charcoal,Dock=DockStyle.Fill,Font=Font,Text=File.ReadAllText(Path.Combine(Recorder.DefaultRoot,"reports",incidents.Text+".txt"))});
            var copy=new Button{Text="复制完整报告",Dock=DockStyle.Bottom,Height=38};
            StyleButton(copy,true);string contents=((TextBox)window.Controls[0]).Text;
            copy.Click+=(sender,evt)=>{
                try{Clipboard.SetText(contents);copy.Text="已复制";}
                catch(System.Runtime.InteropServices.ExternalException){MessageBox.Show("剪贴板正忙，请再试一次。",Text);}
            };
            window.Controls.Add(copy);
            window.Show(this);
        }catch(IOException e){MessageBox.Show(e.Message,Text);}
    }
}



