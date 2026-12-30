using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using LocalAI.Core.Abstractions;
using LocalAI.Core.Models;
using LocalAI.Core.Services;
using Microsoft.Win32;

namespace LocalAI.App.Platform;

public sealed class WindowsHardwareProbe : IHardwareProbe
{
    private const string DisplayAdapterClassKey = @"SYSTEM\ControlSet001\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    private static readonly string[] VirtualAdapterMarkers =
    [
        "Parsec",
        "Microsoft Basic",
        "Citrix",
        "Indirect Display",
        "RDP",
        "Virtual",
        "Meta"
    ];

    private readonly string _modelsDirectory;
    private readonly LogRingBuffer? _logs;
    private bool _loggedInitialProbe;

    public WindowsHardwareProbe(string modelsDirectory, LogRingBuffer? logs = null)
    {
        _modelsDirectory = modelsDirectory;
        _logs = logs;
    }

    public Task<HardwareInfo> ProbeAsync(CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var (totalRam, availRam) = GetMemoryBytes();
            var cpuName = GetCpuName();
            var (gpus, skipped) = GetGpus();
            var freeDisk = GetFreeDiskBytes(_modelsDirectory);
            var backend = DetermineRecommendedBackend(gpus);

            if (!_loggedInitialProbe && _logs is not null)
            {
                _loggedInitialProbe = true;
                var gpuDesc = gpus.Count > 0
                    ? string.Join("; ", gpus.Select(g => $"{g.Name} ({g.VramBytes / (1024.0 * 1024.0 * 1024.0):F1} GB, drv {g.DriverVersion})"))
                    : "None";
                var skippedDesc = skipped.Count > 0 ? $"Filtered virtual: {string.Join(", ", skipped)}" : null;
                _logs.Info("hardware", $"Detected CPU: {cpuName} | RAM: {totalRam / (1024.0 * 1024.0 * 1024.0):F1} GB | Primary GPU: {gpuDesc} | Backend: {backend.ToUpperInvariant()}", "hardware", skippedDesc);
            }

            return new HardwareInfo(
                CpuName: cpuName,
                LogicalCores: Environment.ProcessorCount,
                TotalRamBytes: totalRam,
                AvailableRamBytes: availRam,
                Gpus: gpus,
                FreeDiskBytes: freeDisk,
                RecommendedBackend: backend);
        }, ct);
    }

    private static string DetermineRecommendedBackend(IReadOnlyList<GpuInfo> gpus)
    {
        if (gpus.Any(g => g.Vendor.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) && g.VramBytes >= 2L * 1024 * 1024 * 1024))
            return "cuda";
        if (gpus.Any(g => g.VramBytes >= 2L * 1024 * 1024 * 1024))
            return "vulkan";
        return "cpu";
    }

    private static string GetCpuName()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_Processor");
            foreach (var obj in searcher.Get())
            {
                var name = obj["Name"]?.ToString()?.Trim();
                if (!string.IsNullOrWhiteSpace(name))
                    return name;
            }
        }
        catch
        {
        }
        return Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? "x64 Processor";
    }

    private static (IReadOnlyList<GpuInfo> Gpus, IReadOnlyList<string> Skipped) GetGpus()
    {
        var list = new List<GpuInfo>();
        var skipped = new List<string>();
        var registryVram = ReadRegistryVramMap();

        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, AdapterCompatibility, AdapterRAM, DriverVersion FROM Win32_VideoController");
            foreach (var obj in searcher.Get())
            {
                var name = obj["Name"]?.ToString()?.Trim() ?? "Unknown GPU";
                var compat = obj["AdapterCompatibility"]?.ToString()?.Trim() ?? string.Empty;

                if (IsVirtualAdapter(name) || IsVirtualAdapter(compat))
                {
                    skipped.Add(name);
                    continue;
                }

                var vendor = !string.IsNullOrWhiteSpace(compat) ? compat : GuessVendor(name);
                long vram = 0;

                if (registryVram.TryGetValue(name, out var regBytes) && regBytes > 0)
                {
                    vram = regBytes;
                }
                else if (obj["AdapterRAM"] is not null && ulong.TryParse(obj["AdapterRAM"].ToString(), out var parsed))
                {
                    vram = parsed > long.MaxValue ? long.MaxValue : (long)parsed;
                }

                var driver = obj["DriverVersion"]?.ToString()?.Trim() ?? "unknown";
                list.Add(new GpuInfo(name, vendor, vram, driver));
            }
        }
        catch
        {
        }

        var sorted = list
            .OrderByDescending(g => g.VramBytes)
            .ThenByDescending(g => IsDiscreteVendor(g.Vendor))
            .ToList();

        return (sorted, skipped);
    }

    private static bool IsVirtualAdapter(string value)
        => !string.IsNullOrWhiteSpace(value) &&
           VirtualAdapterMarkers.Any(m => value.Contains(m, StringComparison.OrdinalIgnoreCase));

    private static bool IsDiscreteVendor(string vendor)
        => vendor.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ||
           vendor.Contains("AMD", StringComparison.OrdinalIgnoreCase) ||
           vendor.Contains("ATI", StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, long> ReadRegistryVramMap()
    {
        var map = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var baseKey = Registry.LocalMachine.OpenSubKey(DisplayAdapterClassKey);
            if (baseKey is null) return map;

            foreach (var subName in baseKey.GetSubKeyNames())
            {
                if (!subName.StartsWith("0", StringComparison.Ordinal)) continue;
                try
                {
                    using var sub = baseKey.OpenSubKey(subName);
                    if (sub is null) continue;

                    var desc = sub.GetValue("DriverDesc")?.ToString()?.Trim();
                    if (string.IsNullOrWhiteSpace(desc)) continue;

                    var qw = ParseRegistryMemoryValue(sub.GetValue("HardwareInformation.qwMemorySize"));
                    if (qw <= 0)
                    {
                        qw = ParseRegistryMemoryValue(sub.GetValue("HardwareInformation.MemorySize"));
                    }

                    if (qw > 0)
                    {
                        map[desc] = qw;
                    }
                }
                catch
                {
                }
            }
        }
        catch
        {
        }
        return map;
    }

    private static long ParseRegistryMemoryValue(object? raw)
    {
        switch (raw)
        {
            case long l when l > 0:
                return l;
            case ulong ul when ul > 0:
                return ul > long.MaxValue ? long.MaxValue : (long)ul;
            case int i when i > 0:
                return i;
            case uint ui when ui > 0:
                return ui;
            case byte[] bytes when bytes.Length >= 8:
                var u64 = BitConverter.ToUInt64(bytes, 0);
                return u64 > long.MaxValue ? long.MaxValue : (long)u64;
            case byte[] bytes when bytes.Length == 4:
                return BitConverter.ToUInt32(bytes, 0);
            default:
                return 0;
        }
    }

    private static string GuessVendor(string name)
    {
        if (name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)) return "NVIDIA";
        if (name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || name.Contains("Radeon", StringComparison.OrdinalIgnoreCase)) return "AMD";
        if (name.Contains("Intel", StringComparison.OrdinalIgnoreCase)) return "Intel";
        return "Unknown";
    }

    private static long GetFreeDiskBytes(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (!string.IsNullOrWhiteSpace(root))
            {
                return new DriveInfo(root).AvailableFreeSpace;
            }
        }
        catch
        {
        }
        return 0;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    internal static (long TotalRam, long AvailRam) GetMemoryBytes()
    {
        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref mem))
        {
            return ((long)mem.ullTotalPhys, (long)mem.ullAvailPhys);
        }

        var gcInfo = GC.GetGCMemoryInfo();
        return (gcInfo.TotalAvailableMemoryBytes, gcInfo.TotalAvailableMemoryBytes / 2);
    }
}
