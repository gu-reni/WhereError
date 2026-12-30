using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

internal sealed partial class Dashboard {
    // Keep only chart values. Full samples may contain hundreds of hardware readings.
    sealed class PointSample {
        internal long At,Frame;
        internal string FrameState;
        internal FrameScene Scene;
        internal double Cpu,Gpu;
        internal int Count;
    }
    readonly List<PointSample> trend=new List<PointSample>();
    bool loadingTrend;
    long through;
    string trendFile;
    long trendOffset;
    static List<PointSample> ReadTrend(string directory,long after,long end,string previousFile,long offset){
        var result=new List<PointSample>();
        foreach(string file in Directory.GetFiles(directory,"*.log").OrderByDescending(p=>p).Take(8)){
            string tail;
            using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                // On incremental reads, only decode the new tail, including across file rotation.
                if(file==previousFile && offset>0 && offset<=stream.Length)stream.Position=offset;
                using(var reader=new StreamReader(stream))tail=reader.ReadToEnd();
            }
            foreach(string line in tail.Split('\n').Reverse()){
                var sample=Recorder.Decode(line);
                if(sample==null || sample.metrics==null || sample.utc>end)continue;
                if(sample.utc<=after)return result;
                result.Add(new PointSample{At=sample.utc,Cpu=Metrics.TemperatureValue(sample.metrics,true),
                    Gpu=Metrics.TemperatureValue(sample.metrics,false),Count=sample.metrics.Count,
                    Scene=sample.scene,Frame=sample.scene==null?0:sample.scene.to,FrameState=sample.scene==null?null:sample.scene.state});
            }
            if(file==previousFile)break;
        }
        return result;
    }
    async void UpdateOverview(){
        if(!Visible || currentPage!=0)return;
        DrawMetrics();
        if(loadingTrend || latestFile==null || !running || lastReading.Ticks<=through ||
            DateTime.UtcNow-lastReading>TimeSpan.FromSeconds(30))return;
        loadingTrend=true;
        long end=lastReading.Ticks,after=Math.Max(through,end-TimeSpan.TicksPerMinute*5);
        string file=latestFile,previous=trendFile;
        long length=latestLength,offset=trendOffset;
        var dir=Path.GetDirectoryName(file);
        try{
            var data=await Task.Run(()=>ReadTrend(dir,after,end,previous,offset));
            if(IsDisposed || latestFile==null || Path.GetDirectoryName(latestFile)!=dir)return;
            var recent=data.FirstOrDefault(p=>p.Scene!=null && p.Frame>frameCheckedAt);
            if(recent!=null){
                latestScene=recent.Scene;frameCheckedAt=recent.Frame;
                lastFrameState=recent.FrameState+" · "+RunReports.Stamp(new DateTime(recent.Frame,DateTimeKind.Utc));
            }
            trend.AddRange(data);through=end;
            trendFile=file;trendOffset=length;
            if(Visible && currentPage==0)DrawMetrics();
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(InvalidOperationException){}
        finally{loadingTrend=false;}
    }
    static double[] Buckets(IEnumerable<PointSample> data,long end,int count,Func<PointSample,double> read){
        var values=Enumerable.Repeat(double.NaN,count).ToArray();
        foreach(var sample in data){
            long age=end-sample.At;
            if(age<0 || age>=TimeSpan.TicksPerMinute*5)continue;
            int slot=count-1-(int)(age*count/(TimeSpan.TicksPerMinute*5));
            double v=read(sample);
            if(double.IsNaN(values[slot]) || v>values[slot])values[slot]=v;
        }
        return values;
    }
    void DrawMetrics(){
        var now=DateTime.UtcNow;
        bool fresh=running && lastReading>=Recorder.Boot() && lastReading<=now && now-lastReading<TimeSpan.FromSeconds(30);
        trend.RemoveAll(p=>p.At<=now.AddMinutes(-5).Ticks);
        double load;
        string cpu=sensorValues.TryGetValue("CPU load %",out load)?"负载 "+load.ToString("0")+"%":"负载未知";
        var limits=sensorValues.Where(p=>p.Key.EndsWith("thermal limit")).Select(p=>p.Value).ToArray();
        bool limited=limits.Contains(1d);
        string gpu=limited?"热限制已触发":limits.Length>0?"无热限制":"热限制未知";
        var state=!installed?"未启用":running?"等待采样":"已暂停";
        DrawTemperature(cpuCard,true,Buckets(trend,now.Ticks,30,p=>p.Cpu),fresh,cpu,state,false);
        DrawTemperature(gpuCard,false,Buckets(trend,now.Ticks,30,p=>p.Gpu),fresh,gpu,state,limited);
        var counts=Buckets(trend,now.Ticks,7,p=>p.Count);
        var peak=Math.Max(sensorValues.Count,counts.Where(v=>!double.IsNaN(v)).DefaultIfEmpty(0).Max());
        var frame=trend.Where(p=>p.Frame>now.AddMinutes(-1).Ticks).OrderByDescending(p=>p.Frame).FirstOrDefault();
        string frameState=frame==null || frameCheckedAt>frame.Frame?
            (frameCheckedAt>now.AddMinutes(-1).Ticks?lastFrameState:null):frame.FrameState;
        bool network=File.Exists(NetworkPath) && File.GetLastWriteTimeUtc(NetworkPath)>now.AddSeconds(-45);
        countCard.Set(fresh?sensorValues.Count.ToString():"—",fresh?(AutoMonitor.Active(latestScene,now.Ticks)?latestScene.automatic:"活跃"):state,fresh && (frameState??"").StartsWith("采集丢失"),
            !fresh?"帧探测 —":FrameLabel(frameState),
            !fresh?"网络探测 —":network?"网络已更新":"网络待更新",counts,fresh && peak>0?sensorValues.Count/peak:0);
    }
    static string FrameLabel(string state){
        if(string.IsNullOrEmpty(state))return "帧探测待采样";
        if(state.StartsWith(ProcessTraffic.Short))return ProcessTraffic.Short;
        if(state.StartsWith(ProcessTraffic.Edge))return "长间隔待确认";
        if(state.StartsWith("前台"))return state.Split(' ')[0];
        if(state.StartsWith("采集丢失") || state.StartsWith("采集失败"))return "帧采集丢失";
        if(state.StartsWith("已采样，发现帧异常"))return "帧探测异常";
        return state.StartsWith("已采样")?"帧探测已采样":"有效帧不足";
    }
    void DrawTemperature(OverviewMetric card,bool cpu,double[] series,bool fresh,string note,string state,bool limited){
        double v=fresh?Metrics.TemperatureValue(sensorValues,cpu):double.NaN;
        bool has=!double.IsNaN(v);
        double peak=series.Concat(new[]{v}).Where(n=>!double.IsNaN(n)).DefaultIfEmpty(double.NaN).Max();
        bool high=has && v>=(cpu?90:85);
        card.Set(has?v.ToString("0.#"):"—",!fresh?state:limited?"热限制":!has?"暂无读数":high?"偏高":"正常",
            fresh && (high || limited),"5 分钟峰值 "+(double.IsNaN(peak)?"—":peak.ToString("0.#")+" °C"),fresh?note:"",series,v/100);
    }

    static string Evidence(string path,string title){
        // Only inspect the beginning of the latest entry, never load the full report or its chart.
        try{
            var buffer=new char[4096];
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var reader=new StreamReader(file)){
                string head=new string(buffer,0,reader.ReadBlock(buffer,0,buffer.Length)).Split(new[]{RunReports.Divider},StringSplitOptions.None)[0];
                string pattern=title.Contains("整机")?@"停止码 0x[0-9A-Fa-f]+":title.Contains("游戏")?@"最长帧间隔 [0-9.]+ ms":
                    title.Contains("网络")?@"本次判断　([^\r\n]+)":@"Application (?:Error|Hang)\s*/\s*10(?:00|02)";
                var m=Regex.Match(head,pattern);
                if(m.Success)return m.Groups.Count>1?m.Groups[1].Value:m.Value.Replace(" / "," ");
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return "";
    }
    void ShowRecent(string[] recent,string caption){
        var parts=(caption??"").Split(new[]{'　'},2);
        string name=parts.Length>1?parts[1]:"故障报告";
        if(latestIncidentPath!=null && name=="游戏会话卡顿"){
            var game=FaultChart.ArchiveCaption(latestIncidentPath).Split(new[]{'　'},2);
            if(game.Length>1)name=game[1];
        }
        var labels=name.Split(new[]{" · "},2,StringSplitOptions.None);
        latestIncident.Enabled=latestIncidentPath!=null;
        latestIncident.Set(latestIncident.Enabled?"最近异常 · "+labels[0]:"最近异常 · 暂无记录",
            latestIncident.Enabled?(labels.Length>1?labels[1]+" · ":"")+parts[0]:"有新记录时将在这里显示");
        SetRowCount(recent.Length);
        for(int i=0;i<recent.Length;i++){
            string path=recent[i];
            var row=rows[i];
            var stamp=File.GetLastWriteTimeUtc(path);
            if(row.Path==path && stamp.Equals(row.Tag))continue;
            var fields=FaultChart.ArchiveCaption(path).Split(new[]{'　'},2);
            string title=fields.Length>1?fields[1]:"故障报告";
            var app=Regex.Match(title,@"^(软件崩溃|软件无响应)\s+(.+?\.exe)\b",RegexOptions.IgnoreCase);
            if(app.Success)title=app.Groups[1].Value+" · "+app.Groups[2].Value+(FaultChart.Daily(path)?" · 当日汇总":"");
            row.Bind(fields[0],title,Evidence(path,title),path);row.Tag=stamp;
        }
    }
    int visibleRows=-1;
    void SetRowCount(int n){
        historyCount.Text="共 "+n+" 条记录";historyEmpty.Visible=n==0;
        if(visibleRows==n)return;
        visibleRows=n;
        recentList.SuspendLayout();
        for(int i=0;i<rows.Length;i++){
            rows[i].Visible=i<n;
            rows[i].BringToFront();
        }
        recentList.ResumeLayout(true);
    }
}
