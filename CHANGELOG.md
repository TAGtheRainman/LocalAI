# Changelog

All notable changes to **LocalAI** are documented in this file.  
Versioning follows [Semantic Versioning](https://semver.org/) driven by `VERSION`.

## [Unreleased]
### Added
- Added open-source documentation suite at repository root: `LICENSE` (MIT), `ARCHITECTURE.md` (with codebase map and API surface), `CONTRIBUTING.md`, `SECURITY.md`, `CODE_OF_CONDUCT.md`, and expanded `README.md`.

### Changed
- Aligned repository to the Antigravity Workspace standard (`src/`, `kit/`, `portable/`, `releases/`, `datatoanalyse/`, `command-history/`, `archive/`).
- Added root `build.ps1` (with `portable/` packaging, build logs in `archive/build_logs/`, and lean `-ArchiveVersion` time-capsule snapshots), `tools.manifest.json`, `PROJECT.md`, `README.md`, `.gitignore`, and phased `LoggingMode` (`DevVerbose` / `ProductionLean`) in `AppSettings`.
- Standardized `docs/` to active-version uppercase files (`ARCHITECTURE.md`, `CODEMAP.md`, `DESIGN.md`, `DECISIONS.md`, `FEEDBACK.md`, `LEARNINGS.md`) and moved `v0.5.0–v0.7.0` proposals into `archive/v0.5.0_research/`.

## [0.4.1] - 2026-12-11
### Fixed
- **Engine Start Race & Loading Feedback:** `LlamaServerSupervisor.StartAsync` now guards against duplicate start requests while `EngineState.Starting` is already in progress for the same model instead of killing the in-flight `llama-server` process mid-load.
- **Always-Visible HUD Ticker & Disabled `Starting...` Button:** Made the center HUD activity ticker visible at all window widths and disabled the `Start` button (`Starting...`) while loading the model into VRAM.
- **Scoped WebView2 Telemetry:** `ProcessFootprintSampler` now filters `msedgewebview2` processes by `localAI` command line so `ui-perf-*.jsonl` reports only LocalAI's own WebView2 CPU/RAM footprint.

## [0.4.0] - 2026-12-11
### Added
- **Slim Top HUD + Full-Space Conversation UI:** Replaced the permanent left sidebar with a compact `h-12` Top HUD (active model/VRAM chip, Start/Stop button, live activity ticker with inline chat **Stop** abort, `Ctrl+K` palette pill, Setup/Settings/Logs drawer buttons, Offline/Online, Basic/Adv).
- **Collapsible Thought Process (`UI.ThoughtBlock`) & Error Recovery (`UI.ActionChips`):** Every assistant reply shows a collapsible `Thought for Xs · N steps` block (with `<think>...</think>` tag support) that auto-expands on errors and presents one-click recovery pills.
- **Standardized Reusable UI Library (`ui/components.js`):** Shared `UI.StatusPill`, `UI.StepRow`, `UI.ThoughtBlock`, `UI.ActionChips`, and `UI.InfoCard` primitives across Chat and on-demand Slide-Over Drawers (`Models`, `Setup`, `Logs`, `Settings`), built with zero `backdrop-blur` or idle animations.
- **`Ctrl+K` Command Palette:** Raycast/Linear-style keyboard palette for instant switching across drawers, modes, and actions.
- **Removable UI & Process Footprint Telemetry:** Added `UiTelemetryLogger`, `ProcessFootprintSampler`, `ui/telemetry.js`, `POST /api/telemetry/ui`, `GET /api/telemetry/summary`, and `EnableUiTelemetry` setting logging UI transitions, render timings, DOM node counts, and `LocalAI.App` + `msedgewebview2` + `llama-server` CPU/RAM samples to `kit/data/logs/ui-perf-*.jsonl`.
- Unit test suite (`LocalAI.Core.Tests`): 12/12 tests passing.

## [0.3.0] - 2026-12-08
### Added
- **Setup & Component Readiness Flow (`RuntimeManagerService`):** 4-step readiness view (**Hardware**, **Runtime**, **Model**, **Preferences**) that auto-detects installed components, shows what is active, and offers one-click **Switch to CUDA Runtime** (or Vulkan/CPU install/update) via `/api/setup/status`, `/api/tools/install`, and `/api/tools/install/status`.
- **Persistent Cross-Tab Downloads Bar (`#global-downloads-bar`):** Remains visible across all tabs and purpose switches during model downloads or runtime installs, with progress, speed (`MB/s`), and cancellation.
- **Smart Chat Streaming Scroll:** Scrolls once to the start of the assistant reply so the user can read and scroll freely while tokens populate below, paired with a floating **`↓ Jump to latest`** button.
- Unit test suite (`LocalAI.Core.Tests`): 10/10 tests passing.

### Fixed
- `SettingsService` now stamps the current app `Version` onto existing `settings.json` on startup and logs only changed fields via `DescribeChanges`.
- Resolved `CA2024` async stream-reader warning in `LocalApiHost` `/api/chat`.

## [0.2.0] - 2026-12-08
### Added
- Comprehensive structured logging: `LogEntry` (`Level`, `Category`, `Details`), persistent daily `.jsonl` logs in `data/logs/`, `GET /api/logs/files`, and **Open Logs Folder** button.
- Color-coded & component-filtered log viewer (**All**, **Important Steps**, **Server**, **Commands & Results**, **Errors & Warnings**) in both the **Engine & Logs** tab and the **Pop Out Window**, plus an **Advanced**-mode **Live Console** quick button in the header.
- Workspace **Resource Allocation Card** showing Disk Size, Est. VRAM, Est. RAM, and KV/Context overhead for the selected model.
- In-app GGUF model downloader (`ModelDownloadService`, `POST /api/models/download`, `GET /api/models/downloads`, `POST /api/models/downloads/{id}/cancel`) with live progress bars and one-click **Go Online & Download** banner (replacing `alert()`).
- Custom `.gguf` auto-detection in `models/` and live streaming chat (`POST /api/chat` -> `llama-server` `/v1/chat/completions`) with `/health` startup polling.
- Unit test suite (`LocalAI.Core.Tests`): 8/8 tests passing.

### Fixed
- `WindowsHardwareProbe` now filters out virtual display adapters (Parsec, Microsoft Basic, RDP, etc.) and reads true 64-bit VRAM from the Windows Display Driver Registry (`HardwareInformation.qwMemorySize`).

## [0.1.0] - 2026-12-07
### Added
- Initial project scaffold (`LocalAI.Core`, `LocalAI.App`, `LocalAI.Core.Tests`) with `VERSION` (`0.1.0`) and `Directory.Build.props` version propagation.
- `LocalAI.Core` domain models, portable abstractions (`IHardwareProbe`, `IResourceMonitor`, `ISecretStore`, `IModelRegistry`), `SettingsService` (strict offline-first default), `HardwareFitEvaluator`, `CuratedCatalogService`, `LogRingBuffer`, and `LlamaServerSupervisor` (with external Ollama detection).
- `LocalAI.App` Windows shell: WPF + WinForms `NotifyIcon` tray + Edge `WebView2` (`1.0.2903.40`) + in-process Kestrel `LocalApiHost` + Windows DPAPI `DpapiSecretStore` + `WindowsHardwareProbe`.
- Tailwind CSS `3.4.17` UI with **Basic / Advanced** mode toggle, **Offline (Air-Gapped) / Online** toggle, Workspace purpose selector, Hardware-Fit Models view, real-time SSE **Engine & Logs** tab + **Pop Out Window** (`LogsWindow`), and Settings.
- Downloaded starter `llama.cpp` `b13034` (`llama-b13034-bin-win-vulkan-x64.zip`), later upgraded in-app to `b13056` CUDA.
- Unit test suite (`LocalAI.Core.Tests`): 6/6 tests passing.
