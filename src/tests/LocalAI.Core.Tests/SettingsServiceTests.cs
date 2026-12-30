using LocalAI.Core.Models;
using LocalAI.Core.Services;
using Xunit;

namespace LocalAI.Core.Tests;

public sealed class SettingsServiceTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "LocalAI_Tests_" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Defaults_AreStrictOfflineFirst_AndRoundTripPersists()
    {
        var dataDir = Path.Combine(_tempRoot, "data");
        var modelsDir = Path.Combine(_tempRoot, "models");

        var service = new SettingsService(dataDir, modelsDir, "0.3.0");
        var initial = service.Get();

        Assert.False(initial.OnlineModeEnabled);
        Assert.False(initial.SetupCompleted);
        Assert.Equal("basic", initial.UiMode);
        Assert.Equal("ask", initial.CloseBehavior);
        Assert.True(initial.AutoYieldEnabled);
        Assert.Equal(modelsDir, initial.ModelsDirectory);

        service.Update(s =>
        {
            s.UiMode = "advanced";
            s.OnlineModeEnabled = true;
            s.CloseBehavior = "tray";
            s.SetupCompleted = true;
        });

        var reloaded = new SettingsService(dataDir, modelsDir, "0.3.0").Get();
        Assert.Equal("advanced", reloaded.UiMode);
        Assert.True(reloaded.OnlineModeEnabled);
        Assert.Equal("tray", reloaded.CloseBehavior);
        Assert.True(reloaded.SetupCompleted);
    }

    [Fact]
    public void LoadOrCreate_StampsNewAppVersion_AndDescribeChangesDetectsDiffs()
    {
        var dataDir = Path.Combine(_tempRoot, "data2");
        var modelsDir = Path.Combine(_tempRoot, "models2");

        _ = new SettingsService(dataDir, modelsDir, "0.1.0");
        var upgraded = new SettingsService(dataDir, modelsDir, "0.3.0");
        Assert.Equal("0.3.0", upgraded.Get().Version);

        var next = new AppSettings
        {
            Version = "0.1.0",
            UiMode = "advanced",
            ModelsDirectory = modelsDir
        };
        upgraded.Replace(next, out var changes);
        Assert.Single(changes);
        Assert.Contains("UiMode", changes[0]);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
