using System;
using System.Linq;

internal static class SensorIndex {
    internal static readonly string[] Categories={"CPU","显卡","内存","存储","主板与散热","网络","电池与供电","其他"};
    internal static string Category(string key){
        string[] fields=key.Split(new[]{" | "},StringSplitOptions.None);
        if(fields.Length!=3){
            if(key.StartsWith("CPU ",StringComparison.OrdinalIgnoreCase))return "CPU";
            if(key.StartsWith("GPU ",StringComparison.OrdinalIgnoreCase))return "显卡";
            if(key.StartsWith("Memory ",StringComparison.OrdinalIgnoreCase))return "内存";
            return "其他";
        }
        string source=fields[1].TrimStart('/').Split('/')[0].ToLowerInvariant();
        if(source.StartsWith("gpu-"))return "显卡";
        switch(source){
            case "cpu":case "intelcpu":case "amdcpu":return "CPU";
            case "memory":case "ram":case "vram":case "dimm":return "内存";
            case "hdd":case "ssd":case "nvme":case "storage":case "ata":return "存储";
            case "motherboard":case "lpc":case "superio":case "ec":case "controller":return "主板与散热";
            case "nic":case "network":return "网络";
            case "battery":case "psu":case "powersupply":return "电池与供电";
            default:return "其他";
        }
    }
    internal static bool Matches(string category,string label,string key,string[] words){
        string text=category+" "+label+" "+key+" "+Metrics.Unit(key);
        return words.All(w=>text.IndexOf(w,StringComparison.OrdinalIgnoreCase)>=0);
    }
}
