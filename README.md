# LocalAI

A lightweight, local-first, offline-by-default Windows AI workstation running inside its own native desktop shell (WPF + Edge WebView2 + in-process Kestrel API + `llama.cpp`), built for Chat, Coding, and Research without external browsers, terminals, or cloud dependencies.

## Features
- **Offline-First & Private by Default:** Zero outbound network calls unless **Online Mode** is explicitly enabled. Optional API keys for `[Cloud · Paid]` adapters are encrypted locally per-user with Windows DPAPI.
- **Hardware-Fit Engine & Auto-Detection:** Probes CPU, RAM, and 64-bit GPU VRAM (filtering virtual display adapters) to evaluate GGUF model fit (`FitsInVram`, `CpuGpuSplit`, `CpuOnly`, `TooHeavy`) and resource overhead before launch.
- **Slim Top HUD & Collapsible Thought Stream:** Full-space conversation lane with `UI.ThoughtBlock`, inline error recovery chips, smart streaming scroll, and a `Ctrl+K` Command Palette.
- **Real-Time Engine Visibility:** Streams `llama-server` stdout/stderr and structured steps to an Advanced **Logs** view, pop-out console window, and daily `.jsonl` logs (`DevVerbose` / `ProductionLean`).
- **Self-Contained Portable Packaging:** Outputs both a daily runnable `kit/` and a clean `portable/` distribution with `tools/` bundled.

## Prerequisites
- **OS:** Windows 10 / 11 (`win-x64`)
- **SDKs & Tooling:** [.NET 10 SDK](https://dotnet.microsoft.com/), [Node.js 20+](https://nodejs.org/) (for Tailwind CSS build), and Microsoft Edge WebView2 Runtime (pre-installed on Windows 11)

## Quick Start
```powershell
# 1. Run unit tests
dotnet test src\tests\LocalAI.Core.Tests\LocalAI.Core.Tests.csproj

# 2. Install UI dependencies (first time only)
npm install --prefix src\LocalAI.App\ui

# 3. Build Tailwind CSS + publish into kit/ and portable/
powershell -ExecutionPolicy Bypass -File .\build.ps1

# 4. Launch LocalAI
.\kit\LocalAI.App.exe
```

## Project Documentation & Layout
| Path | Purpose |
| :--- | :--- |
| [ARCHITECTURE.md](./ARCHITECTURE.md) | System layers, portability boundaries, codebase map, and local REST/SSE API |
| [CONTRIBUTING.md](./CONTRIBUTING.md) | Development workflow, coding standards, and pull request checklist |
| [SECURITY.md](./SECURITY.md) | Offline-first guarantees, DPAPI secret handling, and vulnerability reporting |
| [CODE_OF_CONDUCT.md](./CODE_OF_CONDUCT.md) | Community participation guidelines |
| [CHANGELOG.md](./CHANGELOG.md) | Release history |
| [LICENSE](./LICENSE) | MIT License |
| `src/` | `.NET 10` source code (`LocalAI.Core`, `LocalAI.App`), UI (`Tailwind CSS`), and xUnit tests |
| `build.ps1` | Builds `kit/` and `portable/` packages, bundles declared tools, and creates lean archives |
| `tools.manifest.json` | Declares external runtime dependencies (`llama-cpp`) |
| `VERSION` | Single semantic version source of truth (`0.4.1`) |
