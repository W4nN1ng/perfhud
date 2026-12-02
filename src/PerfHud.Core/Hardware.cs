using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PerfHud.Core;
public sealed class Counters:IDisposable{
    const uint FormatDouble=0x200;
    const uint NoCap100=0x8000;
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)] static extern uint PdhOpenQueryW(string? source,IntPtr data,out IntPtr query);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr query,string path,IntPtr data,out IntPtr counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)]static extern uint PdhGetFormattedCounterArrayW(IntPtr c,uint fmt,ref uint bytes,out uint count,IntPtr buffer);
    [DllImport("pdh.dll")]static extern uint PdhGetFormattedCounterValue(IntPtr c,uint format,IntPtr type,out Value value);
    [DllImport("pdh.dll")]static extern uint PdhCloseQuery(IntPtr query);
    [StructLayout(LayoutKind.Sequential)]struct Item{public IntPtr name;public uint status;public double number;}
    [StructLayout(LayoutKind.Sequential)]struct Value{public uint Status;public double Number;}
    readonly IntPtr query;readonly Dictionary<string,IntPtr> handles=new();
    public Counters(params string[] paths){PdhOpenQueryW(null,IntPtr.Zero,out query);foreach(var p in paths)if(PdhAddEnglishCounterW(query,p,IntPtr.Zero,out var h)==0)handles[p]=h;}
    public void Tick()=>PdhCollectQueryData(query);
    public double ReadValue(string path,bool uncapped=false)
    {
        if(handles.TryGetValue(path,out var counter) &&
           PdhGetFormattedCounterValue(counter,FormatDouble | (uncapped?NoCap100:0),IntPtr.Zero,out var value)==0 &&
           value.Status<=1) return value.Number;
        return double.NaN;
    }
    public Dictionary<string,double> Read(string p){
        Dictionary<string,double> values=new();if(!handles.TryGetValue(p,out var h))return values;
        uint bytes=0;PdhGetFormattedCounterArrayW(h,FormatDouble,ref bytes,out _,IntPtr.Zero);if(bytes==0||bytes>16000000)return values;
        var mem=Marshal.AllocHGlobal((int)bytes);try{if(PdhGetFormattedCounterArrayW(h,FormatDouble,ref bytes,out uint count,mem)==0){
            for(int i=0;i<count;i++){var v=Marshal.PtrToStructure<Item>(mem+i*Marshal.SizeOf<Item>());if(v.status<=1 && v.name!=IntPtr.Zero)values[Marshal.PtrToStringUni(v.name)!]=v.number;}}}finally{Marshal.FreeHGlobal(mem);}return values;
    }
    public void Dispose()=>PdhCloseQuery(query);
}
public static class Engine{
    static readonly Regex parts=new(@"luid_(0x[\da-f]+_0x[\da-f]+)_phys_(\d+)_eng_(\d+)",RegexOptions.IgnoreCase|RegexOptions.Compiled);
    public static Dictionary<string,double> Loads(Dictionary<string,double> counters)=>counters.Select(k=>(m:parts.Match(k.Key),v:k.Value)).Where(x=>x.m.Success)
        .GroupBy(x=>x.m.Groups[1].Value+" / "+x.m.Groups[2].Value).ToDictionary(g=>g.Key,g=>Math.Clamp(g.GroupBy(x=>x.m.Groups[3].Value).Max(e=>e.Sum(x=>x.v)),0,100));
}
public sealed record Gpu(string Name,string Source,double Load,double Temp,double Core,double MemoryClock,double Used,double Capacity,double Watt,double Fan);
public sealed class GpuMeter:IDisposable{
    const string Lib="nvml.dll",Path=@"\GPU Engine(*)\Utilization Percentage",MemoryPath=@"\GPU Adapter Memory(*)\Dedicated Usage";
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)][DllImport(Lib)]static extern int nvmlInit_v2();
    [DllImport(Lib)]static extern int nvmlShutdown();
    [DllImport(Lib)]static extern int nvmlDeviceGetCount_v2(out uint count);
    [DllImport(Lib)]static extern int nvmlDeviceGetHandleByIndex_v2(uint index,out IntPtr device);
    [DllImport(Lib)]static extern int nvmlDeviceGetName(IntPtr device,StringBuilder name,uint size);
    [DllImport(Lib)]static extern int nvmlDeviceGetTemperature(IntPtr device,int sensor,out uint value);
    [DllImport(Lib)]static extern int nvmlDeviceGetFanSpeed(IntPtr device,out uint value);
    [DllImport(Lib)]static extern int nvmlDeviceGetPowerUsage(IntPtr device,out uint value);
    [DllImport(Lib)]static extern int nvmlDeviceGetClockInfo(IntPtr device,int type,out uint value);
    [DllImport(Lib)]static extern int nvmlDeviceGetMemoryInfo(IntPtr device,out MemoryInfo value);
    [DllImport(Lib)]static extern int nvmlDeviceGetMemoryInfo_v2(IntPtr device,ref MemoryInfoV2 value);
    [DllImport(Lib)]static extern int nvmlDeviceGetUtilizationRates(IntPtr device,out Utilization value);
    struct Utilization{public uint gpu,memory;}struct MemoryInfo{public ulong total,free,used;}
    [StructLayout(LayoutKind.Sequential)]
    struct MemoryInfoV2{public uint Version;public ulong Total,Reserved,Free,Used;}
    static readonly uint MemoryV2Version=(2u<<24)|(uint)Marshal.SizeOf<MemoryInfoV2>();
    bool memoryV2Available=true;
    [DllImport(Lib)] static extern int nvmlDeviceGetPciInfo_v3(IntPtr device,out PciInfo value);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Ansi)] struct PciInfo{
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=16)] public string legacy;
        public uint domain,bus,device,pciDevice,pciSubsystem;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string id;
    }
    readonly List<(IntPtr h,string name,(uint,uint,uint)? pci)> cards=new();
    readonly List<Adapters.Adapter> adapters=Adapters.Read();
    Counters? fallback;
    readonly bool initialized;
    public GpuMeter(){try{initialized=nvmlInit_v2()==0;if(initialized && nvmlDeviceGetCount_v2(out var count)==0)for(uint i=0;i<count;i++){
        if(nvmlDeviceGetHandleByIndex_v2(i,out var h)!=0)continue;StringBuilder s=new(128);nvmlDeviceGetName(h,s,128);cards.Add((h,s.ToString(),Pci(h)));}}catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
        Names=adapters.Select(a=>adapters.Count(x=>x.Name==a.Name)==1?a.Name:a.Name+" · "+(a.Pci is {} p?$"PCI {p.Bus:X2}:{p.Device:X2}.{p.Function}":a.Luid)).ToArray();
        if(Names.Length==0) Names=cards.Select(c=>c.name).ToArray();
    }
    public string[] Names{get;private set;}=[];
    static (uint,uint,uint)? Pci(IntPtr h){
        try{if(nvmlDeviceGetPciInfo_v3(h,out var p)==0&&p.id.Length>0&&uint.TryParse(p.id.Split('.').Last(),out uint fn))return(p.bus,p.device,fn);}
        catch(EntryPointNotFoundException){}
        return null;
    }
    static double Val(int result,uint v)=>result==0?v:double.NaN;
    public Gpu? Read(int index){
        var adapter=adapters.Count==0?null:adapters[Math.Clamp(index,0,adapters.Count-1)];
        var candidates=cards.Where(c=>adapter!=null&&
            (adapter.Pci is {} pci?c.pci==pci:string.Equals(adapter.Name,c.name,StringComparison.OrdinalIgnoreCase)&&adapters.Count(a=>a.Name==adapter.Name)==1)).ToArray();
        bool unique=adapter?.Vendor==0x10de&&candidates.Length==1;
        if(unique || adapter==null&&cards.Count>0){
        var (h,name,_)=unique?candidates[0]:cards[Math.Clamp(index,0,cards.Count-1)];
        var load=nvmlDeviceGetUtilizationRates(h,out var util)==0?util.gpu:double.NaN;
        var memoryInfo=ReadVideoMemory(h);
        return new(name,double.IsFinite(load)?"NVIDIA NVML":"Windows 最忙物理引擎 / NVIDIA NVML",double.IsFinite(load)?load:ReadEngines(adapter?.Luid),Val(nvmlDeviceGetTemperature(h,0,out uint t),t),Val(nvmlDeviceGetClockInfo(h,0,out uint core),core),Val(nvmlDeviceGetClockInfo(h,2,out uint clock),clock),memoryInfo.UsedBytes,memoryInfo.CapacityBytes,Val(nvmlDeviceGetPowerUsage(h,out uint pw),pw)/1000,Val(nvmlDeviceGetFanSpeed(h,out uint fan),fan));
    }
    if(adapter==null)return null;
    var engine=ReadEngines(adapter.Luid);
    var memory=fallback!.Read(MemoryPath);
    double used=memory.Where(x=>x.Key.StartsWith("luid_"+adapter.Luid+"_phys_",StringComparison.OrdinalIgnoreCase)).Select(x=>x.Value).DefaultIfEmpty(double.NaN).Sum(),n=double.NaN;
    return new(adapter.Name,"Windows 最忙物理引擎 / DXGI",engine,n,n,n,used,adapter.Dedicated,n,n);}
    VideoMemory ReadVideoMemory(IntPtr device)
    {
        if(memoryV2Available)
        {
            try
            {
                var data=new MemoryInfoV2{Version=MemoryV2Version};
                if(nvmlDeviceGetMemoryInfo_v2(device,ref data)==0)
                    return new(data.Used,data.Total);
            }
            catch(EntryPointNotFoundException){memoryV2Available=false;}
        }
        return nvmlDeviceGetMemoryInfo(device,out var legacy)==0
            ? new(legacy.used,legacy.total) : new(double.NaN,double.NaN);
    }
    double ReadEngines(string? luid){
        if(luid==null)return double.NaN;
        fallback??=new(Path,MemoryPath);
        fallback.Tick();
        return Engine.Loads(fallback.Read(Path)).Where(k=>k.Key.StartsWith(luid+" / ",StringComparison.OrdinalIgnoreCase))
            .Select(k=>k.Value).DefaultIfEmpty(double.NaN).Max();
    }
    public void Dispose(){fallback?.Dispose();if(initialized)nvmlShutdown();}
}
public sealed record Machine(double Cpu,double[] Cores,CpuClock Clock,double Read,double Write,double Busy,string Volumes);
public sealed class MachineMeter:IDisposable{
    const string Cpu=@"\Processor(*)\% Processor Time",CpuTotal=@"\Processor(_Total)\% Processor Time",
        Freq=@"\Processor Information(_Total)\Processor Frequency",
        FrequencyFeedback=@"\Processor Information(_Total)\% Processor Performance",
        Read=@"\PhysicalDisk(*)\Disk Read Bytes/sec",Write=@"\PhysicalDisk(*)\Disk Write Bytes/sec",Idle=@"\PhysicalDisk(*)\% Idle Time";
    readonly Counters cpu=new(Cpu,CpuTotal,Freq,FrequencyFeedback);
    readonly double nominalMHz=CpuClock.ReadWindowsNominalMHz();
    Counters? disk;
    public static string CpuName=Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0","ProcessorNameString","CPU")?.ToString()?.Trim()??"CPU";
    public Machine ReadSample(bool detail,bool showDisk){
        cpu.Tick();
        var clock=CpuClock.FromWindows(nominalMHz,cpu.ReadValue(FrequencyFeedback,uncapped:true),cpu.ReadValue(Freq));
        var cores=detail?cpu.Read(Cpu).Where(x=>int.TryParse(x.Key,out _)).OrderBy(x=>int.Parse(x.Key)).Select(x=>x.Value).ToArray():[];
        double rd=double.NaN,wr=rd,busy=rd;string volumes="";
        if(showDisk){disk??=new(Read,Write,Idle);disk.Tick();rd=disk.Read(Read).GetValueOrDefault("_Total",double.NaN);wr=disk.Read(Write).GetValueOrDefault("_Total",double.NaN);busy=Math.Clamp(100-disk.Read(Idle).GetValueOrDefault("_Total",double.NaN),0,100);volumes=string.Join("   ",DriveInfo.GetDrives().Where(x=>x.DriveType==DriveType.Fixed&&x.IsReady).Select(x=>x.Name+" "+Format.Bytes(x.AvailableFreeSpace)+" 可用"));}
        else{disk?.Dispose();disk=null;}
        return new(cpu.ReadValue(CpuTotal),cores,clock,rd,wr,busy,volumes);
    }
    public void Dispose(){cpu.Dispose();disk?.Dispose();}
}
public sealed class Alarm{
    public bool Active{get;private set;}long last=long.MinValue/2;
    public bool Update(double value,double threshold,double margin,int seconds,long now){
        if(Active && value<=threshold-margin)Active=false;if(!Active && value>=threshold){Active=true;if(now-last>=seconds*1000L){last=now;return true;}}return false;
    }
}

