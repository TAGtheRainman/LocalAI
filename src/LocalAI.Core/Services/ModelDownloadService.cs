using System.Collections.Concurrent;
using System.Diagnostics;
using LocalAI.Core.Models;

namespace LocalAI.Core.Services;

public enum DownloadState
{
    Queued,
    Downloading,
    Completed,
    Failed,
    Cancelled
}

public sealed record DownloadProgress(
    string ModelId,
    string FileName,
    DownloadState State,
    long BytesDownloaded,
    long TotalBytes,
    double Percent,
    double SpeedBytesPerSec,
    string? Error
);

public sealed class ModelDownloadService
{
    private readonly LogRingBuffer _logs;
    private readonly HttpClient _http;
    private readonly ConcurrentDictionary<string, DownloadProgress> _progress = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _tokens = new(StringComparer.OrdinalIgnoreCase);

    public ModelDownloadService(LogRingBuffer logs, HttpClient? httpClient = null)
    {
        _logs = logs;
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromHours(4) };
        if (_http.DefaultRequestHeaders.UserAgent.Count == 0)
        {
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("LocalAI/0.2.0");
        }
    }

    public IReadOnlyDictionary<string, DownloadProgress> GetAllProgress()
        => new Dictionary<string, DownloadProgress>(_progress, StringComparer.OrdinalIgnoreCase);

    public bool CancelDownload(string modelId)
    {
        if (_tokens.TryGetValue(modelId, out var cts))
        {
            cts.Cancel();
            _logs.Warn("downloader", $"Cancelled download for '{modelId}'.", "download");
            return true;
        }
        return false;
    }

    public DownloadProgress StartDownload(CatalogModel model, string modelsDirectory, AppSettings settings)
    {
        if (!settings.OnlineModeEnabled)
        {
            throw new InvalidOperationException("Online Mode is disabled. Enable Online Mode before downloading models.");
        }

        if (_tokens.TryGetValue(model.Id, out var existing) && !existing.IsCancellationRequested)
        {
            return _progress[model.Id];
        }

        Directory.CreateDirectory(modelsDirectory);
        var cts = new CancellationTokenSource();
        _tokens[model.Id] = cts;

        var initial = new DownloadProgress(model.Id, model.FileName, DownloadState.Queued, 0, model.SizeBytes, 0, 0, null);
        _progress[model.Id] = initial;

        _ = Task.Run(() => DownloadWorkerAsync(model, modelsDirectory, cts.Token));
        return initial;
    }

    private async Task DownloadWorkerAsync(CatalogModel model, string modelsDirectory, CancellationToken ct)
    {
        var url = $"https://huggingface.co/{model.HuggingFaceRepo}/resolve/main/{model.FileName}";
        var targetPath = Path.Combine(modelsDirectory, model.FileName);
        var partPath = targetPath + ".part";

        _logs.Step("downloader", $"Downloading {model.Name} ({model.FileName})", $"Source: {url}");
        _logs.Command("downloader", $"GET {url}", $"Target: {targetPath}");

        try
        {
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength ?? model.SizeBytes;
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            await using (var file = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                long downloaded = 0;
                var sw = Stopwatch.StartNew();
                var lastReportMs = 0L;
                var lastMilestone = 0;

                while (true)
                {
                    var read = await stream.ReadAsync(buffer, ct);
                    if (read == 0) break;

                    await file.WriteAsync(buffer.AsMemory(0, read), ct);
                    downloaded += read;

                    var elapsedMs = sw.ElapsedMilliseconds;
                    if (elapsedMs - lastReportMs >= 250 || downloaded == totalBytes)
                    {
                        var pct = totalBytes > 0 ? Math.Round(downloaded * 100.0 / totalBytes, 1) : 0;
                        var speed = sw.Elapsed.TotalSeconds > 0.1 ? downloaded / sw.Elapsed.TotalSeconds : 0;
                        _progress[model.Id] = new DownloadProgress(
                            model.Id, model.FileName, DownloadState.Downloading,
                            downloaded, totalBytes, pct, speed, null);
                        lastReportMs = elapsedMs;

                        var milestone = (int)(pct / 25) * 25;
                        if (milestone >= 25 && milestone > lastMilestone && milestone < 100)
                        {
                            lastMilestone = milestone;
                            _logs.Info("downloader", $"{model.Name}: {milestone}% downloaded", "download");
                        }
                    }
                }
            }

            File.Move(partPath, targetPath, overwrite: true);
            _progress[model.Id] = new DownloadProgress(
                model.Id, model.FileName, DownloadState.Completed,
                totalBytes, totalBytes, 100.0, 0, null);
            _logs.Step("downloader", $"Completed download: {model.Name}", targetPath);
        }
        catch (OperationCanceledException)
        {
            CleanupPart(partPath);
            _progress[model.Id] = new DownloadProgress(
                model.Id, model.FileName, DownloadState.Cancelled,
                0, model.SizeBytes, 0, 0, "Cancelled by user.");
        }
        catch (Exception ex)
        {
            CleanupPart(partPath);
            _progress[model.Id] = new DownloadProgress(
                model.Id, model.FileName, DownloadState.Failed,
                0, model.SizeBytes, 0, 0, ex.Message);
            _logs.Error("downloader", $"Download failed for {model.Name}: {ex.Message}", "download", ex.ToString());
        }
        finally
        {
            _tokens.TryRemove(model.Id, out _);
        }
    }

    private static void CleanupPart(string partPath)
    {
        try
        {
            if (File.Exists(partPath)) File.Delete(partPath);
        }
        catch
        {
        }
    }
}
