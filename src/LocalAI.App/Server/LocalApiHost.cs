using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LocalAI.App.Platform;
using LocalAI.Core.Abstractions;
using LocalAI.Core.Models;
using LocalAI.Core.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;

namespace LocalAI.App.Server;

public sealed class LocalApiHost : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly WebApplication _app;
    private readonly HttpClient _chatHttp = new() { Timeout = TimeSpan.FromMinutes(10) };

    public int Port { get; }
    public string BaseUrl => $"http://127.0.0.1:{Port}";

    public LocalApiHost(
        string uiDirectory,
        string toolsDirectory,
        string appVersion,
        SettingsService settings,
        IHardwareProbe hardwareProbe,
        IResourceMonitor resourceMonitor,
        CuratedCatalogService catalog,
        LlamaServerSupervisor supervisor,
        ModelDownloadService downloader,
        RuntimeManagerService runtimeManager,
        UiTelemetryLogger uiTelemetry,
        ProcessFootprintSampler footprintSampler,
        LogRingBuffer logs,
        ISecretStore secrets)
    {
        Port = GetFreeTcpPort();
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(BaseUrl);

        _app = builder.Build();

        if (Directory.Exists(uiDirectory))
        {
            var provider = new PhysicalFileProvider(uiDirectory);
            _app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = provider });
            _app.UseStaticFiles(new StaticFileOptions { FileProvider = provider });
        }

        _app.MapGet("/api/health", () => Results.Ok(new { status = "ok", version = appVersion }));

        _app.MapGet("/api/hardware", async (CancellationToken ct) =>
        {
            var hw = await hardwareProbe.ProbeAsync(ct);
            return Results.Json(hw, JsonOptions);
        });

        _app.MapGet("/api/models/catalog", async (string? purpose, CancellationToken ct) =>
        {
            var hw = await hardwareProbe.ProbeAsync(ct);
            var currentSettings = settings.Get();
            var models = catalog.GetEvaluated(hw, currentSettings.ModelsDirectory, purpose, currentSettings.ContextLength);
            return Results.Json(models, JsonOptions);
        });

        _app.MapPost("/api/models/download", async (HttpRequest req, CancellationToken ct) =>
        {
            var payload = await JsonSerializer.DeserializeAsync<DownloadModelRequest>(req.Body, JsonOptions, ct);
            if (payload is null || string.IsNullOrWhiteSpace(payload.ModelId))
                return Results.BadRequest(new { error = "modelId is required." });

            var model = catalog.FindById(payload.ModelId);
            if (model is null)
                return Results.NotFound(new { error = $"Model '{payload.ModelId}' not found in catalog." });

            var currentSettings = settings.Get();
            if (!currentSettings.OnlineModeEnabled)
                return Results.BadRequest(new { error = "Online Mode is disabled. Enable Online Mode to download models." });

            var progress = downloader.StartDownload(model, currentSettings.ModelsDirectory, currentSettings);
            return Results.Json(progress, JsonOptions);
        });

        _app.MapGet("/api/models/downloads", () => Results.Json(downloader.GetAllProgress(), JsonOptions));

        _app.MapPost("/api/models/downloads/{modelId}/cancel", (string modelId) =>
        {
            var ok = downloader.CancelDownload(modelId);
            return Results.Json(new { cancelled = ok, modelId }, JsonOptions);
        });

        _app.MapGet("/api/settings", () => Results.Json(settings.Get(), JsonOptions));

        _app.MapPut("/api/settings", async (HttpRequest req) =>
        {
            var next = await JsonSerializer.DeserializeAsync<AppSettings>(req.Body, JsonOptions);
            if (next is null) return Results.BadRequest();
            var saved = settings.Replace(next, out var changes);
            if (changes.Count > 0)
            {
                logs.Info("settings", $"Updated: {string.Join(", ", changes)}", "lifecycle");
            }
            return Results.Json(saved, JsonOptions);
        });

        _app.MapGet("/api/setup/status", async (CancellationToken ct) =>
        {
            var hw = await hardwareProbe.ProbeAsync(ct);
            var currentSettings = settings.Get();
            var models = catalog.GetEvaluated(hw, currentSettings.ModelsDirectory, null, currentSettings.ContextLength);
            var readiness = runtimeManager.GetSetupReadiness(hw, models, currentSettings, supervisor);
            return Results.Json(new
            {
                readiness,
                installProgress = runtimeManager.GetInstallProgress()
            }, JsonOptions);
        });

        _app.MapPost("/api/tools/install", async (HttpRequest req, CancellationToken ct) =>
        {
            var payload = await JsonSerializer.DeserializeAsync<InstallRuntimeRequest>(req.Body, JsonOptions, ct);
            var backend = string.IsNullOrWhiteSpace(payload?.Backend) ? "vulkan" : payload.Backend;
            var currentSettings = settings.Get();
            if (!currentSettings.OnlineModeEnabled)
            {
                return Results.BadRequest(new { error = "Online Mode is disabled. Enable Online Mode to download/update runtimes." });
            }
            var progress = runtimeManager.StartInstallOrUpdate(backend, currentSettings, supervisor);
            return Results.Json(progress, JsonOptions);
        });

        _app.MapGet("/api/tools/install/status", () => Results.Json(runtimeManager.GetInstallProgress(), JsonOptions));

        _app.MapGet("/api/engine/status", () => Results.Json(supervisor.GetStatus(), JsonOptions));

        _app.MapPost("/api/engine/start", async (HttpRequest req, CancellationToken ct) =>
        {
            var payload = await JsonSerializer.DeserializeAsync<StartEngineRequest>(req.Body, JsonOptions, ct);
            if (payload is null || string.IsNullOrWhiteSpace(payload.ModelPath))
            {
                return Results.BadRequest(new { error = "modelPath is required." });
            }
            var status = await supervisor.StartAsync(payload.ModelPath, settings.Get(), payload.ModelId, ct);
            return Results.Json(status, JsonOptions);
        });

        _app.MapPost("/api/engine/stop", async (CancellationToken ct) =>
        {
            var status = await supervisor.StopAsync(ct);
            return Results.Json(status, JsonOptions);
        });

        _app.MapGet("/api/engine/logs", (string? category, string? level) =>
            Results.Json(logs.GetFiltered(category, level), JsonOptions));

        _app.MapGet("/api/logs/files", () =>
        {
            if (string.IsNullOrWhiteSpace(logs.LogDirectory) || !Directory.Exists(logs.LogDirectory))
                return Results.Json(Array.Empty<object>(), JsonOptions);

            var files = Directory.EnumerateFiles(logs.LogDirectory, "*.jsonl")
                .Select(p => new FileInfo(p))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Select(f => new { f.Name, f.Length, f.LastWriteTimeUtc })
                .ToList();
            return Results.Json(new { directory = logs.LogDirectory, files }, JsonOptions);
        });

        _app.MapGet("/api/engine/logs/stream", async (HttpContext ctx, CancellationToken ct) =>
        {
            ctx.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
            ctx.Response.Headers.ContentType = "text/event-stream";
            ctx.Response.Headers.CacheControl = "no-cache";

            var reader = logs.Subscribe(out var unsubscribe);
            try
            {
                await foreach (var entry in reader.ReadAllAsync(ct))
                {
                    var json = JsonSerializer.Serialize(entry, JsonOptions);
                    await ctx.Response.WriteAsync($"data: {json}\n\n", ct);
                    await ctx.Response.Body.FlushAsync(ct);
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                unsubscribe();
            }
        });

        _app.MapPost("/api/chat", async (HttpContext ctx, CancellationToken ct) =>
        {
            var eng = supervisor.GetStatus();
            if (eng.State != EngineState.Running || eng.Port is null)
            {
                ctx.Response.StatusCode = 400;
                await ctx.Response.WriteAsJsonAsync(new { error = "Engine is not running. Start a local model first." }, JsonOptions, ct);
                return;
            }

            var payload = await JsonSerializer.DeserializeAsync<ChatRequest>(ctx.Request.Body, JsonOptions, ct);
            if (payload is null || payload.Messages.Count == 0)
            {
                ctx.Response.StatusCode = 400;
                await ctx.Response.WriteAsJsonAsync(new { error = "messages array is required." }, JsonOptions, ct);
                return;
            }

            var targetUrl = $"http://127.0.0.1:{eng.Port}/v1/chat/completions";
            var forwardBody = JsonSerializer.Serialize(new
            {
                messages = payload.Messages,
                temperature = payload.Temperature ?? 0.7,
                stream = true
            }, JsonOptions);

            logs.Command("chat", $"POST {targetUrl}", $"Messages: {payload.Messages.Count}");

            using var reqMsg = new HttpRequestMessage(HttpMethod.Post, targetUrl)
            {
                Content = new StringContent(forwardBody, Encoding.UTF8, "application/json")
            };

            using var upstream = await _chatHttp.SendAsync(reqMsg, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!upstream.IsSuccessStatusCode)
            {
                var errText = await upstream.Content.ReadAsStringAsync(ct);
                logs.Error("chat", $"llama-server returned {(int)upstream.StatusCode}", "command", errText);
                ctx.Response.StatusCode = (int)upstream.StatusCode;
                await ctx.Response.WriteAsync(errText, ct);
                return;
            }

            ctx.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
            ctx.Response.Headers.ContentType = "text/event-stream";
            ctx.Response.Headers.CacheControl = "no-cache";

            await using var stream = await upstream.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream);
            while (await reader.ReadLineAsync(ct) is { } line)
            {
                await ctx.Response.WriteAsync(line + "\n", ct);
                if (line.Length == 0)
                {
                    await ctx.Response.Body.FlushAsync(ct);
                }
            }
        });

        _app.MapGet("/api/resources", () =>
        {
            var engineState = supervisor.GetStatus().State;
            var yieldState = engineState == EngineState.Yielded ? YieldState.Yielded : YieldState.Active;
            var snap = resourceMonitor.GetSnapshot(yieldState, supervisor.GetStatus().ErrorMessage);
            return Results.Json(snap, JsonOptions);
        });

        _app.MapGet("/api/tools", () =>
        {
            var manifestPath = Path.Combine(toolsDirectory, "manifest.json");
            object? manifest = null;
            if (File.Exists(manifestPath))
            {
                try
                {
                    manifest = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(manifestPath));
                }
                catch
                {
                }
            }

            var binary = supervisor.FindLlamaServerBinary();
            var external = supervisor.DetectExternalEngines();
            return Results.Json(new
            {
                llamaServerAvailable = binary is not null,
                llamaServerPath = binary,
                manifest,
                externalEngines = external
            }, JsonOptions);
        });

        _app.MapGet("/api/secrets/keys", () => Results.Json(secrets.ListKeys(), JsonOptions));

        _app.MapPut("/api/secrets/{key}", async (string key, HttpRequest req) =>
        {
            var payload = await JsonSerializer.DeserializeAsync<SecretPayload>(req.Body, JsonOptions);
            if (payload is null || string.IsNullOrWhiteSpace(payload.Value))
                return Results.BadRequest();
            secrets.SetSecret(key, payload.Value);
            logs.Info("secrets", $"Saved encrypted API key '{key}'.", "lifecycle");
            return Results.Ok(new { saved = key });
        });

        _app.MapDelete("/api/secrets/{key}", (string key) =>
        {
            secrets.DeleteSecret(key);
            return Results.Ok(new { deleted = key });
        });

        _app.MapPost("/api/telemetry/ui", async (HttpRequest req, CancellationToken ct) =>
        {
            if (!settings.Get().EnableUiTelemetry)
                return Results.Ok(new { recorded = 0, disabled = true });

            var payload = await JsonSerializer.DeserializeAsync<UiTelemetryBatchDto>(req.Body, JsonOptions, ct);
            if (payload?.Events is null || payload.Events.Count == 0)
                return Results.Ok(new { recorded = 0 });

            var sample = footprintSampler.Sample(supervisor.GetStatus().ProcessId);
            var now = DateTimeOffset.UtcNow;

            foreach (var item in payload.Events)
            {
                uiTelemetry.Record(new UiTelemetryEvent(
                    Timestamp: now,
                    EventType: item.EventType ?? "ui",
                    Target: item.Target ?? "unknown",
                    RenderDurationMs: Math.Round(item.RenderDurationMs, 2),
                    DomNodeCount: item.DomNodeCount,
                    AppCpuPercent: sample.AppCpuPercent,
                    AppRamMb: sample.AppRamMb,
                    WebViewCpuPercent: sample.WebViewCpuPercent,
                    WebViewRamMb: sample.WebViewRamMb,
                    EngineRamMb: sample.EngineRamMb,
                    Meta: item.Meta), enabled: true);
            }

            return Results.Ok(new { recorded = payload.Events.Count });
        });

        _app.MapGet("/api/telemetry/summary", () => Results.Json(uiTelemetry.GetSummary(), JsonOptions));
    }

    public Task StartAsync(CancellationToken ct = default) => _app.StartAsync(ct);

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        _chatHttp.Dispose();
    }

    private static int GetFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private sealed record StartEngineRequest(string ModelPath, string? ModelId);
    private sealed record DownloadModelRequest(string ModelId);
    private sealed record InstallRuntimeRequest(string? Backend);
    private sealed record ChatMessageDto(string Role, string Content);
    private sealed record ChatRequest(IReadOnlyList<ChatMessageDto> Messages, double? Temperature);
    private sealed record SecretPayload(string Value);
    private sealed record UiTelemetryItemDto(string? EventType, string? Target, double RenderDurationMs, int DomNodeCount, string? Meta);
    private sealed record UiTelemetryBatchDto(IReadOnlyList<UiTelemetryItemDto> Events);
}
