using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

// In-memory packets only. Disk journals keep their original schema and digest.
internal static class SensorWire {
    const int Tag=0x00534557;
    static readonly Encoding Strict=new UTF8Encoding(false,true);
    static void Put(BinaryWriter w,string value){w.Write(value!=null);if(value!=null)w.Write(value);}
    static string Get(BinaryReader r){return r.ReadBoolean()?r.ReadString():null;}
    // Only the publishing thread owns this buffer. Published traffic windows are immutable.
    internal sealed class Publisher {
        internal MemoryStream buffer;
        TrafficWindow last;
        string text;
        internal string Traffic(TrafficWindow value){
            if(value!=last){
                text=value==null?null:new JavaScriptSerializer().Serialize(value);
                last=value;
            }
            return text;
        }
    }
    internal static byte[] Pack(Sample s){int length;return Encode(s,null,out length);}
    internal static byte[] Encode(Sample s,Publisher owner,out int length){
        if(s.metrics==null || s.metrics.Count>4096 || s.scene!=null){
            var legacy=Recorder.Packet(s,false);length=legacy.Length;return legacy;
        }
        var stream=owner==null?null:owner.buffer;
        if(stream==null || stream.Capacity>65536)stream=new MemoryStream(Math.Min(65536,512+100*s.metrics.Count));
        if(owner!=null)owner.buffer=stream;
        stream.SetLength(0);
        using(var w=new BinaryWriter(stream,Strict,true)){
            w.Write(Tag);stream.Position=36;
            w.Write(s.utc);w.Write(s.sensorUtc);Put(w,s.sensorStatus);Put(w,s.driveStatus);
            w.Write(s.metrics.Count);
            foreach(var pair in s.metrics){
                w.Write(pair.Key);
                double scaled=Math.Round(pair.Value*1000);
                if(scaled>int.MinValue && scaled<=int.MaxValue && scaled/1000==pair.Value)
                    w.Write((int)scaled);
                else{w.Write(int.MinValue);w.Write(pair.Value);}
            }
            Put(w,owner!=null?owner.Traffic(s.traffic):s.traffic==null?null:new JavaScriptSerializer().Serialize(s.traffic));
            w.Flush();
            length=(int)stream.Length;
            var data=owner==null?stream.ToArray():stream.GetBuffer();
            using(var sha=SHA256.Create())Buffer.BlockCopy(sha.ComputeHash(data,36,length-36),0,data,4,32);
            return data;
        }
    }
    internal static bool Binary(byte[] data){return data.Length>=36 && BitConverter.ToInt32(data,0)==Tag;}
    internal static Sample Unpack(byte[] data,int length,ref string last,Sample previous){
        using(var sha=SHA256.Create()){
            var digest=sha.ComputeHash(data,36,length-36);
            for(int i=0;i<32;i++)if(data[4+i]!=digest[i])return null;
            string key="bin:"+Convert.ToBase64String(digest);
            if(last==key)return previous;
            try{
                using(var stream=new MemoryStream(data,36,length-36,false))
                using(var r=new BinaryReader(stream,Strict)){
                    var s=new Sample{utc=r.ReadInt64(),sensorUtc=r.ReadInt64(),sensorStatus=Get(r),driveStatus=Get(r)};
                    int n=r.ReadInt32();
                    if(n<0 || n>4096)return null;
                    s.metrics=new Dictionary<string,double>(n);
                    for(int i=0;i<n;i++){
                        string name=r.ReadString();int scaled=r.ReadInt32();
                        s.metrics.Add(name,scaled==int.MinValue?r.ReadDouble():scaled/1000.0);
                    }
                    var text=Get(r);
                    if(stream.Position!=stream.Length)return null;
                    if(text!=null)s.traffic=new JavaScriptSerializer().Deserialize<TrafficWindow>(text);
                    last=key;return s;
                }
            }catch(IOException){}catch(ArgumentException){}catch(InvalidOperationException){}catch(FormatException){}catch(OverflowException){}
            return null;
        }
    }
}
