using System.Text.Json;
using LocalAI.Core.Models;

namespace LocalAI.Core.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _settingsPath;
    private readonly string _defaultModelsDir;
    private readonly Lock _lock = new();
    private AppSettings _current;

    public SettingsService(string dataDirectory, string defaultModelsDirectory, string appVersion = "0.4.1")
    {
        Directory.CreateDirectory(dataDirectory);
        Directory.CreateDirectory(defaultModelsDirectory);
        _settingsPath = Path.Combine(dataDirectory, "settings.json");
        _defaultModelsDir = defaultModelsDirectory;
        _current = LoadOrCreate(appVersion);
    }

    public AppSettings Get()
    {
        lock (_lock)
        {
            return _current;
        }
    }

    public AppSettings Update(Action<AppSettings> mutate)
    {
        lock (_lock)
        {
            mutate(_current);
            if (string.IsNullOrWhiteSpace(_current.ModelsDirectory))
            {
                _current.ModelsDirectory = _defaultModelsDir;
            }
            SaveInternal(_current);
            return _current;
        }
    }

    public AppSettings Replace(AppSettings next) => Replace(next, out _);

    public AppSettings Replace(AppSettings next, out IReadOnlyList<string> changes)
    {
        lock (_lock)
        {
            if (string.IsNullOrWhiteSpace(next.ModelsDirectory))
            {
                next.ModelsDirectory = _defaultModelsDir;
            }
            next.Version = _current.Version;
            changes = DescribeChanges(_current, next);
            _current = next;
            if (changes.Count > 0)
            {
                SaveInternal(_current);
            }
            return _current;
        }
    }

    public static IReadOnlyList<string> DescribeChanges(AppSettings prev, AppSettings next)
    {
        var list = new List<string>();
        if (!string.Equals(prev.UiMode, next.UiMode, StringComparison.Ordinal))
            list.Add($"UiMode: {prev.UiMode} -> {next.UiMode}");
        if (prev.OnlineModeEnabled != next.OnlineModeEnabled)
            list.Add($"OnlineMode: {prev.OnlineModeEnabled} -> {next.OnlineModeEnabled}");
        if (!string.Equals(prev.CloseBehavior, next.CloseBehavior, StringComparison.Ordinal))
            list.Add($"CloseBehavior: {prev.CloseBehavior} -> {next.CloseBehavior}");
        if (prev.AutoYieldEnabled != next.AutoYieldEnabled)
            list.Add($"AutoYield: {prev.AutoYieldEnabled} -> {next.AutoYieldEnabled}");
        if (prev.ContextLength != next.ContextLength)
            list.Add($"ContextLength: {prev.ContextLength} -> {next.ContextLength}");
        if (prev.GpuLayers != next.GpuLayers)
            list.Add($"GpuLayers: {prev.GpuLayers} -> {next.GpuLayers}");
        if (prev.Threads != next.Threads)
            list.Add($"Threads: {prev.Threads} -> {next.Threads}");
        if (!string.Equals(prev.ActivePurpose, next.ActivePurpose, StringComparison.Ordinal))
            list.Add($"Purpose: {prev.ActivePurpose} -> {next.ActivePurpose}");
        if (!string.Equals(prev.ModelsDirectory, next.ModelsDirectory, StringComparison.Ordinal))
            list.Add($"ModelsDirectory: {prev.ModelsDirectory} -> {next.ModelsDirectory}");
        if (prev.SetupCompleted != next.SetupCompleted)
            list.Add($"SetupCompleted: {prev.SetupCompleted} -> {next.SetupCompleted}");
        if (prev.EnableUiTelemetry != next.EnableUiTelemetry)
            list.Add($"EnableUiTelemetry: {prev.EnableUiTelemetry} -> {next.EnableUiTelemetry}");
        return list;
    }

    private AppSettings LoadOrCreate(string appVersion)
    {
        if (File.Exists(_settingsPath))
        {
            try
            {
                var json = File.ReadAllText(_settingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    var needsSave = false;
                    if (string.IsNullOrWhiteSpace(loaded.ModelsDirectory))
                    {
                        loaded.ModelsDirectory = _defaultModelsDir;
                        needsSave = true;
                    }
                    if (!string.Equals(loaded.Version, appVersion, StringComparison.Ordinal))
                    {
                        loaded.Version = appVersion;
                        needsSave = true;
                    }
                    if (needsSave)
                    {
                        SaveInternal(loaded);
                    }
                    return loaded;
                }
            }
            catch
            {
                // Fall back to defaults if settings file is corrupted.
            }
        }

        var defaults = new AppSettings
        {
            Version = appVersion,
            ModelsDirectory = _defaultModelsDir
        };
        SaveInternal(defaults);
        return defaults;
    }

    private void SaveInternal(AppSettings settings)
    {
        var tempPath = _settingsPath + ".tmp";
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, _settingsPath, overwrite: true);
    }
}
