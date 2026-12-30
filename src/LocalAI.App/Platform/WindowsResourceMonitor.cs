using System.Diagnostics;
using LocalAI.Core.Abstractions;
using LocalAI.Core.Models;

namespace LocalAI.App.Platform;

public sealed class WindowsResourceMonitor : IResourceMonitor
{
    public ResourceSnapshot GetSnapshot(YieldState yieldState = YieldState.Active, string? yieldedToProcess = null)
    {
        var (totalRam, availRam) = WindowsHardwareProbe.GetMemoryBytes();
        var freePercent = totalRam > 0 ? Math.Round(availRam * 100.0 / totalRam, 1) : 0;
        var workingSetMb = Math.Round(Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0), 1);

        return new ResourceSnapshot(
            TotalRamBytes: totalRam,
            AvailableRamBytes: availRam,
            FreeRamPercent: freePercent,
            ProcessWorkingSetMb: workingSetMb,
            YieldState: yieldState,
            YieldedToProcess: yieldedToProcess,
            CapturedAt: DateTimeOffset.UtcNow);
    }
}
