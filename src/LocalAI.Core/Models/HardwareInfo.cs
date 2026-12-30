namespace LocalAI.Core.Models;

public sealed record GpuInfo(
    string Name,
    string Vendor,
    long VramBytes,
    string DriverVersion
);

public sealed record HardwareInfo(
    string CpuName,
    int LogicalCores,
    long TotalRamBytes,
    long AvailableRamBytes,
    IReadOnlyList<GpuInfo> Gpus,
    long FreeDiskBytes,
    string RecommendedBackend
);
