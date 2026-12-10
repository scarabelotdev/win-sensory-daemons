# win-sensory-daemons

Four small C# / .NET 10 Windows tray daemons that log local desktop activity to `%LOCALAPPDATA%\WinSensoryDaemons\` in 6-hour JSON and Markdown blocks (plus Opus audio chunks). No cloud sync, no browser runtime.

## Projects (`WinSensoryDaemons.sln`)

| Project | Path | What it records | Output |
| :--- | :--- | :--- | :--- |
| `Seer` | `src/Seer` | Active window vs. open windows, AFK intervals, focus transitions | 6h JSON + Markdown |
| `Typer` | `src/Typer` | Typing cadence, session length, shortcut counts (`Ctrl+C`, `Alt+Tab`) | 6h JSON + Markdown |
| `Clipper` | `src/Clipper` | Clipboard text, URLs, snippets, optional image hashes | 6h JSON + Markdown |
| `Ears` | `src/Ears` | WASAPI loopback and optional microphone recording with silence gating | `.ogg` (Opus 64 kbps) |

Typical working set measured on Windows 10 x64 is ~12–18 MB per process.

## Build

Requires Windows 10/11 and [.NET 10 SDK](https://dotnet.microsoft.com/download). Prebuilt archives from GitHub Actions are attached under [Releases](https://github.com/scarabelotdev/win-sensory-daemons/releases).

```powershell
git clone https://github.com/scarabelotdev/win-sensory-daemons.git
cd win-sensory-daemons

dotnet build WinSensoryDaemons.sln -c Release
.\build.ps1   # publish folders into dist/
```

## Storage, Privacy & IPC

- Logs rotate into four fixed daily blocks (`00-06`, `06-12`, `12-18`, `18-24`) under `%LOCALAPPDATA%\WinSensoryDaemons\<Daemon>\`, alongside a generated `config.json`.
- `Seer`, `Typer`, and `Clipper` skip `1Password`, `Bitwarden`, `KeePass`, `KeePassXC`, `LastPass`, `Proton Pass`, `LockApp`, `CredentialUIBroker`, and `Incognito` / `InPrivate` windows by default.
- `Typer` (`BlockPasswordFields: true`, `ScrubSecrets: true`) and `Clipper` (`ScrubSecrets: true`) redact token/key patterns before writing to disk.
- External consumers (such as [`context-diet-mcp`](https://github.com/scarabelotdev/context-diet-mcp)) can force an immediate buffer flush via named Win32 events (e.g. `Local\Seer_24_7_FlushNow_Event`).

## Caveats

- Windows-only (depends on Win32 hooks and WASAPI).
- `Ears` cannot capture playback streams locked in exclusive-mode WASAPI by DAW software.

## License

MIT — see [LICENSE](LICENSE).
