using LocalAI.Core.Services;
using Xunit;

namespace LocalAI.Core.Tests;

public sealed class UiTelemetryLoggerTests : IDisposable
{
    private readonly string _tempLogs = Path.Combine(Path.GetTempPath(), "LocalAI_UiTelTests_" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Record_PersistsJsonlAndComputesPeakSummary()
    {
        var logger = new UiTelemetryLogger(_tempLogs, capacity: 50);

        logger.Record(new UiTelemetryEvent(
            DateTimeOffset.UtcNow, "drawer-open", "models", 12.5, 180, 1.2, 48.0, 4.5, 140.0, 0), enabled: true);
        logger.Record(new UiTelemetryEvent(
            DateTimeOffset.UtcNow, "chat-complete", "stream", 45.2, 240, 2.8, 50.0, 9.1, 155.0, 4600), enabled: true);

        var files = Directory.GetFiles(_tempLogs, "ui-perf-*.jsonl");
        Assert.Single(files);
        Assert.Equal(2, File.ReadAllLines(files[0]).Length);

        var summary = logger.GetSummary();
        Assert.Equal(2, summary.EventCount);
        Assert.Equal(2.8, summary.PeakAppCpuPercent);
        Assert.Equal(9.1, summary.PeakWebViewCpuPercent);
        Assert.Equal(155.0, summary.PeakWebViewRamMb);
        Assert.Equal(240, summary.MaxDomNodes);
        Assert.Equal("chat-complete", summary.SlowestEvents[0].EventType);
    }

    [Fact]
    public void Record_DoesNothing_WhenDisabled()
    {
        var logger = new UiTelemetryLogger(_tempLogs, capacity: 50);
        logger.Record(new UiTelemetryEvent(
            DateTimeOffset.UtcNow, "heartbeat", "window", 0, 100, 0.1, 40, 0.5, 100, 0), enabled: false);

        var files = Directory.GetFiles(_tempLogs, "ui-perf-*.jsonl");
        Assert.Empty(files);
        Assert.Equal(0, logger.GetSummary().EventCount);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempLogs))
        {
            Directory.Delete(_tempLogs, recursive: true);
        }
    }
}
