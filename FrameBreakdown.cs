using System;
using System.Collections.Generic;
using System.Text;

internal static class FrameBreakdown {
    // Four cumulative thresholds, followed by up to eight onset/duration pairs (microseconds).
    internal static int[] Measure(List<long> times){
        int[] a=new int[20];int n=4;
        for(int i=1;i<times.Count;i++){
            long gap=(times[i]-times[i-1])/10;
            if(gap<16700)continue;
            a[0]++;
            if(gap<33300)continue;
            a[1]++;
            if(gap>=50000)a[2]++;
            if(gap>=100000)a[3]++;
            if(n<a.Length){
                a[n++]=(int)Math.Min(int.MaxValue,(times[i-1]-times[0])/10);
                a[n++]=(int)Math.Min(int.MaxValue,gap);
            }
        }
        Array.Resize(ref a,n);return a;
    }
    internal static string Describe(int[] a){
        if(a==null || a.Length<4 || a.Length>20 || a.Length%2!=0 || a[0]>8191 ||
           a[0]<a[1] || a[1]<a[2] || a[2]<a[3] || a[3]<0 || a.Length!=4+2*Math.Min(8,a[1]))
            return "该窗口没有完整的逐帧分档。\r\n";
        var b=new StringBuilder("提交间隔分布　≥16.7 / 33.3 / 50 / 100 ms\r\n");
        b.AppendFormat("累计次数　{0} / {1} / {2} / {3}\r\n",a[0],a[1],a[2],a[3]);
        int min=int.MaxValue,max=0;
        for(int i=4;i<a.Length;i+=2){
            if(a[i]<0 || a[i+1]<33300 || i>4 && a[i]<a[i-2])return "逐帧时间不可用。\r\n";
            if(i>4){int d=a[i]-a[i-2];min=Math.Min(min,d);max=Math.Max(max,d);}
            b.AppendFormat("首帧后 +{0:0.0} ms　间隔 {1:0.00} ms\r\n",a[i]/1000.0,a[i+1]/1000.0);
        }
        if(a[1]>8)b.AppendLine("仅列出最早 8 次长间隔。");
        b.AppendLine(a[1]==1?"窗口内单次长间隔。":a[1]>=4 && min>0 && max<=min*1.2?"多次长间隔近似等距，建议对照周期性任务。":"未确认周期性。");
        return b.AppendLine("仅反映应用提交节奏，不能据此判定显示延迟或网络原因。").ToString();
    }
}
