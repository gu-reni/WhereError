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
        string u;units.TryGetValue(key.Split(' ').Last(),out u);return u??"";
    }
    internal static string Temperature(IDictionary<string,double> values,bool cpu){
        var matches=values.Where(p=>{
            string k=p.Key.ToLowerInvariant();
            return (k.EndsWith(" temperature")||k.EndsWith("temperature c")) && (k.Contains(cpu?"cpu":"gpu")) && !k.Contains("distance") && !k.Contains("limit");
        }).OrderBy(p=>{
            string k=p.Key.ToLowerInvariant();
            if(cpu && (k.Contains("package")||k.Contains("tctl")))return 0;
            if(!cpu && (k.Contains("gpu core")||k.EndsWith("temperature c")))return 0;
            return k.Contains("hot spot")||k.Contains("memory")?2:1;
        }).ThenBy(p=>p.Key).ToList();
        return matches.Count==0?"暂无读数":matches[0].Value.ToString("0.#")+" °C";
    }
}
