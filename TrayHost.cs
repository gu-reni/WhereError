using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Keep the foreground hook and its identity stable when the optional UI is closed.
internal sealed class TrayHost : IDisposable {
    internal static int OwnerPid;
    internal static readonly int PanelMessage=RegisterWindowMessage("WhereError.Panel.33");
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int RegisterWindowMessage(string name);
    [DllImport("user32")] static extern bool PostMessage(IntPtr hwnd,int msg,IntPtr w,IntPtr l);
    [DllImport("user32")] static extern bool AllowSetForegroundWindow(int pid);
    readonly WinTray native;
    readonly Fallback fallback;
    IntPtr Handle{get{return native!=null?native.Handle:fallback.Handle;}}
    [StructLayout(LayoutKind.Sequential)] struct Position {internal int X,Y;}
    [DllImport("user32")] static extern bool GetCursorPos(out Position pt);
    [DllImport("user32")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32")] static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool AppendMenu(IntPtr menu,uint flags,UIntPtr id,string text);
    [DllImport("user32")] static extern int TrackPopupMenu(IntPtr menu,uint flags,int x,int y,int reserved,IntPtr owner,IntPtr rect);
    Process panel;
    internal TrayHost(){
        try{native=new WinTray(typeof(App).Assembly.Location,()=>Show(0),Popup);}
        catch(Exception){fallback=new Fallback(this);}
    }
    internal void Run(){if(native!=null)native.Run();else RunFallback();}
    static void RunFallback(){Application.Run();}
    sealed class Fallback : NativeWindow,IDisposable {
        readonly NotifyIcon icon=new NotifyIcon();
        readonly Icon mark;
        readonly TrayHost tray;
        internal Fallback(TrayHost parent){
        tray=parent;
        CreateHandle(new CreateParams{Caption="WhereError.PrivateTray",Style=0});
        using(var s=typeof(App).Assembly.GetManifestResourceStream("mark.ico"))mark=new Icon(s,SystemInformation.SmallIconSize);
        icon.Icon=mark;icon.Text="WhereError";
        icon.MouseUp+=(o,e)=>{if(e.Button==MouseButtons.Right)tray.Popup();};
        icon.DoubleClick+=(o,e)=>tray.Show(0);icon.Visible=true;
        }
        protected override void WndProc(ref Message m){
            if(m.Msg==App.ShowWindowMessage && m.Msg!=0 && tray!=null){tray.Show(0);return;}
            base.WndProc(ref m);
        }
        public void Dispose(){
            icon.Visible=false;icon.Dispose();mark.Dispose();
            if(Handle!=IntPtr.Zero)DestroyHandle();
        }
    }
    void Popup(){
        var menu=CreatePopupMenu();
        if(menu==IntPtr.Zero)return;
        int choice;
        try{
            var labels=new[]{"打开 WhereError",RecentReview.Title,"查看自动卡顿记录","稳定性日历","移除后台服务…","退出界面"};
            for(uint i=0;i<labels.Length;i++){
                if(i==4)AppendMenu(menu,0x800,UIntPtr.Zero,null);
                if(!AppendMenu(menu,0,(UIntPtr)(i+1),labels[i]))return;
            }
            Position pt;if(!GetCursorPos(out pt))return;
            SetForegroundWindow(Handle);
            choice=TrackPopupMenu(menu,0x102,pt.X,pt.Y,0,Handle,IntPtr.Zero);
            PostMessage(Handle,0,IntPtr.Zero,IntPtr.Zero);
        }finally{DestroyMenu(menu);}
        if(choice>=1 && choice<=4)Show(choice-1);
        if(choice==5){
            if(!App.Exists() || MessageBox.Show("停止记录并移除开机自启和开始菜单快捷方式？历史数据将保留。","WhereError",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
            try{using(var p=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"settings remove"){UseShellExecute=true,Verb="runas"})){}}
            catch(System.ComponentModel.Win32Exception ex){if(ex.NativeErrorCode!=1223)MessageBox.Show(ex.Message,"WhereError");}
        }else if(choice==6){
            if(panel!=null && !panel.HasExited)panel.CloseMainWindow();
            if(native!=null)WinTray.Quit();else Application.ExitThread();
        }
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
                panel=Process.Start(new ProcessStartInfo(typeof(App).Assembly.Location,"--panel "+self.Id+" "+page){UseShellExecute=false});
        }catch(Exception ex){MessageBox.Show(ex.Message,"界面未能打开");}
    }
    public void Dispose(){
        if(native!=null)native.Dispose();
        if(fallback!=null)fallback.Dispose();
        if(panel!=null)panel.Dispose();
    }
}
