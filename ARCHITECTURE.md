# LocalAI Architecture & Codebase Map (`v0.4.1`)

This document describes the public technical architecture, portability boundaries, and codebase structure of **LocalAI** (`v0.4.1`).

## 1. High-Level Layers

```text
+-----------------------------------------------------------------------+
|  LocalAI.App (net10.0-windows, WPF + WinForms Tray + Edge WebView2)   |
|  - MainWindow.xaml / LogsWindow.xaml                                  |
|  - LocalApiHost (Kestrel 127.0.0.1:<port> serving ui/ + REST + SSE)   |
|  - Platform/ (WindowsHardwareProbe, WindowsResourceMonitor, DPAPI,    |
|               ProcessFootprintSampler)                                |
+-----------------------------------+-----------------------------------+
                                    |
                                    v
+-----------------------------------------------------------------------+
|  LocalAI.Core (net10.0, portable)                                     |
|  - Abstractions: IHardwareProbe, IResourceMonitor, ISecretStore,      |
|                  IModelRegistry                                       |
|  - Services: SettingsService, HardwareFitEvaluator,                   |
|              CuratedCatalogService, ModelDownloadService,             |
|              RuntimeManagerService, LogRingBuffer,                    |
|              LlamaServerSupervisor, UiTelemetryLogger                 |
+-----------------------------------+-----------------------------------+
                                    |
                                    v
+-----------------------------------------------------------------------+
|  Managed Runtimes & External Engines                                  |
|  - tools/llama-cpp/llama-server.exe (isolated child process)          |
|  - Auto-detected external engines (e.g., Ollama)                      |
+-----------------------------------------------------------------------+
```

## 2. Portability & Self-Containment Boundaries
- **OS Isolation:** All Windows-specific probes (WMI `Win32_VideoController`, 64-bit Display Registry VRAM detection, `GlobalMemoryStatusEx`, DPAPI `ProtectedData`, and `ProcessFootprintSampler`) live in `src/LocalAI.App/Platform/` behind portable interfaces in `src/LocalAI.Core/Abstractions/`.
- **Decoupled UI:** The frontend (`src/LocalAI.App/ui/`) communicates exclusively over localhost HTTP/SSE (`127.0.0.1:<ephemeral-port>`), making it reusable for future Linux/macOS shells or LAN clients.
- **Portable Runtime Layout:** Compiled builds (`kit/` or `portable/`) keep `tools/`, `models/`, `data/`, `data/settings.json`, `data/secrets.dat`, `data/webview2/`, and `data/logs/` strictly self-contained inside the application directory.

## 3. Codebase Map

| Path | Target | Responsibility |
| :--- | :--- | :--- |
| `VERSION` | — | Single semantic version source of truth (`0.4.1`) |
| `build.ps1` | PowerShell | Compiles Tailwind CSS, runs `dotnet publish`, packages `kit/` & `portable/`, logs to `archive/build_logs/` |
| `tools.manifest.json` | JSON | Declares external runtime dependencies (`llama-cpp`) |
| `src/Directory.Build.props` | MSBuild | Propagates `VERSION` into `Version`, `AssemblyVersion`, `FileVersion`, and `InformationalVersion` |
| `src/LocalAI.sln` | Solution | Links `LocalAI.Core`, `LocalAI.App`, and `LocalAI.Core.Tests` |
| `src/LocalAI.Core/Models/` | `net10.0` | `HardwareInfo`, `AppSettings` (includes `LoggingMode`), `CatalogModel`, `EngineStatus`, `LogEntry`, `ResourceSnapshot` |
| `src/LocalAI.Core/Abstractions/` | `net10.0` | `IHardwareProbe`, `IResourceMonitor`, `ISecretStore`, `IModelRegistry` |
| `src/LocalAI.Core/Services/` | `net10.0` | `SettingsService`, `HardwareFitEvaluator`, `CuratedCatalogService`, `ModelDownloadService`, `RuntimeManagerService`, `LogRingBuffer`, `LlamaServerSupervisor`, `UiTelemetryLogger` |
| `src/LocalAI.App/` | `net10.0-windows` | `App.xaml.cs`, `MainWindow.xaml.cs`, `LogsWindow.xaml.cs`, `Platform/`, `Server/LocalApiHost.cs` |
| `src/LocalAI.App/ui/` | Vanilla JS + Tailwind | `index.html`, `components.js` (shared primitives), `telemetry.js`, `app.js`, `styles/` |
| `src/tests/LocalAI.Core.Tests/` | `net10.0` (xUnit) | Unit test suite (hardware fit, settings, logging, runtime setup, catalog, telemetry) |

## 4. Local API Surface (`LocalApiHost`, Loopback Only)
- `GET /api/health` — app health and version.
- `GET /api/hardware` — detected CPU, RAM, 64-bit GPU VRAM, free disk, and recommended backend (`cuda | vulkan | cpu`).
- `GET /api/models/catalog?purpose=...` — curated catalog + local `.gguf` scan evaluated for hardware fit.
- `POST /api/models/download`, `GET /api/models/downloads`, `POST /api/models/downloads/{id}/cancel` — GGUF download lifecycle.
- `GET /api/settings`, `PUT /api/settings` — atomic persistence of `AppSettings`.
- `GET /api/engine/status`, `POST /api/engine/start`, `POST /api/engine/stop` — `llama-server` process control.
- `POST /api/chat` — SSE streaming chat completion proxy to local `llama-server`.
- `GET /api/engine/logs`, `GET /api/engine/logs/stream`, `GET /api/logs/files` — historical, real-time SSE, and `.jsonl` log access.
- `GET /api/resources` — live RAM and process working-set snapshot.
- `GET /api/tools`, `GET /api/setup/status`, `POST /api/tools/install`, `GET /api/tools/install/status` — runtime manifest & installer endpoints.
- `GET /api/secrets/keys`, `PUT /api/secrets/{key}`, `DELETE /api/secrets/{key}` — Windows DPAPI secret management.
- `POST /api/telemetry/ui`, `GET /api/telemetry/summary` — toggleable UI & process footprint telemetry (`EnableUiTelemetry`).

## 5. Offline-First & Diagnostics Guarantees
- `AppSettings.OnlineModeEnabled` defaults to `false` (no outbound network calls unless explicitly enabled by the user).
- `AppSettings.LoggingMode` supports `DevVerbose` (development diagnostics) and `ProductionLean` (lean runtime logs), writing daily `.jsonl` logs inside `data/logs/`.
