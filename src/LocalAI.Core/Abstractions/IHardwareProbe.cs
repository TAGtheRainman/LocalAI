using LocalAI.Core.Models;

namespace LocalAI.Core.Abstractions;

public interface IHardwareProbe
{
    Task<HardwareInfo> ProbeAsync(CancellationToken ct = default);
}
