using System;
using System.Threading;

// Counters live only for this recorder session. No polling or extra journal writes.
internal static class CaptureHealth {
    static int full,failed,lost,expired,unknown,stale,missing;
    static long lastFull,lastFailure,lastSensor,lastScene;
    internal static void QueueFull(){Interlocked.Increment(ref full);Interlocked.Exchange(ref lastFull,DateTime.UtcNow.Ticks);}
    internal static void WriteFailure(){Interlocked.Increment(ref failed);Interlocked.Exchange(ref lastFailure,DateTime.UtcNow.Ticks);}
    internal static void Observe(Sample sample){
        if(lastSensor==0)lastSensor=sample.utc;
        if(sample.sensorUtc>0)lastSensor=sample.sensorUtc;
        int old=sample.utc-lastSensor>20*TimeSpan.TicksPerSecond?1:0;
        if(old!=0 && stale==0)expired++;
        stale=old;
        var scene=sample.scene;
        if(scene==null || scene.to<=lastScene)return;
        lastScene=scene.to;
        missing=scene.state=="采集丢失" || scene.state=="采集失败"?1:0;
        lost+=missing;
        unknown=scene.state=="前台未确认"?unknown+1:0;
    }
    internal static string Summary(DateTime now){
        string text="记录自检　本次服务启动以来 · 队列满 "+full+" 次，写入失败 "+failed+" 次，丢失窗口 "+lost+" 个，传感器过期 "+expired+" 次";
        if(now.Ticks-Interlocked.Read(ref lastFailure)<60*TimeSpan.TicksPerSecond)text+="\r\n关注　近期写入失败，请检查可用空间和记录目录权限。";
        if(now.Ticks-Interlocked.Read(ref lastFull)<60*TimeSpan.TicksPerSecond)text+="\r\n关注　写入队列已满，部分采样缺失，请检查磁盘负载。";
        if(stale!=0)text+="\r\n关注　传感器超过 20 秒未刷新，请检查传感器服务。";
        if(missing!=0)text+="\r\n关注　最近帧窗口采集失败，请检查传感器服务。";
        if(unknown>=3)text+="\r\n关注　连续 "+unknown+" 个窗口未确认前台，请确认托盘程序正在运行。";
        return text;
    }
}
