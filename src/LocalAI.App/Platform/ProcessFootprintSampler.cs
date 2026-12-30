using System.Diagnostics;
using System.Management;

namespace LocalAI.App.Platform;

public sealed record ProcessFootprintSample(
    double AppCpuPercent,
    double AppRamMb,
    double WebViewCpuPercent,
    double WebViewRamMb,
    double EngineRamMb
);

public sealed class ProcessFootprintSampler
{
    private readonly Lock _lock = new();
    private DateTimeOffset _lastSampleAt = DateTimeOffset.UtcNow;
    private TimeSpan _lastAppCpu = Process.GetCurrentProcess().TotalProcessorTime;
    private readonly Dictionary<int, TimeSpan> _lastWebViewCpu = new();
    private HashSet<int> _localWebViewPids = [];
    private DateTimeOffset _lastPidScanAt = DateTimeOffset.MinValue;

    public ProcessFootprintSample Sample(int? enginePid)
    {
        lock (_lock)
        {
            var now = DateTimeOffset.UtcNow;
            var elapsedMs = Math.Max(50.0, (now - _lastSampleAt).TotalMilliseconds);
            var cores = Math.Max(1, Environment.ProcessorCount);

            double appCpuPct = 0;
            double appRamMb = 0;
            try
            {
                var self = Process.GetCurrentProcess();
                var curCpu = self.TotalProcessorTime;
                var deltaMs = (curCpu - _lastAppCpu).TotalMilliseconds;
                appCpuPct = Math.Clamp(Math.Round(deltaMs / (elapsedMs * cores) * 100.0, 2), 0, 100);
                _lastAppCpu = curCpu;
                appRamMb = Math.Round(self.WorkingSet64 / (1024.0 * 1024.0), 1);
            }
            catch
            {
            }

            if ((now - _lastPidScanAt).TotalSeconds >= 10)
            {
                _localWebViewPids = FindLocalWebViewPids();
                _lastPidScanAt = now;
            }

            double wvCpuPct = 0;
            double wvRamMb = 0;
            var activeWvPids = new HashSet<int>();
            try
            {
                foreach (var proc in Process.GetProcessesByName("msedgewebview2"))
                {
                    try
                    {
                        if (_localWebViewPids.Count > 0 && !_localWebViewPids.Contains(proc.Id))
                            continue;

                        activeWvPids.Add(proc.Id);
                        wvRamMb += proc.WorkingSet64 / (1024.0 * 1024.0);
                        var cur = proc.TotalProcessorTime;
                        if (_lastWebViewCpu.TryGetValue(proc.Id, out var prev))
                        {
                            var delta = (cur - prev).TotalMilliseconds;
                            if (delta > 0)
                            {
                                wvCpuPct += delta / (elapsedMs * cores) * 100.0;
                            }
                        }
                        _lastWebViewCpu[proc.Id] = cur;
                    }
                    catch
                    {
                    }
                    finally
                    {
                        proc.Dispose();
                    }
                }
            }
            catch
            {
            }

            foreach (var stalePid in _lastWebViewCpu.Keys.Where(id => !activeWvPids.Contains(id)).ToList())
            {
                _lastWebViewCpu.Remove(stalePid);
            }

            double engineRamMb = 0;
            if (enginePid is int pid)
            {
                try
                {
                    using var engProc = Process.GetProcessById(pid);
                    engineRamMb = Math.Round(engProc.WorkingSet64 / (1024.0 * 1024.0), 1);
                }
                catch
                {
                }
            }

            _lastSampleAt = now;

            return new ProcessFootprintSample(
                AppCpuPercent: appCpuPct,
                AppRamMb: appRamMb,
                WebViewCpuPercent: Math.Clamp(Math.Round(wvCpuPct, 2), 0, 100),
                WebViewRamMb: Math.Round(wvRamMb, 1),
                EngineRamMb: engineRamMb);
        }
    }

    private static HashSet<int> FindLocalWebViewPids()
    {
        var pids = new HashSet<int>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = 'msedgewebview2.exe'");
            foreach (var obj in searcher.Get())
            {
                var cmd = obj["CommandLine"]?.ToString();
                if (!string.IsNullOrWhiteSpace(cmd) &&
                    cmd.Contains("localAI", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(obj["ProcessId"]?.ToString(), out var pid))
                {
                    pids.Add(pid);
                }
            }
        }
        catch
        {
        }
        return pids;
    }
}
