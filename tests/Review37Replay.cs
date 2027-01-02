using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Windows.Forms;
using System.Drawing;
internal static class Review37Replay {
    static void Check(bool ok,string what){
        if(!ok)throw new Exception("3.7 "+what);
        Console.WriteLine("PASS 3.7 "+what);
    }
    internal static AppClinic Demo(){
        var m=new AppClinic();var now=DateTime.UtcNow;
        string id=ProblemFact.Hash("Demo");
        var start=now.AddMinutes(-6);
        m.runs=new[]{start};
        var entries=new List<AppUsage.Entry>();
        for(int i=0;i<30;i++){
            var at=start.AddDays(-i).AddSeconds(-240);
            for(int j=0;j<20+i*11%29;j++)entries.Add(new AppUsage.Entry{identity=id,born=at.Ticks,from=at.AddSeconds(j*5).Ticks,to=at.AddSeconds(j*5+5).Ticks,version="2.0.0.0"});
        }
        for(int j=0;j<24;j++)entries.Add(new AppUsage.Entry{identity=id,born=start.Ticks,from=start.AddSeconds(j*5).Ticks,to=start.AddSeconds(j*5+5).Ticks,version="2.0.0.0"});
        m.usage=entries.OrderBy(x=>x.from).ToArray();
        m.history.facts=new[]{-2,1}.Select(i=>new ProblemFact{identity=id,app="Skyline Studio",kind="软件闪退",version="2.0.0.0",signature="demo",occurred=start.AddMinutes(i).Ticks}).ToArray();
        m.history.changes.Add(new HistoryInsights.Change{title="驱动首次观测",at=start});
        m.history.games=InsightsReplay.Demo(DateTime.Today).games;
        m.sensors=Enumerable.Range(0,14).SelectMany(i=>Enumerable.Range(0,4).Select(j=>new DeviceTrend.Reading{device="a",kind="CPU",value=56+i*7%11+j+(i<=6?10:0),at=now.AddDays(-i).AddMinutes(-j*10).Ticks,load=42})).ToArray();
        m.Build(now,new Dictionary<string,string>{{id,"Skyline Studio"}});
        return m;
    }
    internal static void Run(bool ui){
        var m=Demo();var now=DateTime.UtcNow;
        var power=new Fact{fields=new Dictionary<string,string>{{"OldSchemeGuid","381b4222-f694-41f0-9685-ff5bb260df2e"},{"NewSchemeGuid","8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"}}};
        Check(HistoryInsights.PowerChange(power).Contains("平衡 → 高性能"),"plan change");
        power.fields["OldSchemeGuid"]=power.fields["NewSchemeGuid"];
        Check(HistoryInsights.PowerChange(power)==null,"ignore duplicate plan");
        Check(m.apps.Length==1 && m.apps[0].faults.Length==2,"profile");
        Check(m.Trial(m.runs[0],now).Contains("再次出现"),"recurrence");
        Check(m.apps[0].Report(now).Contains("2.0.0.0"),"versions");
        var f=m.history.facts[0];
        var r=new Recap(f);
        r.scenes.Add(new FrameScene{from=f.occurred-4*10000000L,to=f.occurred,concentrated=true,pagingState=1});
        foreach(int i in new[]{-80,-75,-70,-4,-1,1})r.points.Add(new Sample{utc=f.occurred+i*10000000L,metrics=new Dictionary<string,double>{{Recap.Memory,i>=-4 && i<0?95:50}}});
        Check(SceneSignals.Correlate(r).Single().rank==3,"coinciding pressure");
        Check(SceneSignals.Timeline(r).Any(x=>x.title.Contains("回落")),"recovery");
        r.scenes[0].pagingState=2;Check(!SceneSignals.Correlate(r).Any(),"partial paging");
        f.timeBasis="仅发现时间";Check(SceneSignals.Timeline(r).Length==0,"unknown time");f.timeBasis=null;
        var dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE37-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            foreach(var row in m.usage.Take(5))AppUsage.Append(dir,row,row.from,row.to);
            Check(AppUsage.Read(dir,null).Count()==5,"anonymous index");
            AppClinic.Mark(dir,m.runs[0]);Check(AppClinic.ReadRuns(dir,now).Single()==m.runs[0],"trial resume");
        }finally{Directory.Delete(dir,true);}
        using(var map=System.IO.MemoryMappedFiles.MemoryMappedFile.CreateNew(null,SensorService.Capacity))
        using(var view=map.CreateViewAccessor()){
            var reader=new SensorService.Reader();
            var sample=r.points[0];
            SensorService.Write(view,sample);
            int n=view.ReadInt32(0);view.Write(0,0);
            Check(SensorService.Read(view,reader)==null,"unpublished marker rejected");
            view.Write(0,n);
            Check(SensorService.ReadPublished(view,reader).utc==sample.utc,"published packet accepted");
            view.Write(12,(byte)(view.ReadByte(12)^1));
            Check(SensorService.ReadPublished(view,reader)==null,"retry never accepts corruption");
        }
        byte[] packet=null;int length;
        foreach(var sample in r.points){
            var bytes=Recorder.PacketInto(sample,true,ref packet,out length,true);
            Check(bytes.Take(length).SequenceEqual(Recorder.Packet(sample,true)) && Recorder.Decode(Recorder.Utf8.GetString(bytes,0,length-1))!=null,"wire");
        }
        if(ui)using(var dash=new Dashboard(false,true))foreach(var theme in new[]{UiTheme.LightMode,UiTheme.DarkMode}){
            dash.Theme=theme;
            using(var view=dash.RecapWindow("",f,false,r)){
                view.Owner=dash;view.Opacity=0;view.Show();Application.DoEvents();
                var picker=(ComboBox)view.Controls.Find("sceneMoments",true).Single();
                Check(picker.Visible && picker.Items.Count>=3,"timeline markers");
                picker.SelectedIndex=1;Application.DoEvents();
                Check(picker.SelectedItem is SceneSignals.Mark,"timeline seek");
            }
            using(var win=dash.ClinicWindow(m)){
                win.Owner=dash;win.Opacity=0;win.Show();Application.DoEvents();
                for(int i=0;i<5;i++){
                    ((Button)win.Controls.Find("clinic"+i,true).Single()).PerformClick();Application.DoEvents();
                    var pane=win.Controls.Find("clinicResult",true).Single();
                    Check(pane.Visible && pane.Width>250 && pane.Text.Length>0,"clinic "+i);
                }
                using(var bmp=new Bitmap(win.Width,win.Height))win.DrawToBitmap(bmp,win.ClientRectangle);
            }
        }
    }
    internal static void Live(){
        var m=new AppClinic();m.Load();
        Check(m.apps.All(a=>a.id.Length==64),"local identities");
        Console.WriteLine("37 live profiles "+m.apps.Length+" foreground "+m.usage.Length+" readings "+m.sensors.Length);
    }
}
