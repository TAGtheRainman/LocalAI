using LocalAI.Core.Models;
using LocalAI.Core.Services;
using Xunit;

namespace LocalAI.Core.Tests;

public sealed class HardwareFitEvaluatorTests
{
    private const long Gb = 1024L * 1024 * 1024;

    private static CatalogModel SampleModel(long sizeGb, long minVramGb, long minRamGb) =>
        new(
            Id: "test-model",
            Name: "Test Model",
            Purposes: ["General"],
            Quantization: "Q4_K_M",
            SizeBytes: sizeGb * Gb,
            MinVramBytes: minVramGb * Gb,
            MinRamBytes: minRamGb * Gb,
            HuggingFaceRepo: "org/repo",
            FileName: "test.gguf",
            Description: "Test");

    [Fact]
    public void Evaluate_ReturnsFitsInVram_WhenGpuVramCoversModelAndHeadroom()
    {
        var hw = new HardwareInfo("Test CPU", 16, 32 * Gb, 20 * Gb,
            [new GpuInfo("RTX 4070", "NVIDIA", 12 * Gb, "560.0")], 200 * Gb, "cuda");
        var model = SampleModel(sizeGb: 5, minVramGb: 6, minRamGb: 12);

        var result = HardwareFitEvaluator.Evaluate(model, hw);

        Assert.Equal(HardwareFitLevel.FitsInVram, result.Level);
        Assert.Equal(5 * Gb, result.DiskBytes);
        Assert.True(result.EstimatedVramBytes > 5 * Gb);
        Assert.True(result.ContextOverheadBytes > 0);
    }

    [Fact]
    public void Evaluate_ReturnsCpuGpuSplit_WhenVramIsPartialButRamIsSufficient()
    {
        var hw = new HardwareInfo("Test CPU", 16, 32 * Gb, 24 * Gb,
            [new GpuInfo("RTX 3050", "NVIDIA", 4 * Gb, "560.0")], 200 * Gb, "cuda");
        var model = SampleModel(sizeGb: 9, minVramGb: 12, minRamGb: 16);

        var result = HardwareFitEvaluator.Evaluate(model, hw);

        Assert.Equal(HardwareFitLevel.CpuGpuSplit, result.Level);
        Assert.True(result.EstimatedVramBytes > 0);
        Assert.True(result.EstimatedRamBytes > 0);
    }

    [Fact]
    public void Evaluate_ReturnsCpuOnly_WhenNoGpuVramButRamIsSufficient()
    {
        var hw = new HardwareInfo("Test CPU", 8, 16 * Gb, 12 * Gb, [], 100 * Gb, "cpu");
        var model = SampleModel(sizeGb: 4, minVramGb: 6, minRamGb: 8);

        var result = HardwareFitEvaluator.Evaluate(model, hw);

        Assert.Equal(HardwareFitLevel.CpuOnly, result.Level);
        Assert.Equal(0, result.EstimatedVramBytes);
        Assert.True(result.EstimatedRamBytes > 4 * Gb);
    }

    [Fact]
    public void Evaluate_ReturnsTooHeavy_WhenBothVramAndRamAreInsufficient()
    {
        var hw = new HardwareInfo("Test CPU", 4, 8 * Gb, 4 * Gb, [], 100 * Gb, "cpu");
        var model = SampleModel(sizeGb: 9, minVramGb: 12, minRamGb: 16);

        var result = HardwareFitEvaluator.Evaluate(model, hw);

        Assert.Equal(HardwareFitLevel.TooHeavy, result.Level);
    }
}
