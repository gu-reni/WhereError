using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;

internal static class ResolutionGuideReplay {
    static void Check(bool ok,string text){
        if(!ok)throw new Exception("Guide: "+text);
        Console.WriteLine("PASS guide "+text);
    }
    static void Wait(Control c){
        var watch=Stopwatch.StartNew();
        while(!c.Enabled && watch.ElapsedMilliseconds<5000){Application.DoEvents();System.Threading.Thread.Sleep(10);}
        if(!c.Enabled)throw new Exception("guide failed to load");
    }
    internal static void Run(bool ui){
        var root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE-guide-"+Guid.NewGuid())).FullName;
        try{
            var at=DateTime.UtcNow.AddHours(-1);
            Func<int,string,ProblemFact> issue=(n,v)=>new ProblemFact{key="key"+n,incident="event"+n,identity="id1",signature="fault",
                app="Test.exe",kind="软件闪退",version=v,occurred=at.AddMinutes(n).Ticks,found=at.AddMinutes(n).Ticks,boot=""};
            var target=issue(0,"1.0");var other=issue(1,"2.0");
            var index=new RecentProblems(root);index.facts.Add(target);index.facts.Add(other);
            Func<ResolutionGuide> load=()=>new ResolutionGuide(root,root,index,target,false);
            var g=load();
            Check(g.Stage==0 && !g.CanUndo && g.Advice==target.Next,"start on one safe suggestion");
            g.Skip();g=load();
            Check(g.alternate && g.Advice!=target.Next && !File.Exists(Path.Combine(root,"followup.tsv")),"skip persists without repair");
            Check(!new ResolutionGuide(root,root,index,other,false).alternate,"independent versions");
            g.Skip();Check(!load().alternate,"restore original action");
            g.Record(at.AddMinutes(2));
            g=load();
            Check(g.Stage==1 && g.CanUndo && g.Title.Contains("不足") && g.values[1]=="0 次","no observed launch remains unverified");
            g.Skip();g=load();
            Check(g.Stage==0 && g.Changing && g.Advice!=target.Next,"switch incomplete trial without reporting a failure");
            g.Skip();g=load();Check(g.Stage==1 && g.attempt.utc==at.AddMinutes(2),"return to previous trial");
            var row=new AppUsage.Entry{identity="id1",version="1.0",born=at.AddMinutes(3).Ticks};
            for(int i=0;i<8;i++)AppUsage.Append(root,row,row.born+i*40000000L,row.born+(i+1)*40000000L);
            g=load();
            Check(g.Stage==1 && g.state=="暂未复现" && g.values[2].StartsWith("32") && g.Details.Contains("变更后"),"valid comparison distinct from confirmation");
            var stale=load();
            g.Record(at.AddMinutes(4));g=load();
            Check(g.Stage==2 && g.attempt!=g.latest && g.values[2].StartsWith("32"),"confirmation retains trial comparison");
            bool safe=false;
            try{stale.Undo();}catch(InvalidOperationException){safe=true;}
            Check(safe,"stale undo leaves newer marks intact");
            index.facts.Add(issue(5,"2.0"));Check(load().Stage==2,"different version cannot reopen");
            index.facts.Add(issue(6,"1.0"));g=load();
            Check(g.Stage==0 && g.Reopened && g.values[1]=="1 次","same signature reopens");
            g.Undo();g=load();Check(g.Reopened && !g.latest.resolved,"undo only newest wizard confirmation");
            g.Undo();g=load();Check(g.Stage==0 && g.latest==null,"undo trial restores first step");
            new Followup(index,other,root).Record(at.AddMinutes(7),"手动调整",false);
            Check(!new ResolutionGuide(root,root,index,other,false).CanUndo,"never undo external marks");
            var weak=issue(7,"");weak.identity="";weak.signature="";index.facts.Add(weak);
            new ResolutionGuide(root,root,index,weak,false).Record(at.AddMinutes(8));
            var single=new ResolutionGuide(root,root,index,weak,false);
            Check(single.Stage==1 && single.values[1]=="无法匹配" && single.Advice.Contains("自行确认"),"weak identity discloses gap");
            if(ui)foreach(var palette in new[]{UiTheme.LightMode,UiTheme.DarkMode}){
                using(var page=new Dashboard(false)){
                    page.Theme=palette;
                    using(var window=page.GuideWindow(root,root,index,target,false)){
                        window.ShowInTaskbar=false;window.Opacity=0;window.Size=window.MinimumSize;window.Show(page);
                        var skip=(Button)window.Controls.Find("guideSkip",true).Single();
                        var main=(Button)window.Controls.Find("guideRecord",true).Single();
                        var advice=window.Controls.Find("guideAdvice",true).Single();
                        Wait(main);
                        Check(skip.Visible && main.Visible && advice.Height>=42 && main.Bottom<=main.Parent.Height && window.BackColor==palette.CanvasBg,"minimum layout "+(palette.Dark?"dark":"light"));
                        skip.PerformClick();
                        Check(advice.Text!=target.Next,"fallback suggestion button");
                        main.PerformClick();Wait(main);
                        Check(skip.Text=="换个方法" && window.Controls.Find("guideUndo",true).Single().Visible && main.Text=="我已确认解决","attempt saved from UI");
                        window.Close();
                    }
                }
                load().Undo();
                load().Skip();
            }
        }finally{Directory.Delete(root,true);}
    }
}
