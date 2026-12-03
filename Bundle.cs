using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using Microsoft.Win32;

internal static class Bundle {
    internal static void Extract(string folder){
        Directory.CreateDirectory(folder);
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("hardware.zip"))
        using(var archive=new ZipArchive(stream)){
            foreach(var entry in archive.Entries){
                string file=entry.Name;
                if(file!=entry.FullName)continue;
                if(file=="LibreHardwareMonitor.exe.config")file="WhereError.exe.config";
                else if(!file.EndsWith(".dll",StringComparison.OrdinalIgnoreCase) || file.StartsWith("Aga.") || file.StartsWith("OxyPlot") || file.Contains("TaskScheduler"))continue;
                using(var source=entry.Open())
                using(var target=File.Create(Path.Combine(folder,file)))source.CopyTo(target);
            }
        }
        Copy("hardware-license",Path.Combine(folder,"LibreHardwareMonitor-LICENSE.txt"));
        Copy("upstream-notices",Path.Combine(folder,"THIRD-PARTY-NOTICES.txt"));
        Copy("hardware-notices",Path.Combine(folder,"ThirdParty.txt"));
    }
    static void Copy(string resource,string path){
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
        using(var output=File.Create(path))stream.CopyTo(output);
    }
    internal static void PrepareDriver(string folder){
        using(var key=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO"))
        using(var service=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO")){
            Version version;
            if(service!=null && key!=null && Version.TryParse(Convert.ToString(key.GetValue("DisplayVersion")),out version) && version>=new Version(2,2,0))return;
        }
        string path=Path.Combine(folder,"PawnIO_setup.exe");Copy("pawnio",path);
        using(var p=Process.Start(new ProcessStartInfo(path,"-install -silent"){UseShellExecute=false,WorkingDirectory=folder})){
            p.WaitForExit();
            if(p.ExitCode==3010){System.Windows.Forms.MessageBox.Show("硬件驱动将在下次重启后就绪。","WhereError");return;}
            if(p.ExitCode!=0)throw new IOException("PawnIO 安装失败，代码 "+p.ExitCode+"。请检查 Windows 安装权限后重试。");
        }
    }
}
