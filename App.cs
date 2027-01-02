using System;
using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyProduct("WhereError")]
[assembly: System.Reflection.AssemblyVersion("3.7.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("3.7.0.0")]

internal sealed class MonitorService : ServiceBase {
    Thread worker;
    internal MonitorService(){ServiceName="WhereError";CanShutdown=true;AutoLog=false;}
    protected override void OnStart(string[] args){
        Recorder.Shutdown.Reset();
        worker=new Thread(delegate(){
            int result=Recorder.Run(new[]{"record"});
            if(result!=0)Environment.Exit(result);
        });
        worker.Start();
    }
    protected override void OnStop(){Recorder.Shutdown.Set();if(worker!=null)worker.Join(10000);}
    protected override void OnShutdown(){RunReports.SystemStopping=true;OnStop();}
}
internal static class App {
        [System.Runtime.InteropServices.DllImport("user32",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int RegisterWindowMessage(string name);
    [System.Runtime.InteropServices.DllImport("user32")]
    static extern bool PostMessage(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam);
    internal static readonly int ShowWindowMessage=RegisterWindowMessage("WhereError.ShowDashboard.1");
    internal const string ServiceName="WhereError";
    internal static readonly string InstallDir=Path.GetDirectoryName(Recorder.DefaultRoot);
    internal static readonly string RuntimeDir=Path.Combine(InstallDir,"Runtime-4.1");
    internal static readonly string Installed=Path.Combine(RuntimeDir,"WhereError.exe");
    // v2.3 also used Runtime-4.1. Refresh the installed tray executable on upgrade.
    const string SetupRevision="28";
    internal static bool SetupCurrent(string path){
        try{return File.ReadAllText(path).Trim()==SetupRevision;}
        catch(IOException){return false;}
        catch(UnauthorizedAccessException){return false;}
    }
    internal static bool HasSensors(){
        using(var k=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\WhereErrorSensors"))
            return k!=null && SetupCurrent(Path.Combine(RuntimeDir,"setup-complete"));
    }
    static void StopService(string name){
        using(var svc=new ServiceController(name)){
            if(svc.Status==ServiceControllerStatus.Stopped)return;
            if(svc.Status!=ServiceControllerStatus.StopPending)svc.Stop();
            svc.WaitForStatus(ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(25));
        }
    }
    internal static bool Exists(){
        using(var k=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\WhereError"))return k!=null;
    }
    internal static bool Automatic(){
        using(var k=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\WhereError"))
            return k!=null && Convert.ToInt32(k.GetValue("Start"))==2;
    }
    static void Sc(string args){
        var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"sc.exe"),args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
        using(var p=Process.Start(info)){string output=p.StandardOutput.ReadToEnd();p.WaitForExit();if(p.ExitCode!=0)throw new IOException(output);}
    }
    static void TrayStartup(bool enabled){
        string linkPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),"WhereError.lnk");
        if(!enabled){File.Delete(linkPath);return;}
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic link=shell.CreateShortcut(linkPath);link.TargetPath=Installed;link.Arguments="--tray";link.WorkingDirectory=RuntimeDir;link.Save();
    }
    static void Configure(string command){
        if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
            throw new UnauthorizedAccessException("配置系统服务需要管理员权限。");
        if(command=="deep5" || command=="deep15" || command=="deep30" || command=="deep0"){
            if(!HasSensors())throw new IOException("请先更新记录服务。");
            RunReports.Write(Tracking.DeepFile,DateTime.UtcNow.AddMinutes(int.Parse(command.Substring(4))).Ticks.ToString());
            return;
        }
        if(command=="enable" || command=="disable"){
            Sc("config WhereError start= "+(command=="enable"?"auto":"demand"));TrayStartup(command=="enable");return;
        }
        bool installing=command=="install";
        if(installing){
            Directory.CreateDirectory(RuntimeDir);
            Bundle.PrepareDriver(RuntimeDir);
            bool resumeRecording=true;
            if(Exists()){
                using(var previous=new ServiceController(ServiceName))resumeRecording=previous.Status!=ServiceControllerStatus.Stopped;
                StopService(ServiceName);
            }
            using(var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\WhereErrorSensors"))
                if(key!=null)StopService(SensorService.NameOnSystem);
            Bundle.Extract(RuntimeDir);
            if(!string.Equals(Application.ExecutablePath,Installed,StringComparison.OrdinalIgnoreCase))File.Copy(Application.ExecutablePath,Installed,true);
            var dir=Directory.CreateDirectory(Recorder.DefaultRoot);
            var acl=dir.GetAccessControl();
            acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalServiceSid,null),FileSystemRights.Modify,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
            dir.SetAccessControl(acl);
            string image="\"\\\""+Installed+"\\\" ";
            using(var k=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\WhereErrorSensors")){
                Sc((k==null?"create ":"config ")+SensorService.NameOnSystem+" binPath= "+image+"sensors\" start= demand obj= LocalSystem");
            }
            Sc("failure WhereErrorSensors reset= 86400 actions= restart/10000/restart/60000");
            if(!Exists())Sc("create WhereError binPath= "+image+"service\" start= auto obj= \"NT AUTHORITY\\LocalService\" depend= WhereErrorSensors DisplayName= \"WhereError Recorder\"");
            else Sc("config WhereError binPath= "+image+"service\" depend= WhereErrorSensors");
            Sc("failure WhereError reset= 86400 actions= restart/10000/restart/60000");
            string shortcut=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),"WhereError.lnk");
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic link=shell.CreateShortcut(shortcut);link.TargetPath=Installed;link.Save();
            TrayStartup(Automatic());
            command=resumeRecording?"start":"installed";
        }
        using(var service=new ServiceController(ServiceName)){
            if(command=="start" && service.Status!=ServiceControllerStatus.Running){service.Start();service.WaitForStatus(ServiceControllerStatus.Running,TimeSpan.FromSeconds(20));}
            if(installing)File.WriteAllText(Path.Combine(RuntimeDir,"setup-complete"),SetupRevision);
            if(command=="stop" && service.Status!=ServiceControllerStatus.Stopped){service.Stop();service.WaitForStatus(ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(20));}
            if(command=="stop" && HasSensors())StopService(SensorService.NameOnSystem);
            if(command=="remove"){
                if(service.Status!=ServiceControllerStatus.Stopped){service.Stop();service.WaitForStatus(ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(20));}
                TrayStartup(false);
                Sc("delete WhereError");
                using(var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\WhereErrorSensors"))
                    if(key!=null){StopService(SensorService.NameOnSystem);Sc("delete WhereErrorSensors");}
                File.Delete(Path.Combine(RuntimeDir,"setup-complete"));
                File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),"WhereError.lnk"));
            }
        }
    }
    [STAThread] static int Main(string[] args){
        bool trayOnly=args.Length==1 && args[0]=="--tray";
        if(args.Length==0 || trayOnly)return Desktop(trayOnly);
        return Command(args);
    }
    static int Command(string[] args){
        if(args.Length==3 && args[0]=="--panel"){
            int route;
            if(!int.TryParse(args[1],out TrayHost.OwnerPid) || TrayHost.OwnerPid<=0 || !int.TryParse(args[2],out route) || route<0 || route>3)return 2;
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            using(var page=new Dashboard(route==0)){
                if(route!=0)page.Shown+=(s,e)=>page.BeginInvoke(new Action(()=>page.Route(route)));
                Application.Run(page);
            }
            return 0;
        }
        {
            if(args[0]=="clean" && args.Length==3){
                try{ReportFiles.Clean(Recorder.DefaultRoot,int.Parse(args[1]),args[2]);return 0;}catch(Exception){return 1;}
            }
            if(args[0]=="dump-read" && args.Length==2)return DumpReader.Output(args[1]);
            if(args[0]=="delete-report" && args.Length==2){
                try{ReportFiles.Delete(Recorder.DefaultRoot,args[1]);return 0;}
                catch(Exception e){MessageBox.Show(e.Message,"WhereError",MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}
            }
            if(args[0]=="sensorprobe")return SensorService.Probe(args.Length>1 && args[1]=="temperatures");
            if(args[0]=="sensors"){ServiceBase.Run(new SensorService());return 0;}
            if(args[0]=="service"){ServiceBase.Run(new MonitorService());return 0;}
            if(args[0]=="settings" && args.Length==2){
                try{Configure(args[1]);return 0;}catch(Exception e){MessageBox.Show(e.Message,"WhereError",MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}
            }
            return Recorder.Run(args);
        }
    }
    static int Desktop(bool trayOnly){
        bool first;
        using(var instance=new Mutex(true,@"Local\WhereError.Dashboard.v4.1",out first)){
            if(!first){if(!trayOnly)PostMessage(new IntPtr(0xffff),ShowWindowMessage,IntPtr.Zero,IntPtr.Zero);return 0;}
            using(var focus=new ForegroundTracker())using(var host=new TrayHost()){
                if(!trayOnly)host.Show(0);
                host.Run();
            }
        }
        return 0;
    }
}
