using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Collections.Generic;
using System.IO;
using PerfHud.Core;
namespace PerfHud.App;
sealed class Feed:IDisposable {
    public volatile Settings C;public volatile bool Visible=true,Full; public volatile NetView? Net;public volatile Machine? Pc;public volatile Gpu? Gpu;public volatile string[] Cards=[];public volatile string Latency="等待探测";public volatile bool ResetSession,ResetToday;
    public volatile NetPoint[] History=[];
    public const int CapsulePoints=30;
    public volatile NetPoint[] NetworkTrend=[];
    public volatile double[] CpuTrend=[],GpuTrend=[];
    public volatile CommitPoint[] MemoryTrend=[];
    public volatile MemorySample? Memory;
    public volatile CommitPoint[] CommitHistory=[];
    public volatile bool MemoryPreview;
    public volatile PageFileConfig PageFiles=PageFileConfig.Reading;
    readonly object pageFileGate=new();
    Task? pageFileJob;
    public volatile bool Warn,CpuWarn;
    public volatile CpuDetail? Thermal;
    public event Action<string>? Alert;
    int resume;
    public void Wake()=>Interlocked.Increment(ref resume);
    readonly CancellationTokenSource stop=new();readonly Task[] jobs;
    public Feed(Settings c){C=c;jobs=[Task.Run(NetLoop),Task.Run(CpuLoop),Task.Run(GpuLoop),Task.Run(PingLoop),Task.Run(ThermalLoop)];}
    public static bool Enabled(Settings c,string id)=>c.modules.Any(m=>m.id==id&&m.visible);
    async Task Loop(Func<Task<int>> read){while(!stop.IsCancellationRequested){int delay=1000;try{delay=await read();}catch(Exception ex){Report(ex);}try{await Task.Delay(delay,stop.Token);}catch(OperationCanceledException){break;}}}
    static readonly Dictionary<string,long> last=new();
    static void Report(Exception ex){lock(last){string key=ex.GetType().Name+ex.TargetSite?.Name;if(last.TryGetValue(key,out long time)&&Environment.TickCount64-time<60000)return;last[key]=Environment.TickCount64;try{Directory.CreateDirectory(Settings.Dir);string file=Path.Combine(Settings.Dir,"errors.log");if(File.Exists(file)&&new FileInfo(file).Length>262144)File.Move(file,file+".old",true);File.AppendAllText(file,DateTime.Now+" "+ex.Message+Environment.NewLine);}catch{}}}
    async Task NetLoop(){var meter=new NetworkMeter();var ring=new Ring<NetPoint>(C.sampling.historyPoints);int capacity=C.sampling.historyPoints,seen=resume;bool enabled=false;try{await Loop(()=>{var c=C;if(capacity!=c.sampling.historyPoints){capacity=c.sampling.historyPoints;ring=new(capacity);History=[];NetworkTrend=[];}
        if(ResetSession){meter.ResetPeaks(false);ResetSession=false;}
        if(ResetToday){meter.ResetPeaks(true);ResetToday=false;}
        if(seen!=resume){seen=resume;meter.Rebase();}
        bool display=Visible&&Enabled(c,"net");
        bool active=display||c.network.trackTraffic||Visible&&Full&&Enabled(c,"ping");
        if(active!=enabled){enabled=active;meter.Rebase();}
        if(!active)return Task.FromResult(500);
        var view=meter.Read(c);
        ring.Add(view.Current);
        if(display)
        {
            if(Full)History=ring.Snapshot();
            else NetworkTrend=ring.Snapshot(CapsulePoints);
        }
        Net=view;return Task.FromResult(display?c.sampling.netMs:5000);});}finally{meter.Flush();}}
    public void RefreshPageFiles(bool firstUse=false)
    {
        lock (pageFileGate)
        {
            if (stop.IsCancellationRequested || pageFileJob is { IsCompleted: false } || firstUse && pageFileJob != null)
                return;
            PageFiles=PageFileConfig.Reading;
            pageFileJob=Task.Run(() =>
            {
                if (stop.IsCancellationRequested) return;
                try { PageFiles=PageFileConfiguration.Read(); }
                catch (Exception ex) { PageFiles=PageFileConfig.Unreadable; Report(ex); }
            });
        }
    }

    async Task CpuLoop()
    {
        MachineMeter? meter=null;
        int seen=resume, capacity=C.sampling.historyPoints;
        var history=new Ring<CommitPoint>(capacity);
        var loadHistory=new Ring<double>(CapsulePoints);
        bool hadCpu=false;
        bool recording=false;
        try
        {
            await Loop(() =>
            {
                var config=C;
                bool visible=Visible, full=Full;
                bool disk=visible && full && Enabled(config,"disk");
                if (seen!=resume)
                {
                    seen=resume;
                    meter?.Dispose();
                    meter=null;
                    if (recording) history.Add(new(DateTime.Now,null));
                    if(hadCpu)loadHistory.Add(double.NaN);
                }
                if (capacity!=config.sampling.historyPoints)
                {
                    capacity=config.sampling.historyPoints;
                    history=new(capacity);
                    CommitHistory=[];
                    MemoryTrend=[];
                }
                bool memory=(visible && Enabled(config,"ram")) || MemoryPreview;
                if (memory)
                {
                    RefreshPageFiles(firstUse:true);
                    Memory=MemoryMeter.Read();
                    history.Add(new(Memory?.Time??DateTime.Now,Memory?.Committed));
                    if (full || MemoryPreview) CommitHistory=history.Snapshot();
                    if(visible && !full) MemoryTrend=history.Snapshot(CapsulePoints);
                }
                else
                {
                    Memory=null;
                    if (recording) history.Add(new(DateTime.Now,null));
                }
                recording=memory;
                bool cpuVisible=visible&&Enabled(config,"cpu");
                if (cpuVisible || disk)
                {
                    meter??=new();
                    Pc=meter.ReadSample(full,disk);
                }
                else
                {
                    Pc=null;
                    meter?.Dispose();
                    meter=null;
                }
                if(cpuVisible)
                {
                    loadHistory.Add(Pc?.Cpu??double.NaN);
                    if(!full)CpuTrend=loadHistory.Snapshot();
                }
                else if(hadCpu)loadHistory.Add(double.NaN);
                hadCpu=cpuVisible;
                return Task.FromResult(config.sampling.cpuMs);
            });
        }
        finally { meter?.Dispose(); }
    }
    async Task GpuLoop(){GpuMeter? meter=null;var alarm=new Alarm();int index=-1,seen=resume;var trend=new Ring<double>(CapsulePoints);bool shown=false;
    try{await Loop(()=>{var c=C;
        if(seen!=resume){seen=resume;meter?.Dispose();meter=null;if(shown)trend.Add(double.NaN);}
        bool display=Visible&&Enabled(c,"gpu");
        if((display)||c.thresholds.notify){
        if(index!=c.gpuIndex){index=c.gpuIndex;alarm=new();trend=new(CapsulePoints);GpuTrend=[];}
        meter??=new();Gpu=meter.Read(index);Cards=meter.Names;
        if(display){trend.Add(Gpu?.Load??double.NaN);if(!Full)GpuTrend=trend.Snapshot();}
        if(alarm.Update(Gpu?.Temp??double.NaN,c.thresholds.gpuTemp,c.thresholds.recovery,c.thresholds.cooldown,Environment.TickCount64)&&c.thresholds.notify)Alert?.Invoke("GPU");
        Warn=alarm.Active;
    }else{Gpu=null;meter?.Dispose();meter=null;}
        if(shown&&!display)trend.Add(double.NaN);
        shown=display;
        return Task.FromResult(c.sampling.gpuMs);});}finally{meter?.Dispose();}}
    async Task ThermalLoop(){
        CpuSensors? meter=null;var alarm=new Alarm();
        try{await Loop(()=>{var c=C;
            if((Visible&&Full&&Enabled(c,"cpu"))||c.thresholds.notify){
                meter??=new();Thermal=meter.Read();
                if(alarm.Update(Thermal.Temperature,c.thresholds.cpuTemp,c.thresholds.recovery,c.thresholds.cooldown,Environment.TickCount64)&&c.thresholds.notify)Alert?.Invoke("CPU");
                CpuWarn=alarm.Active;
            }else{Thermal=null;meter?.Dispose();meter=null;}
            return Task.FromResult(3000);
        });}finally{meter?.Dispose();}
    }
    async Task PingLoop(){var window=new Queue<bool>();string lastTarget="";using var ping=new Ping();await Loop(async()=>{var c=C;if(Full&&Visible&&Enabled(c,"ping")){
        string target=c.network.pingTarget=="gateway"?Net?.Gateway??"":c.network.pingTarget;if(lastTarget!=target){window.Clear();lastTarget=target;}
        if(target.Length==0)Latency="无网关";else try{var reply=await ping.SendPingAsync(target,1000);bool success=reply.Status==IPStatus.Success;
            if(success||reply.Status==IPStatus.TimedOut){window.Enqueue(success);if(window.Count>60)window.Dequeue();}
            string state=success?reply.RoundtripTime+" ms":reply.Status==IPStatus.TimedOut?"超时":"本地或路由错误";
            Latency=$"{target}   {state}   丢包 {window.Count(x=>!x)}/{window.Count}";
        }catch(PingException ex){Latency=ex.InnerException is SocketException se&&se.SocketErrorCode==SocketError.HostNotFound?"无法解析 "+target:"探测失败 "+target;}}
        return c.sampling.pingMs;});}
    public void Dispose(){stop.Cancel();Task.WaitAll(jobs);stop.Dispose();}
}

