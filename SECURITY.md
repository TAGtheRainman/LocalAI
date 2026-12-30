# Security Policy

## Supported Versions

| Version | Supported |
| :--- | :--- |
| `0.4.x` | Yes |
| `< 0.4.0` | No |

## Security Architecture
- **Strict Offline-First Default:** `AppSettings.OnlineModeEnabled` defaults to `false`. No telemetry, model downloads, or external API requests leave the machine unless explicitly enabled by the user.
- **Loopback-Only Local API:** `LocalApiHost` binds strictly to `127.0.0.1` on an ephemeral local port.
- **Encrypted Secret Storage:** Optional cloud API keys are encrypted per-user using Windows DPAPI (`DataProtectionScope.CurrentUser`) in `data/secrets.dat` and are never written to `settings.json` or logs.
- **Process Isolation:** Local LLM inference runs inside an isolated `llama-server.exe` child process rather than in-process native memory.

## Reporting a Vulnerability
Please **do not** open a public GitHub issue for security vulnerabilities.  
Instead, report the issue privately through **GitHub Security Advisories** on the repository (`Security → Advisories → Report a vulnerability`) with steps to reproduce and affected version details.
