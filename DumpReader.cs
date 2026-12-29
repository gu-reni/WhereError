using System;
using System.IO;
using System.Diagnostics;
using System.Text;
using System.Runtime.InteropServices;
using System.Linq;

internal static class DumpReader {
    // DbgEng.h, IUnknown-based vtables. Keep native parsing in a short-lived process.
    [DllImport("dbgeng.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int DebugCreate(ref Guid iid,out IntPtr client);
    delegate int OpenWide(IntPtr self,[MarshalAs(UnmanagedType.LPWStr)]string path,ulong file);
    delegate int WaitEvent(IntPtr self,uint flags,uint timeout);
    delegate int SetPath(IntPtr self,[MarshalAs(UnmanagedType.LPStr)]string path);
    delegate int BugCheck(IntPtr self,out uint code,out ulong a,out ulong b,out ulong c,out ulong d);
    delegate int Stack(IntPtr self,ulong frame,ulong stack,ulong instruction,IntPtr buffer,uint count,out uint filled);
    delegate int Symbol(IntPtr self,ulong address,[Out]StringBuilder buffer,uint size,out uint used,out ulong offset);
    static T Method<T>(IntPtr instance,int slot) where T:class{
        var ptr=Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance),slot*IntPtr.Size);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(ptr,typeof(T));
    }
    static IntPtr Interface(IntPtr instance,string id){
        Guid iid=new Guid(id);IntPtr result;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(instance,ref iid,out result));return result;
    }
    internal static string Read(string path){
        var id=new Guid("ca83c3de-5089-4cf8-93c8-d892387f2a5e");
        IntPtr client=IntPtr.Zero,control=IntPtr.Zero,symbols=IntPtr.Zero,frames=IntPtr.Zero;
        try{
            Marshal.ThrowExceptionForHR(DebugCreate(ref id,out client));
            control=Interface(client,"5182e668-105e-416e-ad92-24ef800424ba");
            symbols=Interface(client,"8c31e98c-983a-48a5-9016-6fe5d667a950");
            Marshal.ThrowExceptionForHR(Method<SetPath>(symbols,41)(symbols,Environment.SystemDirectory));
            Marshal.ThrowExceptionForHR(Method<OpenWide>(client,60)(client,path,0));
            if(Method<WaitEvent>(control,93)(control,0,10000)!=0)throw new InvalidDataException("无法加载转储。");
            var text=new StringBuilder("本地转储分析").AppendLine();
            uint code,filled;ulong a,b,c,d;
            if(Method<BugCheck>(control,43)(control,out code,out a,out b,out c,out d)==0 && code!=0){
                text.AppendLine("蓝屏停止码 0x"+code.ToString("X"));
                text.AppendLine("参数　"+string.Join("　",new[]{a,b,c,d}.Select(n=>"0x"+n.ToString("X"))));
                if(code==0x116)text.AppendLine("显卡超时恢复失败，建议对照显卡驱动变更与热限制记录。");
                if(code==0x124)text.AppendLine("硬件错误，请核对同时段 WHEA 事件与设备状态。");
            }
            const int size=128;
            frames=Marshal.AllocHGlobal(48*size);
            if(Method<Stack>(control,31)(control,0,0,0,frames,48,out filled)<0 || filled==0)
                return text.AppendLine("缺少可展开的调用栈或本地符号。").ToString();
            text.AppendLine("当前线程调用栈　模块出现在栈中只能作为线索。");
            for(int i=0;i<Math.Min(48,filled);i++){
                ulong address=unchecked((ulong)Marshal.ReadInt64(frames,i*size));
                var name=new StringBuilder(1024);uint used;ulong offset;
                string row=Method<Symbol>(symbols,7)(symbols,address,name,1024,out used,out offset)==0?
                    name.ToString()+" + 0x"+offset.ToString("X"):"0x"+address.ToString("X");
                text.AppendLine(i.ToString("00")+"　"+row);
            }
            return text.ToString();
        }finally{
            if(frames!=IntPtr.Zero)Marshal.FreeHGlobal(frames);
            if(symbols!=IntPtr.Zero)Marshal.Release(symbols);
            if(control!=IntPtr.Zero)Marshal.Release(control);
            if(client!=IntPtr.Zero)Marshal.Release(client);
        }
    }
    internal static string Analyze(string path){
        if(!System.Text.RegularExpressions.Regex.IsMatch(path,@"^[A-Za-z]:\\[^""]+\.dmp$",System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            throw new InvalidDataException("请选择本地 .dmp 文件。");
        var info=new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"dump-read \""+path+"\""){
            CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,WorkingDirectory=Environment.SystemDirectory};
        info.EnvironmentVariables.Remove("_NT_SYMBOL_PATH");info.EnvironmentVariables.Remove("_NT_ALT_SYMBOL_PATH");
        using(var child=Process.Start(info)){
            var output=child.StandardOutput.ReadToEndAsync();
            if(!child.WaitForExit(25000)){child.Kill();throw new IOException("转储解析超时。");}
            if(child.ExitCode!=0 || string.IsNullOrWhiteSpace(output.Result))throw new IOException("转储不可用、权限不足或本机调试组件无法加载。");
            return Encoding.UTF8.GetString(Convert.FromBase64String(output.Result.Trim()));
        }
    }
    internal static int Output(string path){
        try{Console.Write(Convert.ToBase64String(Encoding.UTF8.GetBytes(Read(path))));return 0;}
        catch(Exception){return 1;}
    }
}
