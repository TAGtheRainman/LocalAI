using LocalAI.Core.Models;

namespace LocalAI.Core.Abstractions;

public interface IResourceMonitor
{
    ResourceSnapshot GetSnapshot(YieldState yieldState = YieldState.Active, string? yieldedToProcess = null);
}
