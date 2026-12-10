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

> **Local-first Windows personal telemetry suite in C# / .NET (<20 MB RAM per daemon, zero Electron, zero cloud) — a lightweight open-source alternative to Windows Recall, Rewind AI, and ActivityWatch.**

![win-sensory-daemons preview](assets/preview.png)

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![.NET 10 Windows](https://img.shields.io/badge/.NET-10%20Windows-512BD4.svg)](https://dotnet.microsoft.com/)
[![100% Local](https://img.shields.io/badge/Privacy-100%25%20Local%20%7C%20Zero%20Cloud-emerald.svg)](#privacy-first-architecture)

Four focused, native Win32 system-tray daemons that quietly structure your workday into clean 6-hour JSON & Markdown logs (plus compact Ogg/Opus audio chunks) under `%LOCALAPPDATA%\WinSensoryDaemons\`, ready for personal review or consumption by local AI agents via [`context-diet-mcp`](https://github.com/scarabelotdev/context-diet-mcp).

---

## The Four Daemons

| Daemon | Source | What It Tracks | Output Format | Typical Footprint |
| :--- | :--- | :--- | :--- | :--- |
| **Seer** | [`src/Seer`](src/Seer) | Active vs. open windows, deep-focus blocks, AFK time & interruptions | 6h JSON + Markdown summaries | ~14 MB RAM |
| **Typer** | [`src/Typer`](src/Typer) | Typing sessions, word cadence & keyboard shortcut usage (`Ctrl+C`, `Alt+Tab`) | 6h JSON + Markdown summaries | ~12 MB RAM |
| **Clipper** | [`src/Clipper`](src/Clipper) | Semantic clipboard history (text, URLs, code snippets, optional screenshots) | 6h JSON + Markdown summaries | ~15 MB RAM |
| **Ears** | [`src/Ears`](src/Ears) | WASAPI loopback & optional mic recording with smart zero-loss silence gating | Compact `.ogg` (Opus 64 kbps) | ~18 MB RAM |

---

## Architecture

```mermaid
flowchart LR
    W[Windows Desktop\nWin32 · WASAPI] --> S[Seer\nWindows & Focus]
    W --> T[Typer\nCadence & Shortcuts]
    W --> C[Clipper\nSemantic Clipboard]
    W --> E[Ears\nLoopback/Mic Ogg-Opus]
    S & T & C & E --> D["%LOCALAPPDATA%/WinSensoryDaemons/\n6h Structured JSON · MD · OGG"]
    D --> M["context-diet-mcp / Local Review\n(Optional AI Agent Layer)"]
```

---

## Privacy-First Architecture

- **100% Local Disk:** Zero cloud uploads, zero telemetry endpoints, zero background telemetry services.
- **Password Manager & Incognito Exclusions:** `Seer`, `Typer`, and `Clipper` automatically ignore `1Password`, `Bitwarden`, `KeePass`, `KeePassXC`, `LastPass`, `Proton Pass`, `LockApp`, `CredentialUIBroker`, and `InPrivate`/`Incognito` windows out of the box.
- **Built-in Secret Scrubbing & Password Field Blocking:** `Typer` (`BlockPasswordFields: true`, `ScrubSecrets: true`) and `Clipper` (`ScrubSecrets: true`) redact sensitive patterns before writing to disk.
- **Instant IPC Flush:** Each daemon listens on a named Win32 event (`Local\Seer_24_7_FlushNow_Event`, etc.) for zero-latency on-demand flushes.

---

## Quickstart (Build from Source)

Prerequisites: Windows 10/11 + [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
git clone https://github.com/scarabelotdev/win-sensory-daemons.git
cd win-sensory-daemons

# Build all 4 daemons in Release mode
dotnet build WinSensoryDaemons.sln -c Release

# Or publish standalone folders to dist/
.\build.ps1
```

Each daemon automatically initializes its own `config.json` inside `%LOCALAPPDATA%\WinSensoryDaemons\<Daemon>\` on first launch.

## License

MIT — see [LICENSE](LICENSE).
