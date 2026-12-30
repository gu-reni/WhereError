using System;
using System.Collections.Generic;
using System.Linq;

internal static class Metrics {
    static readonly Dictionary<string,string> units=new Dictionary<string,string>{
        {"Temperature","°C"},{"Clock","MHz"},{"Fan","RPM"},{"Power","W"},{"Voltage","V"},
        {"Current","A"},{"Load","%"},{"Level","%"},{"Control","%"},{"Data","GB"},{"SmallData","MB"},
        {"Throughput","B/s"},{"Frequency","Hz"},{"Flow","L/h"},{"Energy","mWh"},{"TimeSpan","s"}
    };
    internal static string Unit(string key){
        if(key.EndsWith("Fullscreen FPS Factor",StringComparison.OrdinalIgnoreCase))return "帧/秒";
        if(key.EndsWith("Power On Hours Factor",StringComparison.OrdinalIgnoreCase))return "小时";
        if(key.EndsWith("Power On Count Factor",StringComparison.OrdinalIgnoreCase))return "次";
        if(key.EndsWith("temperature C",StringComparison.Ordinal))return "°C";
        if(key.EndsWith(" MHz") || key.EndsWith(" GiB") || key.EndsWith(" W") || key.EndsWith(" %"))return key.Split(' ').Last();
        string u;units.TryGetValue(key.Split(' ').Last(),out u);return u??"";
    }
    internal static string Display(string key,double value){
        if(key.EndsWith("thermal limit",StringComparison.Ordinal))return value==0?"未触发":"已触发";
        if(value<0 && key.EndsWith("Fullscreen FPS Factor",StringComparison.OrdinalIgnoreCase))return "暂无读数";
        return (value.ToString("0.##")+" "+Unit(key)).TrimEnd();
    }
    internal static double TemperatureValue(IDictionary<string,double> values,bool cpu){
        var key=TemperatureKey(values,cpu);
        return key==null?double.NaN:values[key];
    }
    internal static string TemperatureKey(IDictionary<string,double> values,bool cpu){
        var matches=values.Where(p=>{
            string k=p.Key.ToLowerInvariant();
            return (k.EndsWith(" temperature")||k.EndsWith("temperature c")) && (k.Contains(cpu?"cpu":"gpu")) && !k.Contains("distance") && !k.Contains("limit");
        }).OrderBy(p=>{
            string k=p.Key.ToLowerInvariant();
            if(cpu && (k.Contains("package")||k.Contains("tctl")))return 0;
            if(!cpu && (k.Contains("gpu core")||k.EndsWith("temperature c")))return 0;
            return k.Contains("hot spot")||k.Contains("memory")?2:1;
        }).ThenBy(p=>p.Key).ToList();
        return matches.Count==0?null:matches[0].Key;
    }
    internal static string Temperature(IDictionary<string,double> values,bool cpu){
        var value=TemperatureValue(values,cpu);
        return double.IsNaN(value)?"暂无读数":value.ToString("0.#")+" °C";
    }
}
