namespace LocalAI.Core.Models;

public enum HardwareFitLevel
{
    FitsInVram,
    CpuGpuSplit,
    CpuOnly,
    TooHeavy
}

public sealed record HardwareFitAssessment(
    HardwareFitLevel Level,
    string Label,
    string Reason,
    long EstimatedVramBytes,
    long EstimatedRamBytes,
    long ContextOverheadBytes,
    long DiskBytes
);

public sealed record CatalogModel(
    string Id,
    string Name,
    IReadOnlyList<string> Purposes,
    string Quantization,
    long SizeBytes,
    long MinVramBytes,
    long MinRamBytes,
    string HuggingFaceRepo,
    string FileName,
    string Description
);

public sealed record EvaluatedCatalogModel(
    CatalogModel Model,
    HardwareFitAssessment Fit,
    bool IsInstalled,
    string? LocalPath
);
