using System;
using System.Globalization;
using System.Runtime.InteropServices;

namespace PerfHud.Core;

public sealed record MemorySample(DateTime Time, ulong Committed, ulong CurrentLimit, ulong PhysicalTotal, ulong PhysicalAvailable)
{
    public ulong PhysicalUsed => PhysicalTotal - Math.Min(PhysicalTotal, PhysicalAvailable);
    public decimal? CurrentPercent => Percent(Committed, CurrentLimit);
    public decimal? CurrentRemaining => CurrentLimit == 0 ? null : (decimal)CurrentLimit - Committed;

    public ulong? ConfiguredLimit(PageFileConfig config) =>
        config.State == PageFileState.Manual && PhysicalTotal > 0 &&
        config.MaximumBytes > 0 && config.MaximumBytes <= ulong.MaxValue - PhysicalTotal
            ? PhysicalTotal + config.MaximumBytes
            : null;

    public static decimal? Percent(ulong value, ulong limit) => limit > 0 ? (decimal)value * 100 / limit : null;
}

public static class MemoryMeter
{
    [StructLayout(LayoutKind.Sequential)]
    struct PerformanceInformation
    {
        public uint Size;
        public nuint CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable, SystemCache;
        public nuint KernelTotal, KernelPaged, KernelNonPaged, PageSize;
        public uint Handles, Processes, Threads;
    }

    [DllImport("psapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetPerformanceInfo(out PerformanceInformation info, uint size);

    static readonly uint InfoSize = (uint)Marshal.SizeOf<PerformanceInformation>();

    public static MemorySample? Read()
    {
        if (!GetPerformanceInfo(out var info, InfoSize) || info.PageSize == 0)
            return null;
        try
        {
            ulong page = info.PageSize;
            return checked(new(DateTime.Now, (ulong)info.CommitTotal * page, (ulong)info.CommitLimit * page,
                (ulong)info.PhysicalTotal * page, (ulong)info.PhysicalAvailable * page));
        }
        catch (OverflowException) { return null; }
    }
}

public sealed record CommitPoint(DateTime Time, ulong? Bytes);

public sealed record CommitDisplay(string Capsule, string Main, string Basis, string Estimate, string Current,
    string Details, string Tooltip, bool Pressure)
{
    const decimal GiB = 1073741824m;
    public static string Number(decimal value) => (value / GiB).ToString("0.0", CultureInfo.CurrentCulture);
    public static string Size(decimal? value) => value is {} bytes ? Number(bytes) + " GiB" : "—";
    static string Ratio(decimal? value) => value is {} percent ? $"{percent:0}%" : "—";

    public static CommitDisplay From(MemorySample? sample, PageFileConfig config)
    {
        string configDetails = config.Describe();
        if (sample is null)
            return new("—", "已提交 —", "等待实时内存采样", "", "当前提交上限 —", configDetails,
                "等待 Windows 实时提交量", false);

        ulong? estimate = sample.ConfiguredLimit(config);
        ulong current = sample.CurrentLimit;
        string amount = Number(sample.Committed);
        string capsule = estimate is {} estimated
            ? $"{amount} / ≈{Number(estimated)} GiB"
            : current > 0 ? $"{amount} / {Number(current)} GiB（当前）" : $"{amount} GiB / —（当前）";
        string basis = estimate is {} limit
            ? $"占配置估算上限 {Ratio(MemorySample.Percent(sample.Committed, limit))}"
            : $"占当前提交上限 {Ratio(sample.CurrentPercent)}";
        string formula = estimate is {} total
            ? $"配置估算上限 ≈{Size(total)} · 物理内存 {Number(sample.PhysicalTotal)} + 页面文件最大值 {Number(config.MaximumBytes)}"
            : "";
        if (config.Pending) formula = formula.Length == 0 ? "配置待生效" : formula + " · 配置待生效";
        string currentLine = $"当前提交上限 {Size(current == 0 ? null : current)} · 已用 {Ratio(sample.CurrentPercent)} · 当前余量 {Size(sample.CurrentRemaining)}";
        string details = $"物理内存已用 / 总量 {Size(sample.PhysicalUsed)} / {Size(sample.PhysicalTotal)}\n{configDetails}";
        string tooltip = $"{currentLine}\n{(estimate.HasValue ? "≈ 表示按配置估算。页面文件增长取决于可用磁盘空间。\n" : "")}{configDetails}\n采样于 {sample.Time:HH:mm:ss}";
        return new(capsule, $"已提交 {amount} GiB", basis, formula, currentLine, details, tooltip,
            sample.CurrentPercent >= 90);
    }
}

