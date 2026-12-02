using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PerfHud.Core;

public enum PageFileState { Reading, Manual, SystemManaged, VolumeManaged, Disabled, Unreadable }

public sealed record PageFile(string Path, uint InitialMiB, uint MaximumMiB)
{
    public bool Managed => MaximumMiB == 0 || InitialMiB == 0 || Path.StartsWith("?:", StringComparison.Ordinal);
}
public sealed record ActivePageFile(string Path, uint AllocatedMiB, bool Temporary);
public sealed record PageFileConfig(PageFileState State, IReadOnlyList<PageFile> Files, ulong MaximumBytes,
    bool Pending, bool RuntimeConfirmed)
{
    public static PageFileConfig Reading { get; } = new(PageFileState.Reading, [], 0, false, false);
    public static PageFileConfig Unreadable { get; } = new(PageFileState.Unreadable, [], 0, false, false);
    public string Describe()
    {
        string headline = State switch
        {
            PageFileState.Manual => "页面文件为手动配置",
            PageFileState.SystemManaged => "页面文件由 Windows 自动管理，使用当前提交上限",
            PageFileState.VolumeManaged => "存在系统管理的卷，使用当前提交上限",
            PageFileState.Disabled => "页面文件已禁用，使用当前提交上限",
            PageFileState.Reading => "正在读取页面文件配置，暂用当前提交上限",
            _ => "页面文件配置无法确认，使用当前提交上限"
        };
        if (Pending) headline += " · 配置待生效";
        if (State == PageFileState.Manual && !RuntimeConfirmed) headline += " · 当前分配状态不可用";
        return string.Join("\n", Files.Select(f => f.Managed
            ? $"{f.Path}  系统管理"
            : $"{f.Path}  初始 {f.InitialMiB} MiB  最大 {f.MaximumMiB} MiB").Prepend(headline));
    }
}

public static class PageFileConfiguration
{
    const string MemoryKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management";
    const ulong MiB = 1024 * 1024;
    static readonly Regex Entry = new(@"^(?<path>.+?)\s+(?<initial>[0-9]+)\s+(?<maximum>[0-9]+)$", RegexOptions.CultureInvariant);

    public static PageFileConfig Read()
    {
        try
        {
            bool? managed = Query("SELECT AutomaticManagedPagefile FROM Win32_ComputerSystem",
                row => row["AutomaticManagedPagefile"] as bool?).SingleOrDefault();
            if (managed is true)
                return Inspect(true, null, null);
            if (managed is null)
                return PageFileConfig.Unreadable;

            // Win32_PageFileSetting maps its configured limits to PagingFiles. Reading the full
            // multi-string also preserves system-managed entries that WMI may omit.
            using var key = Registry.LocalMachine.OpenSubKey(MemoryKey, writable:false);
            var entries = key?.GetValue("PagingFiles") as string[];
            if (entries is null)
                return PageFileConfig.Unreadable;

            ActivePageFile[]? active = null;
            try
            {
                active = Query("SELECT Name, AllocatedBaseSize, TempPageFile FROM Win32_PageFileUsage",
                    row => new ActivePageFile((string)row["Name"], (uint)row["AllocatedBaseSize"], row["TempPageFile"] is true));
            }
            catch (Exception ex) when (ReadFailure(ex)) { }
            return Inspect(managed, entries, active);
        }
        catch (Exception ex) when (ReadFailure(ex)) { return PageFileConfig.Unreadable; }
    }

    static bool ReadFailure(Exception ex) =>
        ex is ManagementException or COMException or UnauthorizedAccessException or SecurityException
            or InvalidCastException or InvalidOperationException or System.IO.IOException or TimeoutException;

    static T[] Query<T>(string query, Func<ManagementBaseObject,T> read)
    {
        using var search = new ManagementObjectSearcher(@"root\cimv2", query,
            new EnumerationOptions { ReturnImmediately = true, Rewindable = false, Timeout = TimeSpan.FromSeconds(3) });
        using var rows = search.Get();
        var result = new List<T>();
        foreach (ManagementBaseObject row in rows)
            using (row) result.Add(read(row));
        return result.ToArray();
    }

    public static PageFileConfig Inspect(bool? systemManaged, string[]? entries, ActivePageFile[]? active)
    {
        if (systemManaged is true) return new(PageFileState.SystemManaged, [], 0, false, false);
        if (systemManaged is null || entries is null) return PageFileConfig.Unreadable;
        var files = new Dictionary<string,PageFile>(StringComparer.OrdinalIgnoreCase);
        foreach (string item in entries.Where(s => !string.IsNullOrWhiteSpace(s)))
        {
            string entry = item.Trim();
            var match = Entry.Match(entry);
            uint initial = 0, maximum = 0;
            string path = Normalize(match.Success ? match.Groups["path"].Value : entry);
            if (match.Success &&
                (!uint.TryParse(match.Groups["initial"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out initial) ||
                 !uint.TryParse(match.Groups["maximum"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out maximum) ||
                 (maximum != 0 && initial > maximum)))
                return PageFileConfig.Unreadable;
            if (!Regex.IsMatch(path, @"^[A-Za-z?]:\\[^:]+$") ||
                (!match.Success && !path.StartsWith("?:", StringComparison.Ordinal)) ||
                !files.TryAdd(path, new(path, initial, maximum)))
                return PageFileConfig.Unreadable;
        }
        var configured = files.Values.ToArray();
        bool wildcard = configured.Any(f => f.Path.StartsWith("?:", StringComparison.Ordinal));
        bool pending = active is not null && !wildcard &&
            (active.Length != configured.Length ||
             active.Any(a => a.Temporary || !files.TryGetValue(Normalize(a.Path), out var file)
                 || (!file.Managed && (a.AllocatedMiB < file.InitialMiB || a.AllocatedMiB > file.MaximumMiB))));
        if (configured.Length == 0)
            return active is null ? PageFileConfig.Unreadable : new(PageFileState.Disabled, [], 0, pending, true);
        if (configured.Any(f => f.Managed))
            return new(PageFileState.VolumeManaged, configured, 0, pending, active is not null);
        ulong sum = 0;
        foreach (var file in configured) sum = checked(sum + file.MaximumMiB * MiB);
        return new(PageFileState.Manual, configured, sum, pending, active is not null);
    }

    static string Normalize(string path) => Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'))
        .Replace(@"\??\", "", StringComparison.Ordinal).Replace(@"\\?\", "", StringComparison.Ordinal);
}

