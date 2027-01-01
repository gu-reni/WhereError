using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal sealed class GuiGrowth {
    [DllImport("user32.dll")] static extern uint GetGuiResources(IntPtr handle,uint flag);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access,bool inherit,int id);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr handle,out long born,out long exit,out long kernel,out long user);
    const long Minute=TimeSpan.TicksPerMinute;
    const string FileName="gui-growth.tsv";
    readonly Queue<int> gdi=new Queue<int>(),userObjects=new Queue<int>();
    long last,birth;
    int owner;
    internal static bool Rising(IEnumerable<int> values){
        var a=values.ToArray();
        if(a.Length<11 || a.Any(x=>x<=0))return false;
        int delta=a.Last()-a[0],mid=a[a.Length/2];
        return delta>=100 && mid-a[0]>=delta/5 && a.Last()-mid>=delta/5 &&
            a.Zip(a.Skip(1),(x,y)=>y>x?1:0).Sum()*10>=(a.Length-1)*6 && a.Max()-a.Last()<=delta/4;
    }
    internal void Observe(string folder,int pid,long born,long now){
        if(last>0 && now>=last && now-last<Minute)return;
        if(pid!=owner || born!=birth || now-last>2*Minute || now<=last){
            gdi.Clear();userObjects.Clear();owner=pid;birth=born;
        }
        last=now;
        IntPtr h=OpenProcess(0x1000,false,pid);
        if(h==IntPtr.Zero)return;
        int a,b;
        try{
            long created,exit,k,u;
            if(!GetProcessTimes(h,out created,out exit,out k,out u) || DateTime.FromFileTimeUtc(created).Ticks!=born)return;
            a=(int)GetGuiResources(h,0);b=(int)GetGuiResources(h,1);
        }finally{CloseHandle(h);}
        gdi.Enqueue(a);userObjects.Enqueue(b);
        if(gdi.Count>11){gdi.Dequeue();userObjects.Dequeue();}
        if(!Rising(gdi) && !Rising(userObjects))return;
        string app;
        using(var p=Process.GetProcessById(pid)){
            if(p.StartTime.ToUniversalTime().Ticks!=born)return;
            app=p.ProcessName.Replace('\t',' ').Replace('\r',' ').Replace('\n',' ');
        }
        string path=Path.Combine(folder,FileName);
        var lines=Read(folder).Where(x=>!x.StartsWith(born+"\t"+app+"\t")).Take(23);
        string line=born+"\t"+app+"\t"+now+"\t"+gdi.Peek()+"\t"+a+"\t"+userObjects.Peek()+"\t"+b;
        RunReports.Write(path,string.Join("\r\n",new[]{line}.Concat(lines)),false);
    }
    static string[] Read(string folder){
        var f=new FileInfo(Path.Combine(folder,FileName));
        return !f.Exists || f.Length>65536?new string[0]:RunReports.Read(f.FullName).Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
    }
    internal static IEnumerable<string> Findings(string folder){
        foreach(var line in Read(folder)){
            var c=line.Split('\t');long tick;
            if(c.Length!=7 || !long.TryParse(c[2],out tick) || tick<=0 || tick>DateTime.UtcNow.Ticks)continue;
            yield return RunReports.Stamp(new DateTime(tick,DateTimeKind.Utc))+"　"+c[1]+"   GDI  "+c[3]+" → "+c[4]+"    USER  "+c[5]+" → "+c[6];
        }
    }
}
