# LocalAI

A lightweight, local-first, offline-by-default Windows AI workstation running inside its own native desktop shell (WPF + Edge WebView2 + in-process Kestrel API + `llama.cpp`), designed for Chat, Coding, and Research without external terminals or cloud dependencies.

## Features
- **Offline-First & Private by Default:** Zero outbound network calls unless **Online Mode** is explicitly enabled; API keys for optional `[Cloud · Paid]` adapters are encrypted locally with Windows DPAPI.
- **Hardware-Fit Engine & Auto-Detection:** Probes CPU, RAM, and 64-bit GPU VRAM (filtering virtual adapters) to recommend and allocate GGUF models cleanly.
- **Slim Top HUD & Collapsible Thought Stream:** Full-space conversation lane with `UI.ThoughtBlock`, inline error recovery chips, and a `Ctrl+K` Command Palette.
- **Real-Time Engine Visibility:** Streams `llama-server` stdout/stderr and structured steps to an Advanced **Logs** view, pop-out console window, and daily `.jsonl` logs.
- **Zero-Friction Packaging:** Outputs both a daily runnable `kit/` and a clean `portable/` distribution with `tools/` bundled.

## Project Layout
| Path | Purpose |
| :--- | :--- |
| `src/` | `.NET 10` source code (`LocalAI.Core`, `LocalAI.App`), UI (`Tailwind CSS`), and xUnit tests |
| `build.ps1` | Builds `kit/` and `portable/` packages, bundles declared tools, and creates lean archives |
| `tools.manifest.json` | Declares external runtime dependencies (`llama-cpp`) |
| `VERSION` | Single semantic version source of truth |
| `CHANGELOG.md` | Release history |

## Build & Run
```powershell
# Run unit tests
dotnet test src\tests\LocalAI.Core.Tests\LocalAI.Core.Tests.csproj

# Build Tailwind CSS + .NET publish into kit/ and portable/
powershell -ExecutionPolicy Bypass -File .\build.ps1

# Launch the app
.\kit\LocalAI.App.exe
```
