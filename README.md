<p align="right">
  <img src="./assets/flags/us.svg" width="16" align="absmiddle" alt="EN" /> <strong>EN</strong>
  &nbsp;·&nbsp;
  <a href="./README.pt-BR.md"><img src="./assets/flags/br.svg" width="16" align="absmiddle" alt="PT-BR" /> PT-BR</a>
  &nbsp;·&nbsp;
  <a href="./README.ja.md"><img src="./assets/flags/jp.svg" width="16" align="absmiddle" alt="日本語" /> 日本語</a>
  &nbsp;·&nbsp;
  <a href="./README.zh-CN.md"><img src="./assets/flags/cn.svg" width="16" align="absmiddle" alt="中文" /> 中文</a>
</p>

# win-sensory-daemons

**Local-first Windows personal telemetry suite in pure C# / .NET 10 (<20 MB RAM per daemon, zero Electron, zero cloud) — a lightweight open-source alternative to Windows Recall, Rewind AI, and ActivityWatch.**

Modern personal-context tools either demand gigabytes of RAM, upload screenshots to the cloud, or lock your own activity behind proprietary databases. **win-sensory-daemons** is a clean 4-project C#/.NET monorepo (`Seer`, `Typer`, `Clipper`, `Ears`) that runs silently in your Windows tray and writes crisp 6-hour JSON + Markdown digests (plus ultra-compact Opus audio chunks) straight to `%LOCALAPPDATA%\WinSensoryDaemons\`.

![win-sensory-daemons preview](assets/preview.png)

---

## Why Native C#/.NET Daemons?

On an 8 GB RAM workstation, running a Python + Electron tracker eats resources you need for compilers and games. Native Win32 hooks and WASAPI audio capture in .NET stay under **12–18 MB RAM per daemon**, respect password managers automatically, and pair natively with [`context-diet-mcp`](https://github.com/scarabelotdev/context-diet-mcp) for 15x–1,500x token-compressed AI recall.

| Metric | win-sensory-daemons | Windows Recall / Rewind AI | Electron Trackers |
| :--- | :--- | :--- | :--- |
| **RAM per Daemon** | **12 – 18 MB** native .NET | 500 MB – 2+ GB + NPU | 250 – 500 MB |
| **Data Ownership** | Plain **6h JSON + Markdown + `.ogg`** on disk | Proprietary DB / Cloud sync | SQLite / Cloud |
| **Password Safety** | Auto-ignores 1Password, Bitwarden, KeePass, Incognito | Limited app filters | Manual opt-out |
| **Instant IPC Flush** | Named Win32 Event (`FlushNow`) | Polling lag | Delayed write |
| **Build Quality** | `dotnet build -c Release` (**0 Warnings, 0 Errors**) | Closed source | Heavy JS runtime |

---

## Architecture

```mermaid
flowchart LR
    W["Windows Desktop\nWin32 · WASAPI"] --> S["Seer\nWindows & Deep Focus"]
    W --> T["Typer\nCadence & Shortcuts"]
    W --> C["Clipper\nSemantic Clipboard"]
    W --> E["Ears\nLoopback / Mic Ogg-Opus"]
    S & T & C & E --> D["%LOCALAPPDATA%/WinSensoryDaemons/\n6h Structured JSON · MD · OGG"]
    D --> M["context-diet-mcp / Local Review\n(Optional AI Agent Layer)"]
```

- **6-Hour Block Rotation:** Every day cleanly splits into `00-06`, `06-12`, `12-18`, and `18-24` JSON + Markdown logs so neither humans nor LLMs ever have to parse giant monolithic log files.
- **Zero-Latency IPC Flush:** External tools (or [`context-diet-mcp`](https://github.com/scarabelotdev/context-diet-mcp)) can signal `Local\Seer_24_7_FlushNow_Event` (and peers) to persist buffered memory to disk immediately.
- **Privacy by Default:** Built-in secret scrubbing (`ScrubSecrets: true`), password field blocking (`BlockPasswordFields: true`), and automatic password-manager / InPrivate exclusions.

---

## The Four Daemons

| Daemon | Project Path | What It Captures | Output | RAM |
| :--- | :--- | :--- | :--- | :--- |
| **Seer** | [`src/Seer`](src/Seer) | Active vs. open windows, deep-focus blocks, AFK periods & interruptions | 6h JSON + Markdown | ~14 MB |
| **Typer** | [`src/Typer`](src/Typer) | Typing sessions, cadence & keyboard shortcuts (`Ctrl+C`, `Alt+Tab`) | 6h JSON + Markdown | ~12 MB |
| **Clipper** | [`src/Clipper`](src/Clipper) | Semantic clipboard history (text, URLs, code snippets, optional images) | 6h JSON + Markdown | ~15 MB |
| **Ears** | [`src/Ears`](src/Ears) | WASAPI loopback & optional mic with zero-loss silence gating | Compact `.ogg` (Opus 64k) | ~18 MB |

---

## Quickstart (Build from Source)

### Prerequisites
- Windows 10 / 11 + [.NET 10 SDK](https://dotnet.microsoft.com/download)

```powershell
git clone https://github.com/scarabelotdev/win-sensory-daemons.git
cd win-sensory-daemons

# Build all 4 daemons in Release mode (0 warnings, 0 errors)
dotnet build WinSensoryDaemons.sln -c Release

# Or publish standalone folders to dist/
.\build.ps1
```

---

## Data Layout & Privacy Controls

Each daemon creates its own readable `config.json` on first run under `%LOCALAPPDATA%\WinSensoryDaemons\<Daemon>\`.
Out of the box, `Seer`, `Typer`, and `Clipper` skip `1Password`, `Bitwarden`, `KeePass`, `KeePassXC`, `LastPass`, `Proton Pass`, `LockApp`, `CredentialUIBroker`, and `Incognito`/`InPrivate` browser windows — and scrub API key patterns before hitting disk.

---

## Troubleshooting

- **`.NET 10 SDK` missing:** Install via `winget install Microsoft.DotNet.SDK.10` and reopen your terminal.
- **`Ears` not capturing system audio:** Verify your default Windows playback device is active and not in exclusive-mode WASAPI lock by a DAW.

---

## License

MIT License — see [LICENSE](LICENSE).
