namespace LocalAI.Core.Models;

public enum EngineState
{
    Stopped,
    Starting,
    Running,
    Yielded,
    Error
}

public sealed record EngineStatus(
    EngineState State,
    string? ActiveModelId,
    string? ActiveModelPath,
    int? ProcessId,
    int? Port,
    string? ErrorMessage,
    DateTimeOffset UpdatedAt
);
