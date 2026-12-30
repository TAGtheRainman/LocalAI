namespace LocalAI.Core.Models;

public sealed class AppSettings
{
    public string Version { get; set; } = "0.4.1";
    public bool SetupCompleted { get; set; } = false;
    public string LoggingMode { get; set; } = "DevVerbose"; // "DevVerbose" | "ProductionLean"
    public bool EnableUiTelemetry { get; set; } = true;
    public string UiMode { get; set; } = "basic"; // "basic" | "advanced"
    public bool OnlineModeEnabled { get; set; } = false; // Strict offline-first default
    public string CloseBehavior { get; set; } = "ask"; // "ask" | "tray" | "quit"
    public bool AutoYieldEnabled { get; set; } = true;
    public int AutoYieldRamThresholdPercent { get; set; } = 15;
    public int AutoYieldVramThresholdPercent { get; set; } = 70;
    public string ModelsDirectory { get; set; } = string.Empty;
    public int EnginePort { get; set; } = 0; // 0 = auto
    public int ContextLength { get; set; } = 4096;
    public int GpuLayers { get; set; } = -1; // -1 = auto/all
    public int Threads { get; set; } = 0; // 0 = auto
    public string? ActiveModelId { get; set; }
    public string ActivePurpose { get; set; } = "General"; // "General" | "Coding" | "Research"
}
