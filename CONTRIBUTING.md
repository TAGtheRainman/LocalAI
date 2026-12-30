# Contributing to LocalAI

Thank you for helping improve **LocalAI**!

## Development Setup
1. Clone the repository and ensure **.NET 10 SDK** and **Node.js 20+** are installed.
2. Restore UI packages once:
   ```powershell
   npm install --prefix src\LocalAI.App\ui
   ```
3. Run the unit test suite:
   ```powershell
   dotnet test src\tests\LocalAI.Core.Tests\LocalAI.Core.Tests.csproj
   ```
4. Build and package (`kit/` and `portable/`):
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\build.ps1
   ```

## Engineering Guidelines
- **Preserve Offline-First Defaults:** Never introduce outbound network calls when `OnlineModeEnabled` is `false`.
- **Keep Platform Code Isolated:** Put Windows-specific APIs in `src/LocalAI.App/Platform/` behind portable interfaces in `src/LocalAI.Core/Abstractions/`.
- **Never Fake Success or Swallow I/O Errors:** Avoid empty `catch {}` blocks on file I/O, process lifecycle, downloads, or hardware probes. Return explicit states and log diagnostics via `LogRingBuffer`.
- **Tests Required:** Every bug fix or new `LocalAI.Core` behavior should include xUnit regression coverage in `src/tests/LocalAI.Core.Tests/`.
- **Keep the UI Lightweight:** Avoid heavy external JS frameworks, `backdrop-blur` glassmorphism, or idle CSS animations; reuse primitives in `src/LocalAI.App/ui/components.js`.
- **Never Commit Binaries or Local Data:** Do not commit `.gguf` models, compiled `kit/`/`portable/` outputs, `node_modules/`, `settings.json`, `secrets.dat`, or `.jsonl` logs.

## Pull Request Checklist
- [ ] `dotnet test src\tests\LocalAI.Core.Tests\LocalAI.Core.Tests.csproj` passes with 0 failures.
- [ ] `.\build.ps1` completes cleanly.
- [ ] `CHANGELOG.md` and `ARCHITECTURE.md` (if structure/API changed) are updated.
