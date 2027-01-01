using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

// One bulk counter snapshot at each end of an existing foreground frame probe.
// Windows x64 SYSTEM_EXTENDED_PROCESS_INFORMATION with extended thread records.
internal sealed class ProcessComparison {
    internal sealed class Counter {internal long born,cpu,read,write,ioWrite,privateBytes,hardFaults; internal int handles,threads,session; internal string name;}
    internal struct Rate {internal double cpu,disk;}
    internal struct ProcessKey : IEquatable<ProcessKey> {
        internal readonly string name;
        readonly int pid;readonly long born;
        internal ProcessKey(string name,int pid,long born){this.name=name;this.pid=pid;this.born=born;}
        public bool Equals(ProcessKey other){return pid==other.pid && born==other.born && name==other.name;}
        public override bool Equals(object value){return value is ProcessKey && Equals((ProcessKey)value);}
        public override int GetHashCode(){return unchecked(pid*397)^born.GetHashCode();}
    }
    internal sealed class Window {
        internal PagingEvidence paging;
        internal string mode;internal long game,at,incident,focus; internal int pid; internal bool slow,deep,updated;
        internal Dictionary<ProcessKey,Rate> rates;
        internal Window(int capacity=0){rates=new Dictionary<ProcessKey,Rate>(capacity);}
    }
    [DllImport("ntdll")] static extern int NtQuerySystemInformation(int kind,IntPtr buffer,int length,out int used);
    static int capacity=1024*1024,processCount=256;
    internal static Dictionary<int,Counter> Snapshot(Dictionary<int,Counter> first=null){
        if(IntPtr.Size!=8)return null;
        int length=capacity;
        while(length<=32*1024*1024){
            IntPtr buffer=Marshal.AllocHGlobal(length);
            try{
                int used;int status=NtQuerySystemInformation(57,buffer,length,out used);
                if(status==unchecked((int)0xc0000004)){
                    if(used<0 || used>31*1024*1024 || length==32*1024*1024)return null;
                    length=Math.Min(32*1024*1024,Math.Max(length*2,used+65536));
                    capacity=length;continue;
                }
                if(status!=0 || used>length)return null;
                // Reuse the previous size hint, never the previous process data.
                var rows=new Dictionary<int,Counter>(processCount);
                for(int pos=0;pos<=used-256;){
                    IntPtr p=IntPtr.Add(buffer,pos);int next=Marshal.ReadInt32(p),n=Marshal.ReadInt32(p,4);
                    int size=next==0?used-pos:next;
                    if(size<256 || size>used-pos || n<0 || n>(size-256)/136)return null;
                    int ext=256+n*136;
                    long pid=Marshal.ReadInt64(p,80),ptr=Marshal.ReadInt64(p,64);
                    int len=(ushort)Marshal.ReadInt16(p,56);
                    if(pid>0 && pid<=int.MaxValue && len>0 && len<=1024 && ptr>=buffer.ToInt64()+pos && ptr<=buffer.ToInt64()+pos+size-len){
                        long born=Marshal.ReadInt64(p,32);
                        Counter prior;
                        string name=first!=null && born>0 && first.TryGetValue((int)pid,out prior) && prior.born==born &&
                            prior.name!=null && prior.name.Length*2==len?prior.name:Marshal.PtrToStringUni(new IntPtr(ptr),len/2);
                        rows[(int)pid]=new Counter{born=born,name=name,
                            handles=Marshal.ReadInt32(p,96),threads=n,session=Marshal.ReadInt32(p,100),
                            ioWrite=Marshal.ReadInt64(p,240), // WriteTransferCount includes non-disk IO.
                            hardFaults=unchecked((uint)Marshal.ReadInt32(p,16)),privateBytes=Marshal.ReadInt64(p,200),cpu=Marshal.ReadInt64(p,40)+Marshal.ReadInt64(p,48),
                            read=ext<=size-40?Marshal.ReadInt64(p,ext):-1,write=ext<=size-40?Marshal.ReadInt64(p,ext+8):-1};
                    }
                    if(next==0)break;pos+=next;
                }
                processCount=Math.Min(1024,rows.Count+16);
                return rows;
            }finally{Marshal.FreeHGlobal(buffer);}
        }
        return null;
    }
    internal static Window Delta(Dictionary<int,Counter> first,Dictionary<int,Counter> last,double secs,int gamePid,PagingEvidence paging=null){
        if(first==null || last==null || secs<=0 || secs>12)return null;
        var w=new Window(last.Count){paging=paging};
        if(paging!=null)paging.seconds=secs;
        bool disk=last.Values.Any(p=>p.read>0 || p.write>0);
        foreach(var pair in last){
            Counter a;var b=pair.Value;
            if(!first.TryGetValue(pair.Key,out a) || a.born!=b.born || a.cpu>b.cpu)continue;
            if(paging!=null){
                double growth=(b.privateBytes-a.privateBytes)/1048576.0;
                if(pair.Key==gamePid){
                    if(b.hardFaults>=a.hardFaults)paging.faults=b.hardFaults-a.hardFaults;
                    paging.gameGrowth=growth;
                    if(disk && a.read>=0 && b.read>=a.read)paging.gameRead=(b.read-a.read)/1048576.0/secs;
                }else if(growth>paging.growth){
                    paging.growing=b.name;paging.growth=growth;paging.backgroundMiB=b.privateBytes/1048576.0;
                }
            }
            if(pair.Key==gamePid)continue;
            w.rates[new ProcessKey(b.name,pair.Key,b.born)]=new Rate{
                cpu=100.0*(b.cpu-a.cpu)/TimeSpan.TicksPerSecond/secs/Environment.ProcessorCount,
                disk=disk && a.read>=0 && a.write>=0 && b.read>=a.read && b.write>=a.write?((b.read-a.read)+(double)(b.write-a.write))/1048576/secs:-1};
        }
        return w;
    }
    readonly Queue<Window> recent=new Queue<Window>();
    internal string PagingReport(Window w){
        if(w==null || w.paging==null)return PagingEvidence.Absent;
        w.paging.background=w.rates.Values.Select(r=>r.disk).DefaultIfEmpty(-1).Max();
        return w.paging.Explain(recent.Where(v=>Comparable(v,w)));
    }
    static bool Comparable(Window v,Window w){
        return v.game==w.game && v.pid==w.pid && v.focus==w.focus && v.mode==w.mode &&
            v.deep==w.deep && Math.Abs(v.at-w.at)<=TimeSpan.TicksPerMinute*30;
    }
    internal Dictionary<string,string> LaterAll(Window w){
        Dictionary<string,string> updates=null;
        foreach(var bad in recent){
            if(!bad.slow || bad.updated || !Comparable(bad,w) || bad.incident<=0 || bad.paging==null || !bad.paging.Complete)continue;
            if(recent.Count(v=>!v.slow && Comparable(v,bad) && v.at>bad.at && v.paging!=null && v.paging.Complete)<3)continue;
            if(updates==null)updates=new Dictionary<string,string>();
            updates[bad.incident.ToString()]=PagingReport(bad);bad.updated=true;
        }
        return updates;
    }
    internal string Observe(Window w){
        recent.Enqueue(w);
        while(recent.Count>40 || recent.Peek().at<w.at-TimeSpan.TicksPerMinute*30)recent.Dequeue();
        var same=recent.Where(v=>Comparable(v,w)).ToArray();
        var bad=same.Where(v=>v.slow).ToArray();var good=same.Where(v=>!v.slow).ToArray();
        if(!w.slow && (bad.Length<2 || good.Length!=3))return null;
        if(!w.slow)w.incident=bad.Last().incident;
        string counts="同一游戏进程近期可比窗口：卡顿 "+bad.Length+"，平稳 "+good.Length+"。";
        if(bad.Length<2 || good.Length<3)return counts+"至少需要 2 个卡顿窗口和 3 个平稳窗口。";
        var hits=new List<Tuple<double,string>>();
        foreach(var key in bad.SelectMany(v=>v.rates.Keys).Distinct()){
            foreach(bool disk in new[]{false,true}){
                Func<Window,double> read=v=>{Rate r;return v.rates.TryGetValue(key,out r)?(disk?r.disk:r.cpu):-1;};
                if(!bad.Where(v=>read(v)>=(disk?2:3)).Skip(1).Any())continue;
                var baseline=good.Select(read).Where(n=>n>=0).OrderBy(n=>n).ToArray();
                var incident=bad.Select(read).Where(n=>n>=0).ToArray();
                if(baseline.Length<3 || incident.Length<2)continue;
                double median=baseline[baseline.Length/2],limit=Math.Max(median*2,median+(disk?2:3));
                int b=incident.Count(n=>n>=limit),g=baseline.Count(n=>n>=limit);
                double diff=(double)b/incident.Length-(double)g/baseline.Length;
                if(b<2 || diff<0.4)continue;
                string unit=disk?" MiB/s":"%";
                hits.Add(Tuple.Create(diff,key.name+" "+(disk?"磁盘读写":"CPU")+"升高，卡顿 "+b+"/"+incident.Length+"，平稳 "+g+"/"+baseline.Length+"；平稳中位 "+median.ToString("0.#")+unit+"，卡顿峰值 "+incident.Max().ToString("0.#")+unit+"。"));
            }
        }
        string evidence=string.Join(" ",hits.OrderByDescending(p=>p.Item1).Take(3).Select(p=>p.Item2));
        return counts+(evidence.Length==0?"可比数据中没有反复突增的进程。":evidence+" 计数表示同一采样窗口内重叠，不能单独证明因果。")+
            (w.rates.Values.Any(r=>r.disk>=0)?"":" 磁盘计数不可用。");
    }
}
