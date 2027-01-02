using System;
using System.Runtime.InteropServices;

// The tray owns one hidden top-level window so Explorer restarts and the existing
// single-instance broadcast still work. The hook and foreground pipe keep their CLR lifetime.
internal sealed class WinTray : IDisposable {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct WindowClass {
        public uint style;
        public IntPtr proc;
        public int extra,window;
        public IntPtr module,icon,cursor,background,menu;
        public string name;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Message {public IntPtr hwnd;public uint id;public IntPtr w,l;public uint time;public int x,y;public uint reserved;}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Notice {
        public uint size;
        public IntPtr owner;
        public uint id,flags,callback;
        public IntPtr icon;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string tip;
        public uint state,mask;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)] public string body;
        public uint timeout;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string title;
        public uint info;
        public Guid guid;
        public IntPtr balloon;
    }
    delegate IntPtr Handler(IntPtr window,int id,IntPtr w,IntPtr l);
    [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern ushort RegisterClass(ref WindowClass value);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool UnregisterClass(string name,IntPtr module);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex,string type,string text,int style,int x,int y,int width,int height,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr param);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int RegisterWindowMessage(string name);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr DefWindowProc(IntPtr window,int id,IntPtr w,IntPtr l);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetMessage(out Message msg,IntPtr hwnd,uint min,uint max);
    [DllImport("user32")] static extern bool TranslateMessage(ref Message msg);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr DispatchMessage(ref Message msg);
    [DllImport("user32")] static extern bool DestroyWindow(IntPtr w);
    [DllImport("user32")] static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32")] static extern void PostQuitMessage(int code);
    [DllImport("user32")] static extern bool PostMessage(IntPtr window,int id,IntPtr w,IntPtr l);
    [DllImport("shell32",CharSet=CharSet.Unicode)] static extern uint ExtractIconEx(string file,int index,IntPtr large,out IntPtr small,uint count);
    [DllImport("shell32",CharSet=CharSet.Unicode)] static extern bool Shell_NotifyIcon(uint action,ref Notice value);
    readonly Handler callback;
    readonly Action open,menu;
    readonly int taskbar=RegisterWindowMessage("TaskbarCreated");
    WindowClass type;
    Notice data;
    bool registered,added;
    internal IntPtr Handle{get{return data.owner;}}
    const int TrayMessage=0x8001;
    internal WinTray(string path,Action show,Action popup,bool preview=false){
        open=show;menu=popup;callback=Receive;
        type=new WindowClass{module=GetModuleHandle(null),proc=Marshal.GetFunctionPointerForDelegate(callback),name=preview?"WE.Test."+Guid.NewGuid().ToString("N"):"WhereError.Tray35"};
        try{
            registered=RegisterClass(ref type)!=0;
            if(!registered)throw new InvalidOperationException();
            data.owner=CreateWindowEx(0,type.name,"WhereError.PrivateTray",0,0,0,1,1,IntPtr.Zero,IntPtr.Zero,type.module,IntPtr.Zero);
            if(Handle==IntPtr.Zero || ExtractIconEx(path,0,IntPtr.Zero,out data.icon,1)!=1 || data.icon==IntPtr.Zero)throw new InvalidOperationException();
            data.size=(uint)Marshal.SizeOf(typeof(Notice));data.id=1;data.flags=7;data.tip="WhereError";data.callback=TrayMessage;
            if(preview){data.flags|=8;data.state=data.mask=1;}
            added=Shell_NotifyIcon(0,ref data);
            if(!added)throw new InvalidOperationException();
        }catch{Dispose();throw;}
    }
    IntPtr Receive(IntPtr window,int id,IntPtr w,IntPtr l){
        try{
            if(id==0x10){Quit();return IntPtr.Zero;}
            if(id==taskbar && id!=0 && added){Shell_NotifyIcon(0,ref data);return IntPtr.Zero;}
            if(id==App.ShowWindowMessage && id!=0){open();return IntPtr.Zero;}
            if(id==TrayMessage && w==new IntPtr(1)){
                if(l==new IntPtr(0x203))open();
                if(l==new IntPtr(0x205))menu();
                return IntPtr.Zero;
            }
        }catch(Exception e){System.Diagnostics.Trace.WriteLine(e.Message);}
        return DefWindowProc(window,id,w,l);
    }
    internal void TestDispatch(){
        PostMessage(Handle,TrayMessage,new IntPtr(1),new IntPtr(0x203));
        PostMessage(Handle,TrayMessage,new IntPtr(1),new IntPtr(0x205));
        PostMessage(Handle,0x10,IntPtr.Zero,IntPtr.Zero);
        Run();
    }
    internal static void Quit(){PostQuitMessage(0);}
    internal void Run(){
        Message msg;
        while(GetMessage(out msg,IntPtr.Zero,0,0)>0){TranslateMessage(ref msg);DispatchMessage(ref msg);}
        GC.KeepAlive(callback);
    }
    public void Dispose(){
        if(added){Shell_NotifyIcon(2,ref data);added=false;}
        if(Handle!=IntPtr.Zero){DestroyWindow(Handle);data.owner=IntPtr.Zero;}
        if(data.icon!=IntPtr.Zero){DestroyIcon(data.icon);data.icon=IntPtr.Zero;}
        if(registered){UnregisterClass(type.name,type.module);registered=false;}
        GC.KeepAlive(callback);
    }
}
