using System;
using System.Collections.Generic;

// Runs only on the existing frame worker. A focus epoch changes even if a PID is reused.
internal sealed class AutoMonitor {
    internal const string Game="游戏增强",Render="渲染增强",Burst="异常增强";
    static readonly HashSet<string> games=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
        "League of Legends","TslGame","cs2","dota2","VALORANT-Win64-Shipping","Overwatch",
        "GenshinImpact","YuanShen","StarRail","DNF","r5apex","FortniteClient-Win64-Shipping",
        "GTA5","eldenring","Cyberpunk2077","Minecraft.Windows","Terraria","Stardew Valley"
    };
    static readonly HashSet<string> desktop=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
        "LeagueClient","LeagueClientUx","LeagueClientUxRender","RiotClientServices","steam","steamwebhelper",
        "EpicGamesLauncher","chrome","msedge","firefox","brave","opera","msedgewebview2","browser",
        "vlc","mpv","PotPlayerMini64","Video.UI","MediaPlayer","Discord","WeChat","Weixin","QQ","Code",
        "explorer","dwm","ShellExperienceHost","ApplicationFrameHost","WhereError"
    };
    internal static bool Desktop(string name){return desktop.Contains(name);}
    readonly HashSet<string> learned=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    int pid,streak;
    long born,focus,last,burstUntil;
    string app;
    internal int Update(FrameScene s){
        if(s==null || s.candidatePid<=0 || s.candidateStart<=0 || string.IsNullOrEmpty(s.app) || s.to<=s.from){
            pid=0;return 22000;
        }
        if(pid!=s.candidatePid || born!=s.candidateStart || focus!=s.focusEpoch || s.app!=app || s.to<=last || s.to-last>45*TimeSpan.TicksPerSecond){
            streak=0;burstUntil=0;
        }
        pid=s.candidatePid;born=s.candidateStart;focus=s.focusEpoch;app=s.app;last=s.to;
        bool known=games.Contains(app);
        // A chat window or browser can legitimately stop presenting until content changes.
        if(Desktop(app)){streak=0;burstUntil=0;return 22000;}
        bool good=s.state!="采集丢失" && s.state!="采集失败";
        bool render=good && s.rendering;
        streak=render?Math.Min(streak+1,3):0;
        if(streak>=2 && learned.Count<128)learned.Add(app);
        if(good && (s.state==ProcessTraffic.Short || s.state==ProcessTraffic.Edge || s.state=="已采样，发现帧异常"))
            burstUntil=s.to+45*TimeSpan.TicksPerSecond;
        if(s.to<burstUntil){s.automatic=Burst;return 1000;}
        if(known){s.automatic=Game;return 7000;}
        if(render && (streak>=2 || learned.Contains(app))){s.automatic=Render;return 7000;}
        // One early recheck of a sustained renderer, without labelling it as a game.
        return render?7000:22000;
    }
    internal static bool Active(FrameScene s,long now){
        return s!=null && s.automatic!=null && now>=s.to && now-s.to<20*TimeSpan.TicksPerSecond;
    }
}
