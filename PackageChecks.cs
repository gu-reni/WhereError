using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// WhereError writes small, single-disk, seekable ZIPs. Check the directory count
// before ZipArchive allocates its entry collection. Never extract to disk.
internal static class PackageChecks {
    static void Check(bool ok){
        if(!ok)throw new InvalidDataException("故障包目录、文件名或校验值异常。");
    }
    internal static Dictionary<string,uint> Directory(Stream stream){
        var result=new Dictionary<string,uint>();
        using(var r=new BinaryReader(stream,Encoding.UTF8,true)){
            long end=stream.Length-22;
            Check(end>=0);stream.Position=end;
            Check(r.ReadUInt32()==0x06054b50 && r.ReadUInt32()==0);
            int count=r.ReadUInt16();
            Check(count>=1 && count<=3 && r.ReadUInt16()==count);
            long size=r.ReadUInt32(),start=r.ReadUInt32();
            Check(start+size==end && r.ReadUInt16()==0);
            stream.Position=start;
            long next=0,total=0;
            for(int i=0;i<count;i++){
                Check(r.ReadUInt32()==0x02014b50);
                stream.Position+=4;
                int flags=r.ReadUInt16(),method=r.ReadUInt16();
                Check((flags&~0x806)==0 && (method==0 || method==8));
                stream.Position+=4;
                uint crc=r.ReadUInt32(),compressed=r.ReadUInt32(),length=r.ReadUInt32();
                total+=length;
                Check(total<=24*1024*1024 && length<=12*1024*1024);
                int n=r.ReadUInt16();
                Check(n>0 && n<=64 && r.ReadUInt16()==0 && r.ReadUInt16()==0 && r.ReadUInt16()==0);
                stream.Position+=6;
                long offset=r.ReadUInt32();
                Check(offset==next);
                byte[] name=r.ReadBytes(n);
                string key=new UTF8Encoding(false,true).GetString(name);
                Check(!result.ContainsKey(key));
                result.Add(key,crc);
                long pos=stream.Position;
                stream.Position=offset;
                Check(r.ReadUInt32()==0x04034b50);
                stream.Position+=2;
                Check(r.ReadUInt16()==flags && r.ReadUInt16()==method);
                stream.Position+=4;
                Check(r.ReadUInt32()==crc && r.ReadUInt32()==compressed && r.ReadUInt32()==length &&
                    r.ReadUInt16()==n && r.ReadUInt16()==0);
                foreach(byte b in name)Check(r.ReadByte()==b);
                next=stream.Position+compressed;
                Check(next<=start);
                stream.Position=pos;
            }
            Check(stream.Position==end && next==start);
            stream.Position=0;
        }
        return result;
    }
    static readonly uint[] table=Table();
    static uint[] Table(){
        var a=new uint[256];
        for(uint i=0;i<256;i++){
            uint x=i;
            for(int j=0;j<8;j++)x=(x&1)==0?x>>1:0xedb88320U^(x>>1);
            a[i]=x;
        }
        return a;
    }
    internal static void Verify(byte[] bytes,uint expected){
        uint crc=uint.MaxValue;
        foreach(byte b in bytes)crc=table[(crc^b)&255]^(crc>>8);
        Check(~crc==expected);
    }
}
