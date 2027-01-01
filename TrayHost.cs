using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Keep the foreground hook and its identity stable when the optional UI is closed.
internal sealed class TrayHost : NativeWindow,IDisposable {
    internal static int OwnerPid;
    internal static readonly int PanelMessage=RegisterWindowMessage("WhereError.Panel.33");
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int RegisterWindowMessage(string name);
    [DllImport("user32")] static extern bool PostMessage(IntPtr hwnd,int msg,IntPtr w,IntPtr l);
    [DllImport("user32")] static extern bool AllowSetForegroundWindow(int pid);
    readonly NotifyIcon icon=new NotifyIcon();
    readonly ContextMenuStrip menu=new ContextMenuStrip();
    readonly Icon mark;
    Process panel;
    internal TrayHost(){
        CreateHandle(new CreateParams{Caption="WhereError.PrivateTray",Style=0});
        using(var s=typeof(App).Assembly.GetManifestResourceStream("mark.ico"))mark=new Icon(s,SystemInformation.SmallIconSize);
        icon.Icon=mark;icon.Text="WhereError";
        menu.Items.Add("打开 WhereError",null,(o,e)=>Show(0));
        menu.Items.Add(RecentReview.Title,null,(o,e)=>Show(1));
        menu.Items.Add("查看自动卡顿记录",null,(o,e)=>Show(2));
        menu.Items.Add("稳定性日历",null,(o,e)=>Show(3));
        menu.Items.Add("移除后台服务…",null,(o,e)=>{
            if(!App.Exists() || MessageBox.Show("停止记录并移除开机自启和开始菜单快捷方式？历史数据将保留。","WhereError",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
            try{using(var p=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"settings remove"){UseShellExecute=true,Verb="runas"})){}}
            catch(System.ComponentModel.Win32Exception ex){if(ex.NativeErrorCode!=1223)MessageBox.Show(ex.Message,"WhereError");}
        });
        menu.Items.Add("退出界面",null,(o,e)=>{
            if(panel!=null && !panel.HasExited)panel.CloseMainWindow();
            Application.ExitThread();
        });
        icon.ContextMenuStrip=menu;icon.DoubleClick+=(o,e)=>Show(0);icon.Visible=true;
    }
    internal void Show(int page){
        try{
            if(panel!=null && !panel.HasExited){
                panel.Refresh();AllowSetForegroundWindow(panel.Id);
                IntPtr hwnd=panel.MainWindowHandle;
                if(hwnd!=IntPtr.Zero)PostMessage(hwnd,PanelMessage,new IntPtr(page),IntPtr.Zero);
                return;
            }
            if(panel!=null){panel.Dispose();panel=null;}
            using(var self=Process.GetCurrentProcess())
                panel=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--panel "+self.Id+" "+page){UseShellExecute=false});
        }catch(Exception ex){MessageBox.Show(ex.Message,"界面未能打开");}
    }
    protected override void WndProc(ref Message m){
        if(m.Msg==App.ShowWindowMessage && m.Msg!=0){Show(0);return;}
        base.WndProc(ref m);
    }
    public void Dispose(){
        icon.Visible=false;icon.Dispose();menu.Dispose();mark.Dispose();
        if(panel!=null)panel.Dispose();
        if(Handle!=IntPtr.Zero)DestroyHandle();
    }
}
