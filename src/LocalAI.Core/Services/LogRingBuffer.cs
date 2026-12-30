using System.Text.Json;
using System.Threading.Channels;
using LocalAI.Core.Models;

namespace LocalAI.Core.Services;

public sealed class LogRingBuffer
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly int _capacity;
    private readonly string? _logDirectory;
    private readonly Queue<LogEntry> _entries = new();
    private readonly List<Channel<LogEntry>> _subscribers = [];
    private readonly Lock _lock = new();
    private long _sequence;

    public LogRingBuffer(int capacity = 2000, string? logDirectory = null)
    {
        _capacity = Math.Max(10, capacity);
        _logDirectory = logDirectory;
        if (!string.IsNullOrWhiteSpace(_logDirectory))
        {
            Directory.CreateDirectory(_logDirectory);
        }
    }

    public string? LogDirectory => _logDirectory;

    public LogEntry Step(string source, string message, string? details = null)
        => Append("STEP", source, message, "lifecycle", details);

    public LogEntry Command(string source, string command, string? result = null)
        => Append("INFO", source, command, "command", result);

    public LogEntry Info(string source, string message, string category = "app", string? details = null)
        => Append("INFO", source, message, category, details);

    public LogEntry Warn(string source, string message, string category = "app", string? details = null)
        => Append("WARN", source, message, category, details);

    public LogEntry Error(string source, string message, string category = "app", string? details = null)
        => Append("ERROR", source, message, category, details);

    public LogEntry Append(string level, string source, string message, string category = "app", string? details = null)
    {
        LogEntry entry;
        List<Channel<LogEntry>> snapshot;

        lock (_lock)
        {
            entry = new LogEntry(++_sequence, DateTimeOffset.UtcNow, level, category, source, message, details);
            if (_entries.Count >= _capacity)
            {
                _entries.Dequeue();
            }
            _entries.Enqueue(entry);
            PersistEntry(entry);
            snapshot = [.. _subscribers];
        }

        foreach (var ch in snapshot)
        {
            ch.Writer.TryWrite(entry);
        }

        return entry;
    }

    public IReadOnlyList<LogEntry> GetAll()
    {
        lock (_lock)
        {
            return _entries.ToList();
        }
    }

    public IReadOnlyList<LogEntry> GetFiltered(string? category = null, string? level = null)
    {
        lock (_lock)
        {
            IEnumerable<LogEntry> query = _entries;
            if (!string.IsNullOrWhiteSpace(category))
            {
                query = query.Where(e => e.Category.Equals(category, StringComparison.OrdinalIgnoreCase));
            }
            if (!string.IsNullOrWhiteSpace(level))
            {
                query = query.Where(e => e.Level.Equals(level, StringComparison.OrdinalIgnoreCase));
            }
            return query.ToList();
        }
    }

    public ChannelReader<LogEntry> Subscribe(out Action unsubscribe)
    {
        var channel = Channel.CreateBounded<LogEntry>(new BoundedChannelOptions(256)
        {
            FullMode = BoundedChannelFullMode.DropOldest
        });

        lock (_lock)
        {
            _subscribers.Add(channel);
        }

        unsubscribe = () =>
        {
            lock (_lock)
            {
                _subscribers.Remove(channel);
            }
            channel.Writer.TryComplete();
        };

        return channel.Reader;
    }

    private void PersistEntry(LogEntry entry)
    {
        if (string.IsNullOrWhiteSpace(_logDirectory)) return;

        try
        {
            var fileName = $"localai-{entry.Timestamp.UtcDateTime:yyyy-MM-dd}.jsonl";
            var path = Path.Combine(_logDirectory, fileName);
            var line = JsonSerializer.Serialize(entry, JsonOptions) + Environment.NewLine;
            File.AppendAllText(path, line);
        }
        catch
        {
            // Logging persistence must never crash the application.
        }
    }
}
