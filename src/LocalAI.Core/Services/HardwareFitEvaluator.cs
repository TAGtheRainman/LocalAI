using LocalAI.Core.Models;

namespace LocalAI.Core.Services;

public static class HardwareFitEvaluator
{
    private const long Mb = 1024L * 1024;
    private const long Gb = 1024L * 1024 * 1024;

    public static HardwareFitAssessment Evaluate(CatalogModel model, HardwareInfo hardware, int contextLength = 4096)
    {
        var rawCtxOverhead = Math.Max((long)(model.SizeBytes * 0.15), contextLength * 128L * 1024);
        var contextOverhead = Math.Clamp(rawCtxOverhead, 256 * Mb, Math.Max(512 * Mb, model.SizeBytes / 2));
        var totalNeeded = model.SizeBytes + contextOverhead;

        var maxVram = hardware.Gpus.Count > 0 ? hardware.Gpus.Max(g => g.VramBytes) : 0;
        var totalRam = hardware.TotalRamBytes;

        if (maxVram > 0 && maxVram >= Math.Max(model.MinVramBytes, totalNeeded))
        {
            return new HardwareFitAssessment(
                HardwareFitLevel.FitsInVram,
                "Fits in VRAM (Fast)",
                $"Model + KV headroom (~{FormatGb(totalNeeded)}) fits within {FormatGb(maxVram)} VRAM.",
                EstimatedVramBytes: totalNeeded,
                EstimatedRamBytes: 512 * Mb,
                ContextOverheadBytes: contextOverhead,
                DiskBytes: model.SizeBytes);
        }

        if (maxVram > 0 && maxVram >= 2 * Gb && totalRam >= Math.Max(model.MinRamBytes, totalNeeded))
        {
            var estVram = (long)(maxVram * 0.85);
            var estRam = Math.Max(512 * Mb, totalNeeded - estVram);
            return new HardwareFitAssessment(
                HardwareFitLevel.CpuGpuSplit,
                "CPU + GPU Split",
                $"Offloads partial layers to {FormatGb(maxVram)} VRAM and spills remainder to {FormatGb(totalRam)} RAM.",
                EstimatedVramBytes: estVram,
                EstimatedRamBytes: estRam,
                ContextOverheadBytes: contextOverhead,
                DiskBytes: model.SizeBytes);
        }

        if (totalRam >= Math.Max(model.MinRamBytes, totalNeeded))
        {
            return new HardwareFitAssessment(
                HardwareFitLevel.CpuOnly,
                "CPU Only (Slower)",
                $"Runs in system RAM ({FormatGb(totalRam)} total); GPU VRAM is insufficient for offload.",
                EstimatedVramBytes: 0,
                EstimatedRamBytes: totalNeeded,
                ContextOverheadBytes: contextOverhead,
                DiskBytes: model.SizeBytes);
        }

        return new HardwareFitAssessment(
            HardwareFitLevel.TooHeavy,
            "Too Heavy",
            $"Requires ~{FormatGb(totalNeeded)} memory; exceeds detected RAM ({FormatGb(totalRam)}) and VRAM ({FormatGb(maxVram)}).",
            EstimatedVramBytes: 0,
            EstimatedRamBytes: totalNeeded,
            ContextOverheadBytes: contextOverhead,
            DiskBytes: model.SizeBytes);
    }

    private static string FormatGb(long bytes) => $"{bytes / (1024.0 * 1024.0 * 1024.0):F1} GB";
}
