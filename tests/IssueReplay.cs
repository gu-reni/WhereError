using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows.Forms;

internal static class IssueReplay {
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);}
    static void Reject(string path,string label){
        try{FaultPackage.Import(path);}
        catch(InvalidDataException){Check(true,label);return;}
        catch(IOException){Check(true,label);return;}
        throw new Exception(label);
    }
    internal static void Run(bool ui){
        var dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WE-issue-"+Guid.NewGuid())).FullName;
        try{
            var at=new DateTime(2025,1,2,0,0,0,DateTimeKind.Utc);
            var index=new RecentProblems(dir);
            string secret=@"C:\Users\PrivateTester\device-SN9876";
            for(int n=0;n<4;n++)index.facts.Add(new ProblemFact{key="k"+n,incident="k"+n,app=secret+"程序"+new string('长',90),
                identity=n==3?"unrelated":secret,version="1.0",kind="软件闪退",source=secret,signature=secret,occurred=at.AddSeconds(n).Ticks});
            var model=new Followup(index,index.facts[0],dir);
            model.Record(at.AddMilliseconds(1300),secret,false);
            model.Record(at.AddMilliseconds(1900),secret,true);
            var files=model.Export(model.items.Last());
            var bytes=files[IssuePackage.FileName];
            var p=IssuePackage.Read(bytes);string view=p.Render();
            Check(p.timeline.Count==5 && view.Contains("3 次") && view.Contains("自动重开") && view.Contains("之后 1 次"),"single issue relative timeline and subsecond recurrence");
            Check(!view.Contains("2025") && !view.Contains("PrivateTester") && !System.Text.Encoding.UTF8.GetString(bytes).Contains("PrivateTester"),"allowlisted values only");
            var zip=Path.Combine(dir,"issue.zip");
            FaultPackage.Save(zip,files);
            var original=File.ReadAllBytes(zip);
            var before=Directory.GetFileSystemEntries(dir).OrderBy(x=>x).ToArray();
            var imported=FaultPackage.Import(zip);
            Check(imported.Count==1 && imported[IssuePackage.FileName].SequenceEqual(bytes) && IssuePackage.Read(imported[IssuePackage.FileName]).Render()==view,"preview equals offline evidence counts and grades");
            Check(before.SequenceEqual(Directory.GetFileSystemEntries(dir).OrderBy(x=>x)) && !Directory.Exists(Path.Combine(dir,"problem-index")),"no extraction or local indexing");
            if(ui)using(var page=new Dashboard(false))
            using(var read=page.IssueWindow(imported,true))
            using(var preview=page.IssueWindow(files,false)){
                foreach(var form in new[]{read,preview}){
                    form.Opacity=0;form.ShowInTaskbar=false;form.Show(page);Application.DoEvents();
                    var text=(ReportPane)form.Controls.Find("issueText",true).Single();
                    Check(text.ReadOnly && text.Text==view && text.Height>100 && form.Controls.Find("saveIssue",true).Length==(form==read?0:1),"issue window content and actions "+form.Text);
                    form.Close();
                }
            }
            var bad=(byte[])original.Clone();bad[14]^=1;
            File.WriteAllBytes(zip,bad);Reject(zip,"bad local checksum");
            File.WriteAllBytes(zip,original.Take(original.Length-10).ToArray());Reject(zip,"truncated directory");
            bad=(byte[])original.Clone();bad[30]=(byte)'/';File.WriteAllBytes(zip,bad);Reject(zip,"mismatched local path");
            bad=(byte[])original.Clone();bad[30+IssuePackage.FileName.Length+3]^=1;File.WriteAllBytes(zip,bad);Reject(zip,"corrupted payload");
            foreach(var item in new[]{"../issue.we3","C:/issue.we3","other","issue.we3/extra"}){
                FaultPackage.Save(zip,new Dictionary<string,byte[]>{{item,bytes}});
                Reject(zip,"unexpected archive path "+item);
            }
            FaultPackage.Save(zip,new Dictionary<string,byte[]>{{IssuePackage.FileName,new byte[IssuePackage.Limit+1]}});
            Reject(zip,"compressed oversize payload");
            using(var s=File.Create(zip))using(var a=new ZipArchive(s,ZipArchiveMode.Create)){
                for(int i=0;i<2;i++)using(var entry=a.CreateEntry(IssuePackage.FileName).Open())entry.Write(bytes,0,bytes.Length);
            }
            Reject(zip,"duplicate entries");
            var changed=(byte[])bytes.Clone();changed[12]=4;
            FaultPackage.Save(zip,new Dictionary<string,byte[]>{{IssuePackage.FileName,changed}});
            Reject(zip,"contradictory recurrence claim");
            var weak=new ProblemFact{key="weak",incident="weak",kind="网络波动",identity="",version="",signature="",occurred=at.Ticks};
            index.facts.Add(weak);
            var one=new Followup(index,weak,dir);
            Check(IssuePackage.Read(one.Export(null)[IssuePackage.FileName]).Render().Contains("单条记录"),"weak evidence remains weak offline");
            var bulk=new IssuePackage{category=1,kind=1,strong=true};
            for(int i=0;i<10000;i++)bulk.timeline.Add(Tuple.Create(i*60L,0));
            FaultPackage.Save(zip,bulk.Files());
            var all=IssuePackage.Read(FaultPackage.Import(zip)[IssuePackage.FileName]);
            Check(all.timeline.Count==10000 && all.Render()==bulk.Render(),"ten thousand relative events survive roundtrip");
            using(var stream=new FileStream(zip,FileMode.Create))stream.SetLength(32*1024*1024+1);
            Reject(zip,"oversized input rejected before reading entries");
        }finally{Directory.Delete(dir,true);}
    }
}
