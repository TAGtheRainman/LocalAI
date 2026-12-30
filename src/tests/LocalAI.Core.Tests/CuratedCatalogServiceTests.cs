using LocalAI.Core.Models;
using LocalAI.Core.Services;
using Xunit;

namespace LocalAI.Core.Tests;

public sealed class CuratedCatalogServiceTests : IDisposable
{
    private const long Gb = 1024L * 1024 * 1024;
    private readonly string _tempModels = Path.Combine(Path.GetTempPath(), "LocalAI_ModelsTests_" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void GetEvaluated_DetectsCustomGgufFilesInModelsDirectory()
    {
        Directory.CreateDirectory(_tempModels);
        var customPath = Path.Combine(_tempModels, "my-custom-model.gguf");
        File.WriteAllBytes(customPath, new byte[1024]);

        var hw = new HardwareInfo("Test CPU", 8, 32 * Gb, 20 * Gb, [], 100 * Gb, "cpu");
        var svc = new CuratedCatalogService();

        var list = svc.GetEvaluated(hw, _tempModels);

        var custom = Assert.Single(list, x => x.Model.Id == "local:my-custom-model.gguf");
        Assert.True(custom.IsInstalled);
        Assert.Equal(customPath, custom.LocalPath);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempModels))
        {
            Directory.Delete(_tempModels, recursive: true);
        }
    }
}
