using System;
using System.Linq;
using System.Collections.Generic;
using PerfHud.Core;

if (args.Contains("--probe"))
{
    using var gpu=new GpuMeter();
    using var pc=new MachineMeter();
    using var thermal=new CpuSensors();
    pc.ReadSample(true,true);
    gpu.Read(0);
    System.Threading.Thread.Sleep(1000);
    Console.WriteLine("Windows "+Environment.OSVersion.Version);
    Console.WriteLine("CPU "+MachineMeter.CpuName);
    Console.WriteLine(pc.ReadSample(true,true));
    Console.WriteLine(MemoryMeter.Read());
    Console.WriteLine(PageFileConfiguration.Read().Describe());
    Console.WriteLine(thermal.Read());
    for(int i=0;i<gpu.Names.Length;i++){Console.WriteLine(gpu.Names[i]);Console.WriteLine(gpu.Read(i));}
    return;
}
if (args.Contains("--commit-probe"))
{
    var detected=PageFileConfiguration.Read();
    Console.WriteLine($"配置状态 {detected.State} · 最大值字节 {detected.MaximumBytes} · 待生效 {detected.Pending}");
    Console.WriteLine(detected.Describe());
    var sample=MemoryMeter.Read();
    Console.WriteLine(sample);
    var view=CommitDisplay.From(sample,detected);
    Console.WriteLine(view.Capsule);
    Console.WriteLine(view.Estimate);
    Console.WriteLine(view.Current);
    return;
}

System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
int passed=0;
void Assert(bool condition,string name)
{
    if (!condition) throw new Exception("失败："+name);
    Console.WriteLine("通过  "+name);
    passed++;
}
var ring=new Ring<int>(3);
foreach(int i in new[]{1,2,3,4})ring.Add(i);
Assert(ring.Snapshot().SequenceEqual(new[]{2,3,4}),"环形缓冲区顺序和覆盖");
Assert(Format.Ema(double.NaN,10,.3)==10&&Format.Ema(10,20,.3)==13,"EMA");
Assert(Format.Bytes(1024*1024,true).EndsWith("MiB/s")&&Format.Bytes(0,true).EndsWith("KiB/s"),"速率单位和有效零");
var bas=new Baseline();
Assert(bas.Step(100,100,1)==null&&bas.Step(150,200,2)==(50L,100L,1d)&&bas.Step(1,201,3)==null&&bas.Step(50,300,40)==null,"首样本、实际间隔、负差、休眠间隔");
var loads=Engine.Loads(new Dictionary<string,double>{
    ["pid_1_luid_0x0_0x1_phys_0_eng_1_engtype_3D"]=20,["pid_2_luid_0x0_0x1_phys_0_eng_1_engtype_3D"]=30,
    ["pid_2_luid_0x0_0x1_phys_0_eng_2_engtype_Copy"]=40,["pid_2_luid_0x0_0x2_phys_0_eng_1_engtype_3D"]=60
});
Assert(loads["0x0_0x1 / 0"]==50&&loads["0x0_0x2 / 0"]==60,"按适配器及物理引擎聚合");
var config=Settings.Decode("""{"version":1,"window":{"mode":"Full"}}""");
Assert(config.window.mode=="Full"&&config.sampling.netMs==500&&config.modules.Length==7,"配置字段缺省与兼容");
var alarm=new Alarm();
Assert(alarm.Update(85,85,5,30,1000)&&!alarm.Update(82,85,5,30,1200)&&alarm.Active&&!alarm.Update(79,85,5,30,1400)&&!alarm.Active&&!alarm.Update(85,85,5,30,1600)&&alarm.Active,"温度迟滞及冷却");
const ulong GiB=1UL<<30;
var pages=PageFileConfiguration.Inspect(false, [@"E:\pagefile.sys 10240 20480"], [new(@"E:\pagefile.sys",10240,false)]);
var sample18=new MemorySample(DateTime.Now,18*GiB,26*GiB,16*GiB,4*GiB);
var view18=CommitDisplay.From(sample18,pages);
Assert(sample18.ConfiguredLimit(pages)==36*GiB && view18.Capsule=="18.0 / ≈36.0 GiB" &&
    view18.Basis.EndsWith("50%") && view18.Current.Contains("69%") && sample18.CurrentRemaining==8*GiB,"提交样例与两种分母");
var grown=sample18 with {CurrentLimit=30*GiB};
var grownView=CommitDisplay.From(grown,pages);
Assert(grownView.Capsule==view18.Capsule && grownView.Basis==view18.Basis &&
    grown.CurrentPercent==60 && grown.CurrentRemaining==12*GiB && grownView.Current.Contains("12.0 GiB"),"系统上限增长时估算主读数稳定");
var multiple=PageFileConfiguration.Inspect(false,[@"C:\pagefile.sys 1024 10240",@"D:\Page File.sys 5120 10240"],
    [new(@"C:\pagefile.sys",1024,false),new(@"D:\page file.sys",5120,false)]);
Assert(multiple.MaximumBytes==20*GiB && !multiple.Pending,"多页面文件求和及路径归一");
var mixed=PageFileConfiguration.Inspect(false,[@"C:\pagefile.sys 1024 10240",@"D:\pagefile.sys 0 0"],null);
var automatic=PageFileConfiguration.Inspect(true,null,null);
Assert(mixed.State==PageFileState.VolumeManaged && automatic.State==PageFileState.SystemManaged &&
    sample18.ConfiguredLimit(mixed)==null && CommitDisplay.From(sample18,automatic).Capsule=="18.0 / 26.0 GiB（当前）","部分卷自动管理与全局自动管理回退");
var disabled=PageFileConfiguration.Inspect(false,[],[]);
var unknown=PageFileConfiguration.Inspect(false,null,null);
Assert(disabled.State==PageFileState.Disabled && unknown.State==PageFileState.Unreadable &&
    CommitDisplay.From(sample18,disabled).Basis=="占当前提交上限 69%" && sample18.ConfiguredLimit(unknown)==null,"禁用和配置不可读按当前上限显示");
var pending=PageFileConfiguration.Inspect(false,[@"E:\pagefile.sys 10240 20480"],[new(@"E:\pagefile.sys",23000,false)]);
Assert(pending.Pending && CommitDisplay.From(sample18,pending).Details.Contains("配置待生效"),"根据活动分配识别配置待生效");
var noLimit=sample18 with {CurrentLimit=0,PhysicalTotal=0};
Assert(noLimit.CurrentPercent==null && noLimit.CurrentRemaining==null && noLimit.ConfiguredLimit(pages)==null &&
    CommitDisplay.From(null,pages).Capsule=="—" && !view18.Pressure &&
    CommitDisplay.From(sample18 with {CurrentLimit=19*GiB},pages).Pressure,"零分母、缺测与当前上限告警");
var oldModules=Settings.Decode("""{"version":1,"modules":[{"id":"cpu","visible":true,"order":1}]}""");
var ramOff=Settings.Decode("""{"version":1,"modules":[{"id":"ram","visible":false,"order":8}]}""");
Assert(oldModules.modules.Single(m=>m.id=="ram").visible && ramOff.modules.Single().order==8 && !ramOff.modules.Single().visible,
    "旧配置内存项默认启用，显式隐藏保留");
var boostedClock=CpuClock.FromWindows(2500,156,2500);
Assert(boostedClock.Source==CpuClockSource.WindowsFeedback && boostedClock.MHz==3900 &&
    CpuClock.FromWindows(2500,double.NaN,2500).Source==CpuClockSource.WindowsFrequency &&
    double.IsNaN(CpuClock.FromWindows(0,156,double.NaN).MHz),"Windows CPU 反馈频率保留睿频及缺测回退");
var videoMemory=new VideoMemory(6.25*GiB,8*GiB);
Assert(videoMemory.Amount=="6.3 / 8.0 GiB" && videoMemory.Percentage=="78%" &&
    new VideoMemory(0,8*GiB).Percentage=="0%" && new VideoMemory(6*GiB,double.NaN).Amount=="6.0 GiB" &&
    new VideoMemory(double.NaN,8*GiB).Amount=="—","专用显存字节、比例、零值和缺测");
Assert(ring.Snapshot(2).SequenceEqual(new[]{3,4}),"胶囊历史窗口保留最新数据");
var size=Settings.Decode("""{"version":1,"window":{"scale":1.25}}""");
Assert(size.WindowScale(false)==1.25 && size.WindowScale(true)==1.25,"旧配置继续使用原界面缩放");
size.layout.customCapsuleSize=true;
size.layout.capsuleScale=.75;
var restoredSize=Settings.Decode(size.Encode());
Assert(restoredSize.WindowScale(false)==.75 && restoredSize.WindowScale(true)==1.25,"胶囊自定义尺寸持久化且独立于面板");
Console.WriteLine($"共 {passed} 项通过");

