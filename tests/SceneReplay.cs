using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;

internal static class SceneReplay {
    internal static void Live(){
        FollowupReplay.Live();
        var now=DateTime.UtcNow;
        var dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE-timeline-"+Guid.NewGuid())).FullName;
        try{
            var index=new RecentProblems(dir);
            var probe=new ProblemFact{key="preview",incident="preview",app="Windows",kind="现场预览",occurred=now.AddSeconds(-20).Ticks};
            var timer=Stopwatch.StartNew();
            var model=new IncidentScene(index,probe);
            model.Load(Recorder.DefaultRoot,true);
            var rows=model.Rows();
            Check(rows.Length<=64 && rows.All(f=>Math.Abs(f.occurred-probe.occurred)<=TimeSpan.TicksPerSecond*90),"bounded live local scene");
            Console.WriteLine("Real scene ms "+timer.ElapsedMilliseconds+" rows "+rows.Length+" network "+rows.Count(f=>f.kind=="网关与公网探测")+" gaps "+model.note);
            var isolated=Path.Combine(dir,"index");
            var real=new RecentProblems(isolated);
            real.Load(Recorder.DefaultRoot,64,false);
            real.HealthEvents(now);
            var desktop=real.facts.Where(f=>f.kind=="桌面帧间隔").ToArray();
            var cards=ProblemCard.Build(real,isolated,0);
            Check(!real.facts.Any(f=>f.kind=="游戏卡顿" && AutoMonitor.Desktop(f.app)) &&
                !desktop.Any(f=>cards.Any(c=>c.key==f.key)),"known desktop redraws are not promoted on the live home page");
            Console.WriteLine("Real desktop context "+desktop.Length+" game incidents "+real.facts.Count(f=>f.kind=="游戏卡顿"));
            var warm=new RecentProblems(isolated);
            warm.Load(Recorder.DefaultRoot,64,false);
            Check(!warm.facts.Any(f=>f.kind=="游戏卡顿" && AutoMonitor.Desktop(f.app)),"cached reports also honor desktop exclusions");
            var group=real.Groups(false).FirstOrDefault();
            if(group!=null){
                var follow=new Followup(real,group[0],isolated);
                follow.Load(Recorder.DefaultRoot,true);
                var files=follow.Export(follow.items.FirstOrDefault());
                string zip=Path.Combine(dir,"issue.zip");
                FaultPackage.Save(zip,files);
                Func<string> snapshot=()=>string.Join("|",Directory.GetFiles(isolated,"*",SearchOption.AllDirectories)
                    .OrderBy(x=>x).Select(x=>x+File.GetLastWriteTimeUtc(x).Ticks));
                var saved=snapshot();
                var imported=FaultPackage.Import(zip);
                Check(saved==snapshot() && imported[IssuePackage.FileName].SequenceEqual(files[IssuePackage.FileName]),"real local issue round trip without index changes");
                Console.WriteLine("Real issue ZIP bytes "+new FileInfo(zip).Length);
            }
            using(var search=new System.Management.ManagementObjectSearcher("SELECT PNPDeviceID FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'USB%' OR PNPDeviceID LIKE 'PCI%'"))
            using(var devices=search.Get()){
                int n=0,named=0,weak=0;
                foreach(System.Management.ManagementObject item in devices){
                    var d=DeviceEvidence.Read(new Fact{fields=new Dictionary<string,string>{{"DeviceInstanceId",Convert.ToString(item["PNPDeviceID"])}}});
                    if(d.bus=="")continue;
                    if(d.label.Contains("当前设备名称"))named++;
                    if(d.identity=="")weak++;
                    if(++n==32)break;
                }
                Console.WriteLine("Real device sample "+n+" resolved "+named+" location only "+weak);
            }
        }finally{Directory.Delete(dir,true);}
    }
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);}
    internal static void Run(bool ui){
        FollowupReplay.Run(ui);
        var dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE-scene-"+Guid.NewGuid())).FullName;
        try{
            DateTime at=new DateTime(2026,12,3,11,12,20,DateTimeKind.Utc);
            var origin=at.AddHours(-1);
            var reports=new RunReports(dir,origin);reports.Initialize();
            var display=new Fact{provider="Display",id=4101,record=74,time=at.AddSeconds(-4)};
            foreach(var app in new[]{"Editor.exe","Browser.exe"}){
                var crash=new Fact{time=at,provider="Application Error",id=1000,record=app=="Editor.exe"?1:2,
                    fields=new Dictionary<string,string>{{"AppName",app},{"AppVersion","1.0"}}};
                reports.Add(crash,app=="Editor.exe"?new List<Fact>{display}:new List<Fact>());
            }
            var index=new RecentProblems(dir);index.Load(dir,64,true);
            var anchor=index.facts.Single(f=>f.app=="Editor.exe");
            var other=index.facts.Single(f=>f.app=="Browser.exe");
            var driver=IncidentScene.Event(display,at,false);
            index.facts.Add(driver);
            var scene=new IncidentScene(index,anchor);scene.Load(dir,false);scene.Add(driver);
            Check(index.Groups(false).Length==3 && scene.Rows().Length==2,"two simultaneous crashes stay independent from driver recovery");
            Check(IncidentScene.Referenced(anchor,driver) && IncidentScene.Referenced(driver,anchor) &&
                !IncidentScene.Referenced(other,driver),"direct citation distinguished from coincidence");
            index.ToggleLink(anchor,driver);
            index.facts.Remove(driver);
            var replay=new IncidentScene(index,anchor);replay.Load(dir,false);
            var restored=replay.Rows().Single(f=>f.links==driver.links);
            Check(index.Detached(anchor,restored) && restored.gap.Contains("原报告"),"retained report citation honors pair removal after system log rotation");
            index.facts.Add(driver);
            index.Set(driver,"hide");
            var hidden=new IncidentScene(index,anchor);hidden.Load(dir,false);
            Check(!hidden.Rows().Any(f=>f.links==driver.links),"excluded event not reintroduced by saved reference");
            index.Set(driver,"");
            var restart=new RecentProblems(dir);
            Check(restart.Detached(driver,anchor) && !restart.Detached(other,driver) && restart.Choice(driver)=="","symmetric pair removal persists without hiding another incident");
            index.ToggleLink(driver,anchor);
            Check(!new RecentProblems(dir).Detached(anchor,driver),"restore incident association");
            var sleep=IncidentScene.Event(new Fact{provider="Microsoft-Windows-Kernel-Power",id=42,time=at.AddSeconds(-2)},at,false);
            scene.Add(sleep);
            Check(!scene.Rows().Contains(driver) && scene.Rows().Contains(sleep),"cannot join through sleep");
            var wake=IncidentScene.Event(new Fact{provider="Microsoft-Windows-Power-Troubleshooter",id=1,time=at.AddSeconds(2)},at,false);
            scene.Add(wake);
            var frames=new[]{new FrameScene{from=at.AddSeconds(-1).Ticks,to=at.Ticks,gameStart=1,app="Game",state="已采样"},
                new FrameScene{from=at.AddSeconds(3).Ticks,to=at.AddSeconds(7).Ticks,gameStart=1,app="Game",state="已采样"}};
            scene.Frames(frames);
            Check(!scene.Rows().Any(f=>f.kind=="同进程再次提交帧"),"wake is not evidence of frame recovery");
            display.time=at;
            var frameView=new IncidentScene(index,IncidentScene.Event(display,at,false));
            frameView.Frames(frames);
            Check(frameView.Rows().Any(f=>f.kind=="同进程再次提交帧"),"same process resumes frame submission");
            frames[1].gameStart=2;
            frameView=new IncidentScene(index,anchor);frameView.Frames(frames);
            Check(!frameView.Rows().Any(f=>f.kind=="同进程再次提交帧"),"restarted game is not recovery");
            var plug=new Fact{provider="Microsoft-Windows-Kernel-PnP",id=420,time=at,fields=new Dictionary<string,string>{
                {"DeviceInstanceId",@"USB\VID_1234&PID_5678\6&ABCDEF&0&1"},{"Problem","0xA"}}};
            var removed=IncidentScene.Event(plug,at,true);
            Check(removed.kind=="USB 设备移除" && removed.signature=="","USB removal is context only");
            plug.id=411;
            Check(IncidentScene.Event(plug,at,true).signature=="","shared USB location cannot imply recurring device");
            plug.fields["DeviceInstanceId"]=@"USB\VID_1234&PID_5678\SN239880";
            var device=IncidentScene.Event(plug,at,true);
            Check(device.signature=="0xA" && device.identity.Length==64 && !device.source.Contains("SN239880"),"strong device and error signature required");
            var tracking=new RecentProblems(dir);tracking.facts.Add(device);
            var check=new Followup(tracking,device,dir);
            var pivot=new Followup.Change{utc=at.AddSeconds(2)};
            plug.id=410;plug.time=at.AddSeconds(4);check.ObserveStart(plug);
            Check(check.View(pivot).Contains("暂未复现"),"same device startup after change");
            plug.id=411;plug.time=at;
            plug.detail="USBHUB3";
            Check(IncidentScene.Event(plug,at,true).signature=="","hub identity not used for downstream device grouping");
            plug.detail=null;plug.fields["Problem"]="0x0000";
            Check(IncidentScene.Event(plug,at,true).signature=="","zero status not a recurring error signature");
            plug.fields["Problem"]="0xA";plug.fields["DeviceInstanceId"]=@"PCI\VEN_1002&DEV_1234\4&EXAMPLE&0";
            var pci=IncidentScene.Event(plug,at,true);
            Check(pci.source.Contains("VEN_1002") && pci.identity=="" && pci.signature=="","PCI device model and position cannot prove identity");
            var storage=IncidentScene.Event(new Fact{provider="stornvme",id=129,time=at},at,false);
            var hardware=IncidentScene.Event(new Fact{provider="Microsoft-Windows-WHEA-Logger",id=17,time=at},at,false);
            Check(storage.source.Contains("超时") && hardware.gap.Contains("桥接") && hardware.signature=="","storage and bridge facts do not imply component blame");
            string file=Path.Combine(dir,"reports",RunReports.FileStamp(at)+"_启动时发现上次异常中断_整机诊断报告_"+Recorder.BootKey(at)+".txt");
            string body="本次启动（本地时间） "+RunReports.Stamp(at)+"\r\n已确认：Windows 报告蓝屏，停止码 0x116。";
            File.WriteAllText(file,body);
            var unknown=ProblemFact.Parse(file,body,0,at.AddMinutes(1).Ticks);
            var noTime=new IncidentScene(index,unknown);noTime.Load(dir,false);
            Check(unknown.kind=="蓝屏" && unknown.timeBasis=="仅发现时间" && noTime.Rows().Length==0,"discovery time cannot stand in for interruption");
            body+="\r\nWindows 6008 估计中断于 "+RunReports.Stamp(at.AddMinutes(-2))+"。";
            File.WriteAllText(file,body);
            var machine=ProblemFact.Parse(file,body,0,at.AddMinutes(1).Ticks);
            Check(machine.timeBasis=="估计中断" && machine.found-machine.occurred==TimeSpan.FromMinutes(2).Ticks,"estimated interruption and next boot remain distinct");
            var network=ProblemFact.Parse("sample_自动卡顿线索.txt","WhereError · 自动卡顿线索　"+RunReports.Stamp(at)+"\r\n本次判断　网络波动集中在公网方向。",0,at.Ticks);
            var location="同期 WHEA 设备　PCI\\EXAMPLE/1/2/3/4";
            File.WriteAllText(Path.Combine(dir,"reports","2026-12-01_01-00-00_整机诊断报告_old.txt"),location);
            Check(Analysis.CompareReboots(Path.Combine(dir,"reports"),file,location).Contains("不能确认同一硬件"),"matching PCI location is not a hardware identity");
            Check(network.source.Contains("路由器出口") && network.gap.Contains("不能证明"),"public probe attribution remains limited");
            var samples=Enumerable.Range(0,6).Select(i=>new NetRound{at=at.AddSeconds(i*5),hasRoute=true,path="local",comparable=true,
                first=i<4?10:200,second=i<4?11:220,gateway=1}).ToArray();
            var spike=ProbeBurst.Find(samples);
            Check(NetworkScene.Explain(NetworkScene.Tag(samples,spike,null,false)).Contains("上游"),"shared network scene retains upstream scope");
            samples[4].gateway=samples[5].gateway=80;
            Check(NetworkScene.Explain(NetworkScene.Tag(samples,spike,null,false)).Contains("本地链路"),"shared network scene identifies gateway degradation");
            samples[5].errors=1;
            Check(NetworkScene.Explain(NetworkScene.Tag(samples,spike,null,false)).Contains("本机接口"),"interface counters take precedence");
            Check(NetworkScene.Explain(NetworkScene.Tag(samples,spike,null,true)).Contains("不能跨段"),"route change breaks comparisons");
            samples[5].errors=0;samples[4].first=samples[5].first=-1;
            Check(NetworkScene.Explain(NetworkScene.Tag(samples,null,null,false)).Contains("一个探测目标"),"single failed public target does not establish outage");
            Check(NetworkScene.Archive("本次判断　网络波动集中在公网方向。\r\n进程流量覆盖　覆盖 0/2 轮。").Contains("覆盖 0/2"),"archived network context retains missing process coverage");
            File.WriteAllText(Path.Combine(dir,NetworkMonitor.ReportName),RunReports.Stamp(at)+"  网关 1 ms / 公网 A 20 ms / B 18 ms");
            var netView=new IncidentScene(index,anchor);netView.Load(dir,false);
            Check(netView.Rows().Any(f=>f.kind=="网关与公网探测" && f.source.Contains("仅一个应用")),"normal probe replies cannot diagnose a specific remote app");
            File.Delete(Path.Combine(dir,NetworkMonitor.ReportName));
            Check(EvidenceGrade.For(null)==EvidenceGrade.Missing && EvidenceGrade.Association(7,10,10,3,3)==EvidenceGrade.Strong && EvidenceGrade.Association(6,10,10,3,3)==EvidenceGrade.Possible,"graded claims");
            if(ui){
                using(var page=new Dashboard(false))
                using(var dialog=page.SceneWindow(dir,index,anchor,false)){
                    dialog.ShowInTaskbar=false;dialog.Opacity=0;dialog.Show(page);
                    var rows=(ListBox)dialog.Controls.Find("sceneRows",true).Single();
                    var button=(Button)dialog.Controls.Find("toggleLink",true).Single();
                    var detached=(CheckBox)dialog.Controls.Find("showDetached",true).Single();
                    var timeout=Stopwatch.StartNew();
                    while(rows.Items.Count==0 && timeout.ElapsedMilliseconds<5000){Application.DoEvents();System.Threading.Thread.Sleep(10);}
                    Check(!button.Enabled && rows.Items.Count==3 && rows.Items[0].ToString().Contains("报告引用"),"shared incident timeline loads");
                    Check(Dashboard.RelativeTime(anchor,driver).Contains("提前"),"relative event time");
                    rows.SelectedIndex=0;button.PerformClick();Check(rows.Items.Count==2,"scene detach UI");
                    detached.Checked=true;button.PerformClick();detached.Checked=false;
                    Check(rows.Items.Count==3 && !index.Detached(driver,anchor),"scene restore UI");
                    dialog.Close();
                }
            }
        }finally{Directory.Delete(dir,true);}
    }
}
