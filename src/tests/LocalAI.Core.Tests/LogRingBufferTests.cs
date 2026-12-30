using LocalAI.Core.Services;
using Xunit;

namespace LocalAI.Core.Tests;

public sealed class LogRingBufferTests : IDisposable
{
    private readonly string _tempLogs = Path.Combine(Path.GetTempPath(), "LocalAI_LogTests_" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Append_EvictsOldestEntries_WhenCapacityExceeded()
    {
        var buffer = new LogRingBuffer(capacity: 10);

        for (var i = 1; i <= 15; i++)
        {
            buffer.Append("INFO", "test", $"msg-{i}");
        }

        var all = buffer.GetAll();
        Assert.Equal(10, all.Count);
        Assert.Equal("msg-6", all[0].Message);
        Assert.Equal("msg-15", all[^1].Message);
    }

    [Fact]
    public void PersistAndFilter_WritesJsonlAndFiltersByCategoryAndLevel()
    {
        var buffer = new LogRingBuffer(capacity: 50, logDirectory: _tempLogs);
        buffer.Step("supervisor", "Starting server");
        buffer.Command("supervisor", "llama-server.exe -m model.gguf", "PID 123");
        buffer.Append("INFO", "llama-server", "listening on 127.0.0.1", "server");
        buffer.Error("supervisor", "Sample error", "lifecycle");

        var files = Directory.GetFiles(_tempLogs, "localai-*.jsonl");
        Assert.Single(files);
        Assert.Equal(4, File.ReadAllLines(files[0]).Length);

        Assert.Single(buffer.GetFiltered(category: "command"));
        Assert.Single(buffer.GetFiltered(category: "server"));
        Assert.Single(buffer.GetFiltered(level: "STEP"));
        Assert.Single(buffer.GetFiltered(level: "ERROR"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempLogs))
        {
            Directory.Delete(_tempLogs, recursive: true);
        }
    }
}
