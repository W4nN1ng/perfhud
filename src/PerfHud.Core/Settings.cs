using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Collections.Generic;

namespace PerfHud.Core;
public sealed class Settings {
    public int version {get;set;}=1;
    public string profile {get;set;}="极简白";
    public WindowOptions window {get;set;}=new();
    public Typography typography {get;set;}=new();
    public Palette colors {get;set;}=Theme(0);
    public Module[] modules {get;set;}=new[]{"net","cpu","gpu","ram","disk","ping","clock"}.Select((id,i)=>new Module(id,i!=4 && i!=6,i)).ToArray();
    public Sampling sampling {get;set;}=new();
    public Limits thresholds {get;set;}=new();
    public Network network {get;set;}=new();
    public Keys hotkeys {get;set;}=new();
    public Startup startup {get;set;}=new();
    public LayoutOptions layout {get;set;}=new();
    public int gpuIndex {get;set;}
    public static readonly string[] Names={"极简白","暗夜霓虹","赛博青","暖玻璃"};
    public static Palette Theme(int i)=>i switch {
        1=>new("#161725","#F4F1FF","#B0ACC4","#86C7FF","#D0A5FF","#7FDAC7","#FFBC8C"),
        2=>new("#093134","#E6FFFA","#A5CCC7","#8CD9FA","#B7ED98","#6BE6CF","#F5CC8B"),
        3=>new("#382C26","#FFF4DE","#DBBFAE","#A4D6DD","#EFB9D8","#DED592","#FFBA8F"),
        _=>new("#FAFBF9","#182E30","#506666","#235C89","#6B477D","#00695F","#94511D")};
    public static readonly string Dir=Environment.GetEnvironmentVariable("PERFHUD_DATA_DIR") is {Length:>0} data
        ? Path.GetFullPath(data)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"PerfHud");
    public static string Config=>Path.Combine(Dir,"config.json");
    public static readonly JsonSerializerOptions Json=new(){WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    public string Encode()=>JsonSerializer.Serialize(this,Json);
    public double WindowScale(bool full)=>!full&&layout.customCapsuleSize?layout.capsuleScale:window.scale;
    public static Settings Decode(string text){
        var c=JsonSerializer.Deserialize<Settings>(text)??throw new FormatException("配置为空");
        if(c.version!=1 || c.window.scale is <0.6 or >2 || c.sampling.historyPoints is <2 or >3600 || new[]{c.sampling.netMs,c.sampling.cpuMs,c.sampling.gpuMs,c.sampling.diskMs,c.sampling.pingMs}.Any(x=>x<100||x>60000) || c.typography.size is <8 or >40 || c.typography.numberSize is <9 or >64 || c.sampling.emaAlpha is <=0 or >1 || c.modules.Any(m=>m==null) || c.network.interfaces==null || c.window.position==null || c.startup==null || c.thresholds==null || c.hotkeys==null || c.layout.panelWidth is <250 or >640 || c.layout.cardGap is <0 or >24 || c.layout.cardPadding is <4 or >24 || c.layout.chartOpacity is <0 or >1 || c.window.opacity is <0 or >1 || c.window.cornerRadius is <0 or >32 || c.typography.textOpacity is <0 or >1 || string.IsNullOrWhiteSpace(c.typography.family) || c.network.pingTarget==null) throw new FormatException("配置字段超出范围");
        if(c.layout.capsuleScale is <.6 or >2)throw new FormatException("胶囊缩放超出范围");
        if(!System.Text.RegularExpressions.Regex.IsMatch(c.window.tintColor??"",@"^#([a-fA-F0-9]{6}|[a-fA-F0-9]{8})$"))throw new FormatException("底色无效");
        foreach(var p in typeof(Palette).GetProperties()) if(!System.Text.RegularExpressions.Regex.IsMatch((string?)p.GetValue(c.colors)??"",@"^#([a-fA-F0-9]{6}|[a-fA-F0-9]{8})$"))throw new FormatException("颜色无效");
        if (!c.modules.Any(m => m.id == "ram")) c.modules = c.modules.Append(new Module("ram", true, 3)).ToArray();
        return c;
    }
    public static void Atomic(string path,string text){Directory.CreateDirectory(Path.GetDirectoryName(path)!);string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";try{File.WriteAllText(tmp,text);File.Move(tmp,path,true);}finally{if(File.Exists(tmp))File.Delete(tmp);}}
}
public record Palette(string background="#FAFBF9",string text="#182E30",string subText="#506666",string cpu="#235C89",string gpu="#6B477D",string netDown="#00695F",string netUp="#94511D",string divider="#507E8583",string warning="#965700",string danger="#BB363F",string accent="#008579");
public record Module(string id,bool visible,int order);
public class WindowOptions{ public string material{get;set;}="Acrylic"; public string tintColor{get;set;}="#14FFFFFF";public double opacity{get;set;}=.94;public int cornerRadius{get;set;}=12;public double scale{get;set;}=1; public bool topmost{get;set;}=true;public bool clickThrough{get;set;}public bool snapToEdges{get;set;}=true;public bool hideOnFullscreen{get;set;}=true;public Position position{get;set;}=new();public string mode{get;set;}="Capsule"; }
public class Position{public string monitor{get;set;}="";public double x{get;set;}=24;public double y{get;set;}=24;}
public class Typography{public string family{get;set;}="Cascadia Mono";public double size{get;set;}=13;public double numberSize{get;set;}=22;public double textOpacity{get;set;}=1;}
public class Sampling{public int netMs{get;set;}=500;public int cpuMs{get;set;}=1000;public int gpuMs{get;set;}=1000;public int diskMs{get;set;}=1000;public int pingMs{get;set;}=5000;public double emaAlpha{get;set;}=.3;public int historyPoints{get;set;}=120;}
public class Limits{public double cpuTemp{get;set;}=85;public double gpuTemp{get;set;}=83;public double recovery{get;set;}=5;public int cooldown{get;set;}=60;public int loadWarn{get;set;}=85;public bool notify{get;set;}}
public class Network{public string[] interfaces{get;set;}=Array.Empty<string>();public string pingTarget{get;set;}="gateway";public bool trackTraffic{get;set;}=true;}
public class LayoutOptions{
    public int panelWidth{get;set;}=350;
    public int cardPadding{get;set;}=10;
    public int cardGap{get;set;}=4;
    public double chartOpacity{get;set;}=1;
    public bool stackCards{get;set;}
    public bool customCapsuleSize{get;set;}
    public double capsuleScale{get;set;}=1;
}
public class Keys{public string toggleVisible{get;set;}="Ctrl+Alt+H";public string toggleTopmost{get;set;}="Ctrl+Alt+T";public string toggleClickThrough{get;set;}="Ctrl+Alt+L";public string openSettings{get;set;}="Ctrl+Alt+S";}
public class Startup{public bool autoStart{get;set;}}

