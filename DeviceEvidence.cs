using System;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

// Resolve only an exact local instance named by the event. A bus address is not an identity.
internal sealed class DeviceEvidence {
    internal string bus="",label="",identity="",problem="",hint="";
    internal bool controller;
    static string Field(Fact e,params string[] names){
        string value;
        if(e.fields!=null)foreach(var name in names)
            if(e.fields.TryGetValue(name,out value) && !string.IsNullOrWhiteSpace(value) && value.Length<=256 && !value.Any(char.IsControl))return value.Trim();
        return "";
    }
    static string Friendly(string path){
        try{
            using(var k=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\"+path,false)){
                if(k==null)return "";
                string name=(k.GetValue("FriendlyName")??k.GetValue("DeviceDesc")) as string;
                if(string.IsNullOrWhiteSpace(name))return "";
                name=name.Split(';').Last().Trim();
                if(name.Length>100 || name.Any(char.IsControl) || name.Contains("\\") || name.StartsWith("@"))return "";
                return name;
            }
        }catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}catch(System.IO.IOException){}
        return "";
    }
    internal static DeviceEvidence Read(Fact e){
        var d=new DeviceEvidence();
        string path=Field(e,"DeviceInstanceId","DeviceInstanceID","DeviceId","PrimaryDeviceName","DriverName","0").ToUpperInvariant();
        var match=Regex.Match(path,@"^(USB|USBSTOR|PCI|HID|SCSI|IDE|BTHENUM|DISPLAY|HDAUDIO)\\([A-Z0-9_&.+ -]+)(?:\\([A-Z0-9_&.+ -]+))?$");
        if(!match.Success || path.Contains(".."))return d;
        d.bus=match.Groups[1].Value;
        string model=match.Groups[2].Value,instance=match.Groups[3].Value;
        string observed=Field(e,"DeviceDescription","FriendlyName");
        string name=instance==""?"":Friendly(path);
        string service=Field(e,"ServiceName","Service");
        string descriptor=model+" "+service+" "+observed+" "+name+" "+e.detail;
        d.controller=Regex.IsMatch(descriptor,@"USBHUB|USBXHCI|ROOT_HUB|ROOT PORT|PCI.*BRIDGE|CONTROLLER|控制器|集线器|根端口|桥接|CC_0604",RegexOptions.IgnoreCase);
        var modelCode=Regex.Match(model,@"(?:VID|VEN)_[0-9A-F]{4}&(?:PID|DEV)_[0-9A-F]{4}");
        d.label=d.bus+(modelCode.Success?" "+modelCode.Value:"");
        if(name!="" && !name.ToUpperInvariant().Contains(instance))d.label+="　当前设备名称 "+name;
        if(d.controller)d.hint="记录涉及上游桥或共享控制器，不能定位下游设备。";
        else if(d.bus=="USB" && Regex.IsMatch(model,@"^VID_[0-9A-F]{4}&PID_[0-9A-F]{4}$") &&
            Regex.IsMatch(instance,@"^[A-Z0-9_-]{6,100}$") && instance.Distinct().Count()>=3 &&
            !Regex.IsMatch(instance,@"^(?:UNKNOWN|DEFAULT|NONE|N/?A|SERIAL(?:NUMBER)?|0*123456(?:7(?:8(?:90?)?)?)?|0123456789ABCDEF|FFFFFFFF.*)$") &&
            !model.Contains("_0000") && !model.Contains("_FFFF")){
            d.identity=ProblemFact.Hash(path);
            d.hint="按本机 USB 实例比对，不能证明设备损坏。";
        }else d.hint="只有设备型号或位置线索，不能据此跨次指认硬件。";
        var code=Field(e,"Problem","ProblemCode");
        if(!Regex.IsMatch(code,@"^(?:0[xX])?[0-9a-fA-F]{1,8}$") || Regex.IsMatch(code,@"^(?:0[xX])?0+$"))code=Field(e,"ProblemStatus","Status");
        if(Regex.IsMatch(code,@"^(?:0[xX])?[0-9a-fA-F]{1,8}$") && !Regex.IsMatch(code,@"^(?:0[xX])?0+$"))d.problem=code;
        return d;
    }
}
