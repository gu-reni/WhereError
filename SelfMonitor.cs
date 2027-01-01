using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Counter=ProcessComparison.Counter;

internal sealed class SelfMonitor {
    internal const string FileName="self.cache";
    const long Second=TimeSpan.TicksPerSecond;
    const double MiB=1048576.0;
    string previous;
    // Preserve two bounded counter readings only. Process roles are verified at display time.
    internal void Observe(string root,long now,Dictionary<int,Counter> rows){
        var buffer=new StringBuilder();
        if(rows!=null)foreach(var pair in rows){
            var c=pair.Value;
            if(!string.Equals(c.name,"WhereError.exe",StringComparison.OrdinalIgnoreCase) || c.born<=0)continue;
            if(buffer.Length>=1024)break;
            buffer.Append(now).Append('\t').Append(pair.Key).Append('\t').Append(c.born).Append('\t')
                .Append(c.cpu).Append('\t').Append(c.ioWrite).AppendLine();
        }
        string current=buffer.ToString(),both=previous+current;
        previous=current;
        RunReports.Write(Path.Combine(root,FileName),both,false);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ServiceStatus {internal int type,state,controls,error,specific,checkpoint,hint,pid,flags;}
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)] static extern IntPtr OpenSCManager(string machine,string database,int access);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)] static extern IntPtr OpenService(IntPtr scm,string name,int access);
    [DllImport("advapi32.dll")] static extern bool CloseServiceHandle(IntPtr h);
    [DllImport("advapi32.dll")]
    static extern bool QueryServiceStatusEx(IntPtr service,int level,out ServiceStatus status,int size,out int needed);
    internal static int ServiceId(string name){
        // ServiceController.ServiceHandle asks for full access. An unelevated tray only needs status.
        IntPtr scm=OpenSCManager(null,null,1),h=IntPtr.Zero;
        if(scm==IntPtr.Zero)return 0;
        try{
            h=OpenService(scm,name,4);
            ServiceStatus s;int need;
            return h!=IntPtr.Zero && QueryServiceStatusEx(h,0,out s,Marshal.SizeOf(typeof(ServiceStatus)),out need) && s.state==4?s.pid:0;
        }finally{if(h!=IntPtr.Zero)CloseServiceHandle(h);CloseServiceHandle(scm);}
    }
    internal sealed class Item {
        internal Counter current;
        internal double cpu=-1,write=-1;
        internal long from,to;
        internal Item(int id,Counter c,string cache,long now,int cores){
            current=c;
            if(c==null || id<=0 || c.born<=0 || cores<=0)return;
            long lastCpu=0,lastWrite=0;
            int hits=0;
            foreach(string line in cache.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
                string[] fields=line.Split('\t');
                int pid;long born,at,ticks,bytes;
                if(fields.Length!=5 || !int.TryParse(fields[1],out pid) || pid!=id ||
                    !long.TryParse(fields[2],out born) || born!=c.born || !long.TryParse(fields[0],out at) || at<=0 ||
                    !long.TryParse(fields[3],out ticks) || !long.TryParse(fields[4],out bytes))continue;
                if(++hits==1){from=at;lastCpu=ticks;lastWrite=bytes;continue;}
                if(hits!=2){cpu=write=-1;return;}
                to=at;long dt=to-from;
                if(dt<45*Second || dt>100*Second || to>now || now-to>100*Second ||
                    ticks<lastCpu || bytes<lastWrite || lastCpu<0 || lastWrite<0 || ticks>c.cpu || bytes>c.ioWrite)return;
                double load=100.0*(ticks-lastCpu)/dt/cores;
                if(load>100)return;
                cpu=load;write=(bytes-lastWrite)/MiB;
            }
        }
    }
    internal sealed class Result {
        internal readonly Item[] items=new Item[3];
        internal string stamp,health;
        internal bool complete {get{return items.All(x=>x.current!=null);}}
        internal bool rates {get{return complete && items.All(x=>x.cpu>=0 && x.from==items[0].from && x.to==items[0].to);}}
        internal string Range(){
            var row=items.FirstOrDefault(x=>x.cpu>=0);
            return row==null?"等待连续两次健康检查，服务暂停或缺口过长时不计算速率":
                "CPU 与写入区间   "+Clock(row.from)+" – "+Clock(row.to)+"   ·   "+((row.to-row.from)/Second)+" 秒";
        }
    }
    static string Clock(long utc){return new DateTime(utc,DateTimeKind.Utc).ToLocalTime().ToString("HH:mm:ss");}
    internal static string HealthReport(string root,DateTime now,long born){
        string path=Path.Combine(root,RunReports.CurrentName);
        try{
            if(!File.Exists(path))return "还没有当前运行报告。";
            DateTime updated=File.GetLastWriteTimeUtc(path);
            if(born<=0 || updated<DateTime.FromFileTimeUtc(born) || updated>now || now-updated>TimeSpan.FromSeconds(75))
                return "当前服务未确认或报告未刷新。上次报告时间 "+RunReports.Stamp(updated)+"，不能判断当前采样。";
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var reader=new StreamReader(f)){
                char[] head=new char[2048];
                string[] lines=new string(head,0,reader.ReadBlock(head,0,head.Length)).Split('\n');
                var health=lines.FirstOrDefault(s=>s.StartsWith("记录自检　"));
                if(health!=null)return health.Substring(5).Trim()+"\r\n"+string.Join("  ",lines.Where(s=>s.StartsWith("关注　")).Take(2).Select(s=>s.Substring(3).Trim()));
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return "当前报告缺少可读的采样自检。";
    }
    internal static Result Read(string root){
        int tray;
        using(var p=Process.GetCurrentProcess())tray=TrayHost.OwnerPid>0?TrayHost.OwnerPid:p.Id;
        var ids=new[]{ServiceId(App.ServiceName),ServiceId(SensorService.NameOnSystem),tray};
        string path=Path.Combine(root,FileName),cache="";
        try{if(File.Exists(path) && new FileInfo(path).Length<=4096)cache=RunReports.Read(path);}
        catch(IOException){}catch(UnauthorizedAccessException){}
        var snapshot=ProcessComparison.Snapshot();
        var now=DateTime.UtcNow;
        var result=new Result{stamp=RunReports.Stamp(now)};
        for(int i=0;i<ids.Length;i++){
            Counter c=null;
            if(snapshot!=null && ids[i]>0)snapshot.TryGetValue(ids[i],out c);
            if(c!=null && (!"WhereError.exe".Equals(c.name,StringComparison.OrdinalIgnoreCase) ||
                (i!=2 && c.session!=0) || (i==2 && c.session<=0)))c=null;
            result.items[i]=new Item(ids[i],c,cache,now.Ticks,Environment.ProcessorCount);
        }
        var recorder=result.items[0].current;
        result.health=HealthReport(root,now,recorder==null?0:recorder.born);
        if(TrayHost.OwnerPid>0)using(var p=Process.GetCurrentProcess())
            result.health="当前界面另占 "+(p.PrivateMemorySize64/1048576.0).ToString("0.0")+" MiB，关闭后释放。  "+result.health;
        return result;
    }
    internal static string Storage(params string[] folders){
        var queue=new Queue<string>(folders);long bytes=0;int count=0;
        var watch=Stopwatch.StartNew();bool partial=false;
        while(queue.Count>0){
            if(count>=5000 || watch.ElapsedMilliseconds>500){partial=true;break;}
            var dir=new DirectoryInfo(queue.Dequeue());
            try{
                if(!dir.Exists || (dir.Attributes&FileAttributes.ReparsePoint)!=0){partial=true;continue;}
                foreach(var item in dir.EnumerateFileSystemInfos()){
                    if(++count>5000 || watch.ElapsedMilliseconds>500){partial=true;break;}
                    if((item.Attributes&FileAttributes.ReparsePoint)!=0){partial=true;continue;}
                    var file=item as FileInfo;
                    if(file==null)queue.Enqueue(item.FullName);else bytes=checked(bytes+file.Length);
                }
            }catch(IOException){partial=true;}catch(UnauthorizedAccessException){partial=true;}
        }
        return "数据文件合计   "+(bytes/MiB).ToString("F2")+" MiB"+(partial?"（仅已读部分）":"");
    }
}

internal sealed partial class Dashboard {
    internal Form MonitorWindow(){return CreateMonitorWindow(()=>SelfMonitor.Read(Recorder.DefaultRoot));}
    internal Form CreateMonitorWindow(Func<SelfMonitor.Result> read){
        var t=Theme;
        var title=UiTheme.Type(21,true);var body=UiTheme.Type(13);var bold=UiTheme.Type(13,true);
        var numbers=UiTheme.Type(21,true,true);
        var view=new Form{Text="后台资源 · WhereError",Name="monitorWindow",Icon=Icon,Font=body,
            StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(880,558),MinimumSize=new Size(820,580),
            AutoScaleDimensions=new SizeF(96,96),AutoScaleMode=AutoScaleMode.Dpi,BackColor=t.CanvasBg,ForeColor=t.TextPrimary,Padding=new Padding(22)};
        view.Disposed+=(s,e)=>{title.Dispose();body.Dispose();bold.Dispose();numbers.Dispose();};
        Func<string,Font,Color,Label> label=(value,font,color)=>new Label{Dock=DockStyle.Fill,Text=value,TextAlign=ContentAlignment.MiddleLeft,
            UseMnemonic=false,AutoEllipsis=true,Margin=Padding.Empty,Font=font,ForeColor=color};
        var grid=Grid(1);grid.AutoSize=false;grid.RowCount=7;
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        foreach(var h in new[]{40,32,90,167,46,0,44})grid.RowStyles.Add(h==0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,h));
        var top=new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty};grid.Controls.Add(top,0,0);
        top.Controls.Add(label("WhereError 后台资源",title,t.TextPrimary));
        var status=label("正在核对进程和健康检查记录…",body,t.TextMuted);status.Name="monitorStatus";
        grid.Controls.Add(status,0,1);
        var stats=Grid(3);stats.AutoSize=false;stats.RowCount=1;stats.RowStyles.Add(new RowStyle(SizeType.Percent,100));grid.Controls.Add(stats,0,2);
        var values=new Label[3];
        string[] labels={"私有内存合计","平均 CPU · 占整机","I/O 写入 · 折算每小时"};
        for(int i=0;i<3;i++){
            stats.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100/3f));
            var panel=new RoundedPanel{Dock=DockStyle.Fill,Padding=new Padding(15,10,12,7),Margin=new Padding(0,5,i==2?0:10,5),BackColor=t.Surface,Edge=t.Border};
            var caption=label(labels[i],body,t.TextMuted);caption.Dock=DockStyle.Top;caption.Height=22;
            values[i]=label("—",numbers,i==0?t.AccentTeal:t.TextPrimary);values[i].Name="monitorTotal"+i;
            panel.Controls.Add(values[i]);panel.Controls.Add(caption);stats.Controls.Add(panel,i,0);
        }
        var table=Grid(6);table.AutoSize=false;table.RowCount=4;table.Padding=new Padding(14,8,10,8);table.BackColor=t.Surface;
        table.Margin=new Padding(0,8,0,0);grid.Controls.Add(table,0,3);
        foreach(int w in new[]{22,15,18,13,12,20})table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,w));
        string[] heads={"进程","平均 CPU","私有内存","句柄","线程","区间写入"},names={"记录服务","传感器服务","后台托盘"};
        var cells=new Label[3,5];
        for(int i=0;i<4;i++){
            table.RowStyles.Add(new RowStyle(SizeType.Percent,25));
            for(int j=0;j<6;j++){
                var cell=label(i==0?heads[j]:j==0?names[i-1]:"—",j==0 && i>0?bold:body,i==0?t.TextMuted:t.TextSecondary);
                if(i>0 && j>0)cells[i-1,j-1]=cell;
                table.Controls.Add(cell,j,i);
            }
        }
        grid.Controls.Add(label("内存、句柄与线程为打开或手动刷新时的快照。写入含管道等进程 I/O，折算值不代表实际磁盘写入量。\r\n仅合计后台三进程，另开的界面未计入。采样约每分钟一次，缺失数据标为 —。",body,t.TextMuted),0,4);
        var health=label("",body,t.TextSecondary);health.Name="monitorHealth";health.BackColor=t.Surface;health.Padding=new Padding(14,4,14,4);
        grid.Controls.Add(health,0,5);
        var foot=new Panel{Dock=DockStyle.Fill,Margin=new Padding(0,10,0,0)};
        var size=label("按需统计本机记录、报告和当前用户的本地数据。",body,t.TextMuted);
        var disk=new FlatActionButton{Name="monitorStorage",Text="统计数据大小",Dock=DockStyle.Right,Width=126};
        disk.Click+=async (s,e)=>{
            disk.Enabled=false;
            try{
                var result=await Task.Run(()=>SelfMonitor.Storage(Recorder.DefaultRoot,Tracking.Folder));
                if(!view.IsDisposed)size.Text=result;
            }catch(Exception){if(!view.IsDisposed)size.Text="无法完成本地统计。";}
            finally{if(!view.IsDisposed)disk.Enabled=true;}
        };
        foot.Controls.Add(size);foot.Controls.Add(disk);grid.Controls.Add(foot,0,6);
        var reload=new FlatActionButton{Name="monitorRefresh",Text="刷新快照",Dock=DockStyle.Right,Width=112,Variant=ActionStyle.Primary};
        top.Controls.Add(reload);
        Func<Task> update=async ()=>{
            reload.Enabled=false;
            try{
                var data=await Task.Run(read);
                if(view.IsDisposed)return;
                status.Text=data.stamp+"    /    "+data.Range();
                values[0].Text=data.complete?(data.items.Sum(x=>x.current.privateBytes)/1048576.0).ToString("F2")+" MiB":"—";
                values[1].Text=data.rates?data.items.Sum(x=>x.cpu).ToString("F3")+"%":"—";
                values[2].Text=data.rates?(data.items.Sum(x=>x.write)*TimeSpan.TicksPerHour/(data.items[0].to-data.items[0].from)).ToString("F2")+" MiB":"—";
                for(int i=0;i<3;i++){
                    var item=data.items[i];var c=item.current;
                    cells[i,0].Text=item.cpu>=0?item.cpu.ToString("F3")+"%":"—";
                    cells[i,1].Text=c==null?"—":(c.privateBytes/1048576.0).ToString("F2")+" MiB";
                    cells[i,2].Text=c==null?"—":c.handles.ToString();
                    cells[i,3].Text=c==null?"—":c.threads.ToString();
                    cells[i,4].Text=item.write>=0?item.write.ToString("F3")+" MiB":"—";
                }
                long now=DateTime.UtcNow.Ticks;
                string mode=latestScene!=null && now>=latestScene.to && now-latestScene.to<60*TimeSpan.TicksPerSecond?
                    "最近帧窗口　"+(latestScene.mode??"模式未知")+"　"+(latestScene.state??""):"近期帧窗口未确认";
                health.Text=mode+"\r\n"+data.health;
            }catch(Exception){if(!view.IsDisposed)status.Text="未能刷新快照，已有数值仅供回看。";}
            finally{if(!view.IsDisposed)reload.Enabled=true;}
        };
        reload.Click+=async (s,e)=>await update();
        view.Shown+=async (s,e)=>await update();
        view.Controls.Add(grid);
        return view;
    }
}
