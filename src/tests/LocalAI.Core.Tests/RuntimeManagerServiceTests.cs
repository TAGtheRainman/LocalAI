using LocalAI.Core.Models;
using LocalAI.Core.Services;
using Xunit;

namespace LocalAI.Core.Tests;

public sealed class RuntimeManagerServiceTests : IDisposable
{
    private const long Gb = 1024L * 1024 * 1024;
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "LocalAI_RuntimeTests_" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void GetSetupReadiness_MarksMissingOnFreshSetup_AndDetectsCudaUpgradeOpportunity()
    {
        var toolsDir = Path.Combine(_tempRoot, "tools");
        var modelsDir = Path.Combine(_tempRoot, "models");
        Directory.CreateDirectory(toolsDir);
        Directory.CreateDirectory(modelsDir);

        var logs = new LogRingBuffer();
        var supervisor = new LlamaServerSupervisor(toolsDir, logs);
        var runtimeMgr = new RuntimeManagerService(toolsDir, logs);
        var catalog = new CuratedCatalogService();

        var hw = new HardwareInfo("Ryzen 7", 16, 64 * Gb, 40 * Gb,
            [new GpuInfo("RTX 4090", "NVIDIA", 24 * Gb, "560.0")], 500 * Gb, "cuda");
        var settings = new AppSettings { ModelsDirectory = modelsDir, SetupCompleted = false };

        // Fresh setup: no llama-server.exe, no models
        var fresh = runtimeMgr.GetSetupReadiness(hw, catalog.GetEvaluated(hw, modelsDir), settings, supervisor);
        Assert.False(fresh.IsFullyReady);
        Assert.Contains(fresh.Steps, s => s.Id == "runtime" && s.Status == "Missing");
        Assert.Contains(fresh.Steps, s => s.Id == "model" && s.Status == "Missing");

        // Simulate installed Vulkan llama-server.exe + 1 model
        var llamaDir = Path.Combine(toolsDir, "llama-cpp");
        Directory.CreateDirectory(llamaDir);
        File.WriteAllBytes(Path.Combine(llamaDir, "llama-server.exe"), [1, 2, 3]);
        File.WriteAllText(Path.Combine(toolsDir, "manifest.json"),
            """{"name":"llama.cpp","version":"b13034","asset":"llama-b13034-bin-win-vulkan-x64.zip"}""");
        File.WriteAllBytes(Path.Combine(modelsDir, "custom.gguf"), [1, 2, 3]);
        settings.SetupCompleted = true;

        var ready = runtimeMgr.GetSetupReadiness(hw, catalog.GetEvaluated(hw, modelsDir), settings, supervisor);
        Assert.True(ready.IsFullyReady);
        Assert.True(ready.CanSwitchToCuda);
        Assert.Equal("vulkan", ready.CurrentBackend);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
