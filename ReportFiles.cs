using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

internal static class ReportFiles {
    internal static bool Inside(string path,string dir){
        return Path.GetFullPath(path).StartsWith(Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
    }
    internal static void Export(string root,string destination,string contents){
        if(Inside(destination,root) || !Path.GetExtension(destination).Equals(".txt",StringComparison.OrdinalIgnoreCase))
            throw new IOException("请选择数据目录之外的 .txt 文件，以免覆盖原始记录。");
        RunReports.Write(destination,contents);
    }
    internal static string Id(string root,string path){
        string dir=Path.Combine(root,"reports");
        if(!Inside(path,dir) || !Path.GetExtension(path).Equals(".txt",StringComparison.OrdinalIgnoreCase))
            throw new IOException("只能删除历史报告。");
        string relative=Path.GetFullPath(path).Substring(Path.GetFullPath(dir).Length+1).ToUpperInvariant();
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(relative))).Replace("-","");
    }
    internal static string Summary(string path){
        try{
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var reader=new StreamReader(file))return reader.ReadLine();
        }catch(FileNotFoundException){return null;}
    }
    static bool Link(string path){return (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0;}
    internal static IEnumerable<string> Reports(string root){
        string dir=Path.Combine(root,"reports");
        if(!Directory.Exists(dir) || Link(root) || Link(dir))yield break;
        foreach(string p in Directory.GetFiles(dir,"*.txt"))if(!Link(p))yield return p;
        string stutters=Path.Combine(dir,StutterReports.Folder);
        if(Directory.Exists(stutters) && !Link(stutters))foreach(string p in Directory.GetFiles(stutters,"*.txt"))if(!Link(p))yield return p;
        string apps=Path.Combine(dir,RunReports.AppFolder);
        if(!Directory.Exists(apps) || Link(apps))yield break;
        foreach(string session in Directory.GetDirectories(apps)){
            if(Link(session))continue;
            foreach(string p in Directory.GetFiles(session,"*.txt"))if(!Link(p))yield return p;
        }
    }
    internal static IEnumerable<string> Expired(string root,int days){
        if(days!=30 && days!=90 && days!=180 && days!=365)throw new ArgumentException("不支持的保留期限");
        DateTime cutoff=DateTime.UtcNow.AddDays(-days);
        return Reports(root).Where(p=>Path.GetDirectoryName(p)!=Path.Combine(root,"reports") &&
            !Path.GetFileName(p).Contains("_整机诊断报告_") && File.GetLastWriteTimeUtc(p)<cutoff);
    }
    internal static string Selection(string root,IEnumerable<string> files){
        string list=string.Join("\n",files.Select(p=>Id(root,p)+" "+File.GetLastWriteTimeUtc(p).Ticks).OrderBy(v=>v,StringComparer.Ordinal));
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(list))).Replace("-","");
    }
    internal static void Clean(string root,int days,string expected){
        using(Lock(root)){
            var paths=Expired(root,days).ToArray();
            if(Selection(root,paths)!=expected)throw new IOException("报告范围已变化。");
            foreach(string p in paths)DeleteFile(root,p,Id(root,p));
        }
    }
    static FileStream Lock(string root){
        string dir=Path.Combine(root,"reports");
        if(Link(root) || Link(dir))throw new IOException("报告目录不能是重定向目录。");
        string path=Path.Combine(dir,".report-write.lock");
        if(File.Exists(path) && Link(path))throw new IOException("无效的报告锁文件。");
        for(int i=0;;i++){
            try{return new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
            catch(IOException){if(i>=40)throw;Thread.Sleep(50);}
        }
    }
    // Keep only an empty marker so boot analysis and Windows event replay honour deletion.
    internal static bool Deleted(string root,string path){
        return File.Exists(Path.Combine(root,"reports",Id(root,path)+".deleted"));
    }
    internal static string NextBucket(string root,string path){
        if(!FaultChart.Daily(path))throw new ArgumentException("需要汇总文件名");
        string original=path;
        for(int n=2;Deleted(root,path);n++){
            path=original.Replace("_当日汇总","_续"+n+"_当日汇总");
        }
        return path;
    }
    internal static void Publish(string root,string path,string text){
        using(Lock(root)){
            if(!Deleted(root,path))RunReports.Write(path,text);
        }
    }
    internal static void Delete(string root,string id){
        if(id==null || !System.Text.RegularExpressions.Regex.IsMatch(id,@"\A[0-9A-F]{64}\z"))throw new IOException("无效的报告标识。");
        using(Lock(root)){
            string marker=Path.Combine(root,"reports",id+".deleted");
            foreach(string p in Reports(root)){
                if(Id(root,p)!=id)continue;
                DeleteFile(root,p,id);return;
            }
            if(!File.Exists(marker))throw new FileNotFoundException("报告已不存在，请刷新列表。");
        }
    }
    static void DeleteFile(string root,string p,string id){
        string marker=Path.Combine(root,"reports",id+".deleted");
        if(FaultChart.Daily(p)){
            foreach(string line in File.ReadLines(p)){
                if(!line.StartsWith("事件索引　"))continue;
                string name=line.Substring("事件索引　".Length);
                if(name!=Path.GetFileName(name) || !name.EndsWith(".txt"))continue;
                string legacy=Path.Combine(Path.GetDirectoryName(p),name);
                string skip=Path.Combine(root,"reports",Id(root,legacy)+".deleted");
                if(!File.Exists(skip))using(var file=new FileStream(skip,FileMode.CreateNew,FileAccess.Write,FileShare.None))file.Flush(true);
            }
        }
        bool created=!File.Exists(marker);
        if(created)using(var file=new FileStream(marker,FileMode.CreateNew,FileAccess.Write,FileShare.None))file.Flush(true);
        try{File.Delete(p);}catch{if(created)File.Delete(marker);throw;}
        return;
    }
}
