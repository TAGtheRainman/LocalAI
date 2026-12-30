using System.Text.Json;

namespace LocalAI.Core.Services;

public sealed record UiTelemetryEvent(
    DateTimeOffset Timestamp,
    string EventType,
    string Target,
    double RenderDurationMs,
    int DomNodeCount,
    double AppCpuPercent,
    double AppRamMb,
    double WebViewCpuPercent,
    double WebViewRamMb,
    double EngineRamMb,
    string? Meta = null
);

public sealed record UiTelemetrySummary(
    int EventCount,
    double PeakAppCpuPercent,
    double PeakWebViewCpuPercent,
    double PeakWebViewRamMb,
    int MaxDomNodes,
    IReadOnlyList<UiTelemetryEvent> SlowestEvents
);

/// <summary>
/// Isolated, removable UI & process footprint telemetry logger writing daily ui-perf-*.jsonl files.
/// </summary>
public sealed class UiTelemetryLogger
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string? _logDirectory;
    private readonly int _capacity;
    private readonly Queue<UiTelemetryEvent> _events = new();
    private readonly Lock _lock = new();

    public UiTelemetryLogger(string? logDirectory = null, int capacity = 500)
    {
        _logDirectory = logDirectory;
        _capacity = Math.Max(10, capacity);
        if (!string.IsNullOrWhiteSpace(_logDirectory))
        {
            Directory.CreateDirectory(_logDirectory);
        }
    }

    public void Record(UiTelemetryEvent evt, bool enabled = true)
    {
        if (!enabled) return;

        lock (_lock)
        {
            if (_events.Count >= _capacity)
            {
                _events.Dequeue();
            }
            _events.Enqueue(evt);

            if (!string.IsNullOrWhiteSpace(_logDirectory))
            {
                try
                {
                    var fileName = $"ui-perf-{evt.Timestamp.UtcDateTime:yyyy-MM-dd}.jsonl";
                    var path = Path.Combine(_logDirectory, fileName);
                    File.AppendAllText(path, JsonSerializer.Serialize(evt, JsonOptions) + Environment.NewLine);
                }
                catch
                {
                    // Telemetry must never disrupt UI execution.
                }
            }
        }
    }

    public UiTelemetrySummary GetSummary()
    {
        lock (_lock)
        {
            if (_events.Count == 0)
            {
                return new UiTelemetrySummary(0, 0, 0, 0, 0, []);
            }

            return new UiTelemetrySummary(
                EventCount: _events.Count,
                PeakAppCpuPercent: _events.Max(e => e.AppCpuPercent),
                PeakWebViewCpuPercent: _events.Max(e => e.WebViewCpuPercent),
                PeakWebViewRamMb: _events.Max(e => e.WebViewRamMb),
                MaxDomNodes: _events.Max(e => e.DomNodeCount),
                SlowestEvents: _events.OrderByDescending(e => e.RenderDurationMs).Take(10).ToList());
        }
    }
}
