using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Xml.Linq;

internal static class StartupReplay {
    static void Check(bool ok,string what){
        if(!ok)throw new Exception(what);
        Console.WriteLine("PASS startup "+what);
    }
    static Fact Popup(string title,string message){
        return new Fact{id=26,provider="Application Popup",fields=new Dictionary<string,string>{{"Caption",title},{"Message",message}}};
    }
    static Fact Policy(string path){
        return StartupDiagnosis.BlockedFile(XDocument.Parse(@"<Event><UserData><RuleAndFileData xmlns='urn:AppLocker'>
            <PolicyName>EXE</PolicyName><FilePath>"+path+@"</FilePath>
            <RuleName>private rule</RuleName><TargetUser>private user</TargetUser></RuleAndFileData></UserData></Event>"));
    }
    internal static void Run(bool ui){
        var image=Popup("Photo.exe - 应用程序错误","应用程序无法正常启动(0xc000007b)。");
        var missing=Popup("Paint.exe - 系统错误","由于找不到 helper.dll，无法继续执行代码。重新安装程序可能会解决此问题。");
        var en=Popup("Edit.exe - System Error","The code execution cannot proceed because common-2.dll was not found.");
        var noName=Popup("Edit.exe - Application Error","The application was unable to start correctly (0xC0000135).");
        Check(StartupDiagnosis.Parse(image).Reason=="0xc000007b" && StartupDiagnosis.Parse(noName).Reason=="0xc0000135","explicit localized codes");
        Check(StartupDiagnosis.Parse(missing).component=="helper.dll" && StartupDiagnosis.Parse(en).component=="common-2.dll","localized missing components");
        Check(StartupDiagnosis.Explain("0xc0000139").Contains("接口") && StartupDiagnosis.Explain("0xc0000142").Contains("初始化") &&
            StartupDiagnosis.Explain("0xc0000022").Contains("被拒绝") && StartupDiagnosis.Explain("0xc0000999").Contains("不足"),"known and unknown diagnostics");
        Check(StartupDiagnosis.Parse(Popup("Edit.exe - Application Error","The application was unable to start correctly (0x00000000)."))==null &&
            StartupDiagnosis.Parse(Popup("Edit.exe - 系统错误","找不到 helper.dll。"))==null &&
            StartupDiagnosis.Parse(Popup("Edit.exe - 系统错误",@"由于找不到 C:\Users\user\helper.dll，无法继续执行代码。"))==null &&
            StartupDiagnosis.Parse(Popup(@"C:\Users\me\Edit.exe - 系统错误",missing.fields["Message"]))==null,"no weak popup or path");
        var policy=Policy(@"C:\Users\private\Photo.exe");
        var audited=Policy(@"C:\Users\private\Photo.exe");audited.id=8003;
        var dll=Policy(@"C:\Users\private\helper.dll");
        var wrong=Policy(@"C:\Users\private\Photo.exe");wrong.fields["PolicyName"]="DLL";
        Check(StartupDiagnosis.Parse(audited)==null && StartupDiagnosis.Parse(dll)==null && StartupDiagnosis.Parse(wrong)==null,"audit and DLL blocks excluded");
        Check(StartupDiagnosis.Parse(policy).app=="Photo.exe" && policy.fields.Count==2,"AppLocker UserData fields allowlist");
        var flat=StartupDiagnosis.BlockedFile(XDocument.Parse(@"<Event><EventData><Data Name='FilePathBuffer'>%OSDRIVE%\Test\Edit.EXE</Data></EventData></Event>"));
        Check(StartupDiagnosis.Parse(flat).app=="Edit.EXE" && StartupDiagnosis.Parse(flat).identity=="","AppLocker alternate schema without inferred identity");
        string root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE-startup-"+Guid.NewGuid())).FullName;
        try{
            var boot=new DateTime(2026,3,2,10,0,0,DateTimeKind.Utc);
            var report=new RunReports(root,boot);report.Initialize();
            var none=new List<Fact>();
            var normal=new Fact{provider="Process Exit",id=1,record=101,time=boot.AddSeconds(40)};
            var crash=new Fact{provider="Application Error",id=1000,record=100,time=boot.AddSeconds(30),
                fields=new Dictionary<string,string>{{"AppName","Quick.exe"},{"ProcessCreationTime","0x"+boot.AddSeconds(28).ToFileTimeUtc().ToString("x")}}};
            Check(StartupDiagnosis.EarlyCrash(crash)!="" && StartupDiagnosis.Parse(crash)==null,"early crash stays a crash");
            crash.time=boot.AddSeconds(40);Check(StartupDiagnosis.EarlyCrash(crash)=="","late report is not a rapid exit");
            crash.time=boot.AddSeconds(20);Check(StartupDiagnosis.EarlyCrash(crash)=="","conflicting timestamps ignored");
            crash.time=boot.AddSeconds(30);
            foreach(var e in new[]{image,policy,missing,en,noName,audited,dll,wrong}){
                e.time=boot.AddSeconds(e==image || e==policy?60:e==missing?90:e==en?120:150);
                e.record=33;
            }
            var events=new[]{image,policy,missing,en,noName,audited,dll,wrong,normal,crash};
            foreach(var e in events)report.Add(e,none);
            var restart=new RunReports(root,boot);restart.Initialize();
            foreach(var e in events)restart.Add(e,none);
            Func<bool,RecentProblems> load=rebuild=>{var ix=new RecentProblems(root);ix.Load(root,64,rebuild);return ix;};
            var index=load(true);
            Check(index.Groups(false).Length==6 && index.facts.Count==6 && load(false).facts.Count==6,"same-time distinct channels survive replay and cache");
            var blocked=index.facts.Single(f=>f.startup=="AppLocker");
            Check(blocked.source.Contains("8004") && blocked.Next.Contains("管理员") && blocked.identity.Length==64 &&
                !blocked.ReadOriginal().Contains("private"),"policy recommendation and report privacy");
            Check(index.facts.Single(f=>f.kind=="软件闪退").source.Contains("5 秒") && index.facts.Count(f=>f.kind=="启动失败")==5,
                "early crash timeline and no false attribution");
            var component=index.facts.Single(f=>f.app=="Paint.exe");
            Check(component.source.Contains("helper.dll") && component.Next.Contains("官方") && StartupDiagnosis.Detail(component).Contains("找不到"),"card and detail include component evidence");
            string view=SymptomReport.Analyze("软件启动失败",missing.time.ToLocalTime(),root,"Paint.exe","");
            Check(view.Contains("最匹配记录") && view.Contains("helper.dll") && !view.Contains("Photo.exe"),"startup symptom filtered by executable");
            var legacy=ProblemFact.Parse(component.path,RunReports.Stamp(missing.time)+"  软件启动失败  Old.exe  0xc000007b  \r\n程序名称  Old.exe\r\nWindows 系统日志  Application Popup / 26 / 记录号 50\r\n",0,missing.time.Ticks);
            Check(legacy.Next.Contains("x64") && legacy.source.Contains("0xc000007b"),"v3.0 startup code with trailing spaces");
            var cursor=new EventProgress(root,boot,StartupDiagnosis.PolicyLog,StartupDiagnosis.PolicyFilter);
            bool read=false;
            cursor.Pump(boot.AddMinutes(10),e=>{},(from,to,filter,count,channel,newest)=>{
                read=count==33 && channel==StartupDiagnosis.PolicyLog && filter.Contains("8004");return new List<Fact>{policy};
            });
            Check(read && Directory.GetFiles(root,"*.cursor").Length==1,"bounded policy cursor with safe filename");
            ReportFiles.Delete(root,ReportFiles.Id(root,component.path));
            restart=new RunReports(root,boot);restart.Initialize();restart.Add(missing,none);
            Check(load(true).facts.All(f=>f.app!="Paint.exe"),"deletion survives startup replay");
        }finally{Directory.Delete(root,true);}
    }
    internal static void Live(){
        DateTime now=DateTime.UtcNow;
        foreach(string channel in new[]{StartupDiagnosis.PolicyLog,"System","Application"}){
            string filter=channel=="System"?"Provider[@Name='Application Popup'] and EventID=26":
                channel=="Application"?"Provider[@Name='Application Error'] and EventID=1000":StartupDiagnosis.PolicyFilter;
            try{
                var rows=Analysis.Events(now.AddDays(-30),now,filter,64,channel);
                Console.WriteLine("Real startup "+channel+" sampled "+rows.Count+" explicit "+rows.Count(e=>StartupDiagnosis.Parse(e)!=null)+
                    " early crash "+rows.Count(e=>StartupDiagnosis.EarlyCrash(e)!=""));
            }catch(EventLogException){Console.WriteLine("Startup channel unavailable "+channel);}
            catch(UnauthorizedAccessException){Console.WriteLine("Startup channel permission denied "+channel);}
        }
    }
}
