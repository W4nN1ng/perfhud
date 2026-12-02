using System;
using System.Linq;
using System.Collections.Generic;
using LibreHardwareMonitor.Hardware;

namespace PerfHud.Core;
public record CpuDetail(DateTime Time,double Temperature,string TemperatureName,double MHz,double Watts,double Fan);
public sealed class CpuSensors : IDisposable
{
    readonly Computer computer = new() { IsCpuEnabled = true };
    public CpuSensors() { computer.Open(); }

    static IEnumerable<ISensor> Collect(IHardware hardware)
    {
        hardware.Update();
        foreach(var sensor in hardware.Sensors) yield return sensor;
        foreach(var child in hardware.SubHardware)
            foreach(var sensor in Collect(child)) yield return sensor;
    }
    public CpuDetail Read()
    {
        var sensors = computer.Hardware.SelectMany(Collect).Where(s=>s.Value.HasValue && float.IsFinite(s.Value.Value)).ToArray();
        var temps = sensors.Where(s=>s.SensorType==SensorType.Temperature).ToArray();
        var temp = temps.FirstOrDefault(x=>x.Name=="CPU Package")
            ?? temps.FirstOrDefault(x=>x.Name.Contains("Tctl",StringComparison.OrdinalIgnoreCase))
            ?? temps.Where(x=>x.Name.Contains("Core",StringComparison.OrdinalIgnoreCase)).MaxBy(x=>x.Value);
        var clocks=sensors.Where(s=>s.SensorType==SensorType.Clock&&s.Name.Contains("Core",StringComparison.OrdinalIgnoreCase)).Select(s=>(double)s.Value!.Value);
        var watt=sensors.FirstOrDefault(s=>s.SensorType==SensorType.Power && s.Name.Contains("Package",StringComparison.OrdinalIgnoreCase));
        var fan=sensors.FirstOrDefault(s=>s.SensorType==SensorType.Fan && s.Name.Contains("CPU",StringComparison.OrdinalIgnoreCase));
        return new(DateTime.Now,temp?.Value??double.NaN,temp?.Name??"当前权限或硬件未提供 CPU 温度",
            clocks.DefaultIfEmpty(double.NaN).Average(),watt?.Value??double.NaN,fan?.Value??double.NaN);
    }
    public void Dispose()=>computer.Close();
}

