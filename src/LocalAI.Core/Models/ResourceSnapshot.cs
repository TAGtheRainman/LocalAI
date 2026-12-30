namespace LocalAI.Core.Models;

public enum YieldState
{
    Active,
    Yielded
}

public sealed record ResourceSnapshot(
    long TotalRamBytes,
    long AvailableRamBytes,
    double FreeRamPercent,
    double ProcessWorkingSetMb,
    YieldState YieldState,
    string? YieldedToProcess,
    DateTimeOffset CapturedAt
);
