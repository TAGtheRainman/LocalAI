using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using LocalAI.Core.Models;

namespace LocalAI.Core.Services;

public sealed record DetectedExternalEngine(string Name, string Path, string Status);

public sealed class LlamaServerSupervisor : IAsyncDisposable
{
    private readonly string _toolsDirectory;
    private readonly LogRingBuffer _logs;
    private readonly Lock _lock = new();
    private readonly HttpClient _healthHttp = new() { Timeout = TimeSpan.FromSeconds(2) };

    private Process? _process;
    private EngineStatus _status = new(
        EngineState.Stopped,
        null,
        null,
        null,
        null,
        null,
        DateTimeOffset.UtcNow);

    public LlamaServerSupervisor(string toolsDirectory, LogRingBuffer logs)
    {
        _toolsDirectory = toolsDirectory;
        _logs = logs;
    }

    public EngineStatus GetStatus()
    {
        lock (_lock)
        {
            return _status;
        }
    }

    public string? FindLlamaServerBinary()
    {
        var bundled = Path.Combine(_toolsDirectory, "llama-cpp", "llama-server.exe");
        if (File.Exists(bundled))
        {
            return bundled;
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), "llama-server.exe");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public IReadOnlyList<DetectedExternalEngine> DetectExternalEngines()
    {
        var found = new List<DetectedExternalEngine>();
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var ollamaPath = Path.Combine(localAppData, "Programs", "Ollama", "ollama.exe");
        if (File.Exists(ollamaPath))
        {
            found.Add(new DetectedExternalEngine("Ollama", ollamaPath, "Detected"));
        }
        else
        {
            var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = Path.Combine(dir.Trim(), "ollama.exe");
                if (File.Exists(candidate))
                {
                    found.Add(new DetectedExternalEngine("Ollama", candidate, "Detected"));
                    break;
                }
            }
        }

        return found;
    }

    public async Task<EngineStatus> StartAsync(string modelPath, AppSettings settings, string? modelId = null, CancellationToken ct = default)
    {
        lock (_lock)
        {
            if (_status.State == EngineState.Starting &&
                _process is not null &&
                !_process.HasExited &&
                string.Equals(_status.ActiveModelPath, modelPath, StringComparison.OrdinalIgnoreCase))
            {
                _logs.Info("supervisor", $"Start already in progress for {Path.GetFileName(modelPath)}", "lifecycle");
                return _status;
            }
        }

        await StopAsync(ct);

        _logs.Step("supervisor", $"Preparing to start llama-server for {Path.GetFileName(modelPath)}");

        var binary = FindLlamaServerBinary();
        if (binary is null)
        {
            var err = "llama-server.exe not found in tools/llama-cpp/.";
            _logs.Error("supervisor", err, "lifecycle");
            return UpdateStatus(new EngineStatus(EngineState.Error, modelId, modelPath, null, null, err, DateTimeOffset.UtcNow));
        }

        if (!File.Exists(modelPath))
        {
            var err = $"Model file not found: {modelPath}";
            _logs.Error("supervisor", err, "lifecycle");
            return UpdateStatus(new EngineStatus(EngineState.Error, modelId, modelPath, null, null, err, DateTimeOffset.UtcNow));
        }

        var port = settings.EnginePort > 0 ? settings.EnginePort : GetFreeTcpPort();
        var args = new List<string>
        {
            "-m", $"\"{modelPath}\"",
            "--host", "127.0.0.1",
            "--port", port.ToString(),
            "-c", settings.ContextLength.ToString()
        };

        var ngl = settings.GpuLayers >= 0 ? settings.GpuLayers : 999;
        args.Add("-ngl");
        args.Add(ngl.ToString());

        if (settings.Threads > 0)
        {
            args.Add("-t");
            args.Add(settings.Threads.ToString());
        }

        var argsJoined = string.Join(" ", args);
        UpdateStatus(new EngineStatus(EngineState.Starting, modelId, modelPath, null, port, null, DateTimeOffset.UtcNow));
        _logs.Command("supervisor", $"\"{binary}\" {argsJoined}", $"Target endpoint: http://127.0.0.1:{port}");

        var psi = new ProcessStartInfo
        {
            FileName = binary,
            Arguments = argsJoined,
            WorkingDirectory = Path.GetDirectoryName(binary)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
                _logs.Append("INFO", "llama-server", e.Data, "server");
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
                _logs.Append("INFO", "llama-server", e.Data, "server");
        };
        process.Exited += (_, _) =>
        {
            lock (_lock)
            {
                if (_process == process && _status.State is EngineState.Running or EngineState.Starting)
                {
                    _logs.Warn("supervisor", $"llama-server exited with code {process.ExitCode}", "lifecycle");
                    _status = new EngineStatus(EngineState.Stopped, null, null, null, null, null, DateTimeOffset.UtcNow);
                }
            }
        };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        lock (_lock)
        {
            _process = process;
        }

        _logs.Step("supervisor", $"llama-server spawned (PID {process.Id}). Waiting for /health on port {port}...");
        var ready = await WaitForHealthAsync(process, port, ct);
        if (!ready)
        {
            var err = process.HasExited
                ? $"llama-server exited prematurely (code {process.ExitCode})."
                : "llama-server did not become healthy within 30 seconds.";
            _logs.Error("supervisor", err, "lifecycle");
            return UpdateStatus(new EngineStatus(EngineState.Error, modelId, modelPath, process.HasExited ? null : process.Id, port, err, DateTimeOffset.UtcNow));
        }

        _logs.Step("supervisor", $"llama-server ready on http://127.0.0.1:{port}", $"PID {process.Id} · Model {Path.GetFileName(modelPath)}");
        return UpdateStatus(new EngineStatus(EngineState.Running, modelId, modelPath, process.Id, port, null, DateTimeOffset.UtcNow));
    }

    private async Task<bool> WaitForHealthAsync(Process process, int port, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        var url = $"http://127.0.0.1:{port}/health";

        while (DateTimeOffset.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            if (process.HasExited) return false;

            try
            {
                using var resp = await _healthHttp.GetAsync(url, ct);
                if (resp.IsSuccessStatusCode)
                {
                    _logs.Command("supervisor", $"GET {url}", $"HTTP {(int)resp.StatusCode} OK");
                    return true;
                }
            }
            catch
            {
                // Still loading model into VRAM/RAM
            }

            await Task.Delay(500, ct);
        }

        return false;
    }

    public async Task<EngineStatus> StopAsync(CancellationToken ct = default)
    {
        return await StopInternalAsync(EngineState.Stopped, null, ct);
    }

    public async Task<EngineStatus> YieldAsync(string reason, CancellationToken ct = default)
    {
        _logs.Step("auto-yield", $"Yielding engine resources: {reason}");
        return await StopInternalAsync(EngineState.Yielded, reason, ct);
    }

    private async Task<EngineStatus> StopInternalAsync(EngineState targetState, string? reason, CancellationToken ct)
    {
        Process? proc;
        lock (_lock)
        {
            proc = _process;
            _process = null;
        }

        if (proc is not null)
        {
            try
            {
                _logs.Step("supervisor", $"Stopping llama-server (PID {proc.Id})...");
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                    await proc.WaitForExitAsync(ct);
                }
                _logs.Step("supervisor", "llama-server stopped cleanly.");
            }
            catch (Exception ex)
            {
                _logs.Warn("supervisor", $"Error stopping llama-server: {ex.Message}", "lifecycle");
            }
            finally
            {
                proc.Dispose();
            }
        }

        return UpdateStatus(new EngineStatus(targetState, null, null, null, null, reason, DateTimeOffset.UtcNow));
    }

    private EngineStatus UpdateStatus(EngineStatus status)
    {
        lock (_lock)
        {
            _status = status;
            return status;
        }
    }

    private static int GetFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _healthHttp.Dispose();
    }
}
