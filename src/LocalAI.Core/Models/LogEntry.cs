namespace LocalAI.Core.Models;

public sealed record LogEntry(
    long Sequence,
    DateTimeOffset Timestamp,
    string Level,
    string Category,
    string Source,
    string Message,
    string? Details = null
);
