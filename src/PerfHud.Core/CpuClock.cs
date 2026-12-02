using System;
using System.Runtime.InteropServices;

namespace PerfHud.Core;

public enum CpuClockSource { Unavailable, WindowsFeedback, WindowsFrequency }

public readonly record struct CpuClock(double MHz, CpuClockSource Source)
{
    public static CpuClock FromWindows(double nominalMHz, double performancePercent, double frequencyMHz)
    {
        double estimated=nominalMHz*performancePercent/100;
        if (nominalMHz>0 && performancePercent>0 && double.IsFinite(estimated) && estimated>0)
            return new(estimated, CpuClockSource.WindowsFeedback);
        if (double.IsFinite(frequencyMHz) && frequencyMHz>0)
            return new(frequencyMHz, CpuClockSource.WindowsFrequency);
        return new(double.NaN, CpuClockSource.Unavailable);
    }

    [DllImport("kernel32.dll")] static extern uint GetActiveProcessorCount(ushort group);
    [DllImport("powrprof.dll")] static extern int CallNtPowerInformation(int level, IntPtr input, uint inputSize,
        [Out] uint[] output, uint outputSize);

    internal static double ReadWindowsNominalMHz()
    {
        const int processorInformation=11, fields=6;
        uint processors=GetActiveProcessorCount(0xffff);
        if (processors is 0 or >4096) return double.NaN;
        var data=new uint[processors*fields];
        if (CallNtPowerInformation(processorInformation,IntPtr.Zero,0,data,checked((uint)data.Length*4))!=0)
            return double.NaN;
        double sum=0;
        int count=0;
        for (int i=1; i<data.Length; i+=fields)
        {
            uint nominalMHz=data[i];
            if (nominalMHz==0) continue;
            sum+=nominalMHz;
            count++;
        }
        return count>0?sum/count:double.NaN;
    }
}

public readonly record struct VideoMemory(double UsedBytes, double CapacityBytes)
{
    public double Fraction => double.IsFinite(UsedBytes) && UsedBytes>=0 &&
        double.IsFinite(CapacityBytes) && CapacityBytes>0 ? UsedBytes/CapacityBytes : double.NaN;
    public string Percentage => Format.Number(Fraction*100,"%");
    public string Amount => !double.IsFinite(UsedBytes) || UsedBytes<0 ? "—"
        : double.IsFinite(CapacityBytes) && CapacityBytes>0 ? string.Format("{0:0.0} / {1:0.0} GiB", UsedBytes/(1L<<30), CapacityBytes/(1L<<30))
        : Format.Number(UsedBytes/(1L<<30)," GiB","0.0");
}

