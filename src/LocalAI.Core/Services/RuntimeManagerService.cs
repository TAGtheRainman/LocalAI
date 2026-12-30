using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using LocalAI.Core.Models;

namespace LocalAI.Core.Services;

public sealed record RuntimeManifest(
    string Name,
    string Version,
    string Backend,
    string Asset,
    string SourceUrl,
    string Sha256,
    string InstalledAt
);

public sealed record SetupStepStatus(
    string Id,
    string Title,
    string Status, // "Ready" | "Missing" | "Pending" | "Optional"
    string Summary,
    string? Detail = null
);

public sealed record SetupReadiness(
    bool IsFullyReady,
    bool CanSwitchToCuda,
    string CurrentBackend,
    string RecommendedBackend,
    string? InstalledRuntimeVersion,
    int InstalledModelsCount,
    string? RecommendedStarterModelId,
    IReadOnlyList<SetupStepStatus> Steps
);

public sealed record RuntimeInstallProgress(
    string State, // "Idle" | "Downloading" | "Extracting" | "Completed" | "Failed"
    string Backend,
    string Message,
    double Percent,
    string? Error
);

public sealed class RuntimeManagerService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _toolsDirectory;
    private readonly LogRingBuffer _logs;
    private readonly HttpClient _http;
    private readonly Lock _lock = new();
    private RuntimeInstallProgress _installProgress = new("Idle", "vulkan", "Idle", 0, null);

    public RuntimeManagerService(string toolsDirectory, LogRingBuffer logs, HttpClient? httpClient = null)
    {
        _toolsDirectory = toolsDirectory;
        _logs = logs;
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        if (_http.DefaultRequestHeaders.UserAgent.Count == 0)
        {
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("LocalAI/0.3.0");
        }
    }

    public RuntimeInstallProgress GetInstallProgress()
    {
        lock (_lock)
        {
            return _installProgress;
        }
    }

    public RuntimeManifest? ReadManifest()
    {
        var path = Path.Combine(_toolsDirectory, "manifest.json");
        if (!File.Exists(path)) return null;

        try
        {
            var raw = JsonSerializer.Deserialize<RuntimeManifest>(File.ReadAllText(path), JsonOptions);
            if (raw is null) return null;

            var backend = !string.IsNullOrWhiteSpace(raw.Backend)
                ? raw.Backend
                : InferBackendFromAsset(raw.Asset);

            return raw with { Backend = backend };
        }
        catch
        {
            return null;
        }
    }

    public SetupReadiness GetSetupReadiness(
        HardwareInfo hw,
        IReadOnlyList<EvaluatedCatalogModel> models,
        AppSettings settings,
        LlamaServerSupervisor supervisor)
    {
        var manifest = ReadManifest();
        var binaryPath = supervisor.FindLlamaServerBinary();
        var runtimeReady = binaryPath is not null;
        var currentBackend = runtimeReady ? (manifest?.Backend ?? "vulkan") : "none";
        var external = supervisor.DetectExternalEngines();

        var gpuSummary = hw.Gpus.Count > 0
            ? $"{hw.Gpus[0].Name} ({hw.Gpus[0].VramBytes / (1024.0 * 1024.0 * 1024.0):F1} GB VRAM)"
            : "CPU-only";

        var canSwitchToCuda = runtimeReady &&
            hw.RecommendedBackend.Equals("cuda", StringComparison.OrdinalIgnoreCase) &&
            !currentBackend.Equals("cuda", StringComparison.OrdinalIgnoreCase);

        var installedModels = models.Where(m => m.IsInstalled).ToList();
        var starter = models
            .Where(m => m.Fit.Level is HardwareFitLevel.FitsInVram or HardwareFitLevel.CpuGpuSplit or HardwareFitLevel.CpuOnly)
            .OrderByDescending(m => m.IsInstalled)
            .ThenBy(m => m.Fit.Level)
            .FirstOrDefault();

        var externalText = external.Count > 0
            ? $" · Detected external: {string.Join(", ", external.Select(e => e.Name))}"
            : string.Empty;

        var steps = new List<SetupStepStatus>
        {
            new(
                "hardware",
                "1. Hardware & Drivers",
                "Ready",
                $"{hw.CpuName} · {hw.TotalRamBytes / (1024.0 * 1024.0 * 1024.0):F1} GB RAM · {gpuSummary}",
                $"Recommended backend: {hw.RecommendedBackend.ToUpperInvariant()}"
            ),
            new(
                "runtime",
                "2. Local AI Runtime (llama.cpp)",
                runtimeReady ? "Ready" : "Missing",
                runtimeReady
                    ? $"Installed {manifest?.Version ?? "local"} ({currentBackend.ToUpperInvariant()}){externalText}"
                    : "llama-server.exe not found. Download Vulkan or CUDA runtime to run models locally.",
                canSwitchToCuda
                    ? $"Currently using {currentBackend.ToUpperInvariant()}. NVIDIA GPU supports CUDA for faster prompt processing."
                    : binaryPath
            ),
            new(
                "model",
                "3. Local AI Model (.gguf)",
                installedModels.Count > 0 ? "Ready" : "Missing",
                installedModels.Count > 0
                    ? $"{installedModels.Count} model(s) ready in models/"
                    : "No .gguf model installed yet. Download a recommended starter model.",
                starter is not null ? $"Recommended: {starter.Model.Name} ({starter.Fit.Label})" : null
            ),
            new(
                "preferences",
                "4. Privacy & Workspace Mode",
                settings.SetupCompleted ? "Ready" : "Pending",
                settings.SetupCompleted
                    ? $"Configured ({settings.UiMode} UI, {(settings.OnlineModeEnabled ? "Online" : "Offline Air-Gapped")})"
                    : "Confirm Offline-First & Basic/Advanced mode preferences."
            )
        };

        var fullyReady = runtimeReady && installedModels.Count > 0 && settings.SetupCompleted;

        return new SetupReadiness(
            IsFullyReady: fullyReady,
            CanSwitchToCuda: canSwitchToCuda,
            CurrentBackend: currentBackend,
            RecommendedBackend: hw.RecommendedBackend,
            InstalledRuntimeVersion: manifest?.Version,
            InstalledModelsCount: installedModels.Count,
            RecommendedStarterModelId: starter?.Model.Id,
            Steps: steps);
    }

    public RuntimeInstallProgress StartInstallOrUpdate(
        string backend,
        AppSettings settings,
        LlamaServerSupervisor supervisor)
    {
        if (!settings.OnlineModeEnabled)
        {
            throw new InvalidOperationException("Online Mode is disabled. Enable Online Mode before downloading runtimes.");
        }

        lock (_lock)
        {
            if (_installProgress.State is "Downloading" or "Extracting")
            {
                return _installProgress;
            }
            _installProgress = new RuntimeInstallProgress("Downloading", backend, $"Checking latest llama.cpp ({backend}) release...", 5, null);
        }

        _ = Task.Run(() => InstallWorkerAsync(backend, supervisor));
        return GetInstallProgress();
    }

    private async Task InstallWorkerAsync(string backend, LlamaServerSupervisor supervisor)
    {
        var tempDir = Path.Combine(_toolsDirectory, "_tmp_install");
        try
        {
            _logs.Step("runtime", $"Starting llama.cpp ({backend.ToUpperInvariant()}) install/update");
            await supervisor.StopAsync();

            var releasesJson = await _http.GetStringAsync("https://api.github.com/repos/ggml-org/llama.cpp/releases?per_page=10");
            using var doc = JsonDocument.Parse(releasesJson);

            string? tag = null;
            string? mainAssetName = null;
            string? mainAssetUrl = null;
            string? cudartAssetName = null;
            string? cudartAssetUrl = null;

            var mainPattern = backend.ToLowerInvariant() switch
            {
                "cuda" => @"win-cuda-12\..*-x64\.zip$",
                "cpu" => @"win-cpu-x64\.zip$",
                _ => @"win-vulkan-x64\.zip$"
            };

            foreach (var rel in doc.RootElement.EnumerateArray())
            {
                if (!rel.TryGetProperty("assets", out var assets)) continue;
                foreach (var a in assets.EnumerateArray())
                {
                    var name = a.GetProperty("name").GetString() ?? "";
                    var url = a.GetProperty("browser_download_url").GetString() ?? "";
                    if (mainAssetUrl is null && Regex.IsMatch(name, mainPattern, RegexOptions.IgnoreCase) && !name.StartsWith("cudart", StringComparison.OrdinalIgnoreCase))
                    {
                        mainAssetName = name;
                        mainAssetUrl = url;
                        tag = rel.GetProperty("tag_name").GetString();
                    }
                    if (backend.Equals("cuda", StringComparison.OrdinalIgnoreCase) &&
                        cudartAssetUrl is null &&
                        Regex.IsMatch(name, @"^cudart-llama-bin-win-cuda-12\..*-x64\.zip$", RegexOptions.IgnoreCase))
                    {
                        cudartAssetName = name;
                        cudartAssetUrl = url;
                    }
                }
                if (mainAssetUrl is not null) break;
            }

            if (mainAssetUrl is null || mainAssetName is null || tag is null)
            {
                throw new InvalidOperationException($"No matching Windows x64 '{backend}' asset found in recent llama.cpp releases.");
            }

            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
            Directory.CreateDirectory(tempDir);

            var mainZip = Path.Combine(tempDir, mainAssetName);
            _logs.Command("runtime", $"GET {mainAssetUrl}", $"Release: {tag}");
            UpdateProgress("Downloading", backend, $"Downloading {mainAssetName} ({tag})...", 20, null);
            var sha256 = await DownloadWithHashAsync(mainAssetUrl, mainZip, backend, mainAssetName);

            string? cudartZip = null;
            if (cudartAssetUrl is not null && cudartAssetName is not null)
            {
                cudartZip = Path.Combine(tempDir, cudartAssetName);
                _logs.Command("runtime", $"GET {cudartAssetUrl}", "CUDA runtime DLLs");
                UpdateProgress("Downloading", backend, $"Downloading {cudartAssetName}...", 70, null);
                await DownloadWithHashAsync(cudartAssetUrl, cudartZip, backend, cudartAssetName);
            }

            UpdateProgress("Extracting", backend, $"Extracting {mainAssetName}...", 85, null);
            var llamaDir = Path.Combine(_toolsDirectory, "llama-cpp");
            if (Directory.Exists(llamaDir)) Directory.Delete(llamaDir, recursive: true);
            Directory.CreateDirectory(llamaDir);

            ZipFile.ExtractToDirectory(mainZip, llamaDir, overwriteFiles: true);
            if (cudartZip is not null)
            {
                ZipFile.ExtractToDirectory(cudartZip, llamaDir, overwriteFiles: true);
            }

            var manifest = new RuntimeManifest(
                Name: "llama.cpp",
                Version: tag,
                Backend: backend.ToLowerInvariant(),
                Asset: mainAssetName,
                SourceUrl: mainAssetUrl,
                Sha256: sha256,
                InstalledAt: DateTimeOffset.Now.ToString("o"));

            File.WriteAllText(Path.Combine(_toolsDirectory, "manifest.json"), JsonSerializer.Serialize(manifest, JsonOptions));

            UpdateProgress("Completed", backend, $"Installed llama.cpp {tag} ({backend.ToUpperInvariant()})", 100, null);
            _logs.Step("runtime", $"Installed llama.cpp {tag} ({backend.ToUpperInvariant()})", mainAssetName);
        }
        catch (Exception ex)
        {
            UpdateProgress("Failed", backend, $"Runtime install failed: {ex.Message}", 0, ex.Message);
            _logs.Error("runtime", $"Runtime install failed: {ex.Message}", "lifecycle", ex.ToString());
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
            }
            catch
            {
            }
        }
    }

    private async Task<string> DownloadWithHashAsync(string url, string destPath, string backend, string label)
    {
        using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        resp.EnsureSuccessStatusCode();
        var total = resp.Content.Headers.ContentLength ?? 0;

        await using var stream = await resp.Content.ReadAsStreamAsync();
        await using var file = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        var buffer = new byte[81920];
        long readTotal = 0;
        while (true)
        {
            var n = await stream.ReadAsync(buffer);
            if (n == 0) break;
            await file.WriteAsync(buffer.AsMemory(0, n));
            sha.AppendData(buffer, 0, n);
            readTotal += n;
            if (total > 0)
            {
                var pct = Math.Min(80, 15 + Math.Round(readTotal * 65.0 / total, 1));
                UpdateProgress("Downloading", backend, $"Downloading {label}...", pct, null);
            }
        }

        return Convert.ToHexString(sha.GetHashAndReset());
    }

    private void UpdateProgress(string state, string backend, string msg, double pct, string? error)
    {
        lock (_lock)
        {
            _installProgress = new RuntimeInstallProgress(state, backend, msg, pct, error);
        }
    }

    private static string InferBackendFromAsset(string? asset)
    {
        if (string.IsNullOrWhiteSpace(asset)) return "vulkan";
        if (asset.Contains("cuda", StringComparison.OrdinalIgnoreCase)) return "cuda";
        if (asset.Contains("cpu", StringComparison.OrdinalIgnoreCase)) return "cpu";
        return "vulkan";
    }
}
