<p align="right">
  <a href="./README.md"><img src="./assets/flags/us.svg" width="16" align="absmiddle" alt="EN" /> EN</a>
  &nbsp;·&nbsp;
  <a href="./README.pt-BR.md"><img src="./assets/flags/br.svg" width="16" align="absmiddle" alt="PT-BR" /> PT-BR</a>
  &nbsp;·&nbsp;
  <a href="./README.ja.md"><img src="./assets/flags/jp.svg" width="16" align="absmiddle" alt="日本語" /> 日本語</a>
  &nbsp;·&nbsp;
  <img src="./assets/flags/cn.svg" width="16" align="absmiddle" alt="中文" /> <strong>中文</strong>
</p>

# win-sensory-daemons

**纯 C# / .NET 10 打造的本地优先 Windows 个人活动遥测套件（单守护进程 < 20 MB 内存、零 Electron、零云端）——Windows Recall / Rewind AI / ActivityWatch 的轻量开源替代品。**

现代个人记录工具往往占用数 GB 内存或把隐私上传云端。**win-sensory-daemons** 包含 4 个极简原生托盘进程（`Seer`、`Typer`、`Clipper`、`Ears`），按 6 小时切分输出干净的 JSON、Markdown 与紧凑 Opus 音频，全部保留在本地 `%LOCALAPPDATA%\WinSensoryDaemons\`。

![win-sensory-daemons preview](assets/preview.png)

---

## 为什么用原生 C# / .NET？

在 8 GB 内存机器上也能静默运行（单进程 **12–18 MB**），自动跳过密码管理器与无痕窗口，并可无缝配合 [`context-diet-mcp`](https://github.com/scarabelotdev/context-diet-mcp) 为 AI 助手提供压缩 15–1500 倍的上下文。

| 指标 | win-sensory-daemons | Windows Recall / Rewind | Electron 记录工具 |
| :--- | :--- | :--- | :--- |
| **内存占用** | **12 – 18 MB** / 进程 | 500 MB – 2+ GB | 250 – 500 MB |
| **数据格式** | 本地 **6h JSON + Markdown + `.ogg`** | 封闭数据库 / 云端 | SQLite / 云端 |
| **密码隐私** | 自动屏蔽 1Password / Bitwarden / KeePass / 无痕 | 有限过滤 | 手动排除 |
| **构建验证** | `dotnet build -c Release`（0 警告 0 错误） | 闭源 | 沉重运行时 |

---

## 架构设计

```mermaid
flowchart LR
    W["Windows Desktop\nWin32 · WASAPI"] --> S["Seer\nWindows & Deep Focus"]
    W --> T["Typer\nCadence & Shortcuts"]
    W --> C["Clipper\nSemantic Clipboard"]
    W --> E["Ears\nLoopback / Mic Ogg-Opus"]
    S & T & C & E --> D["%LOCALAPPDATA%/WinSensoryDaemons/\n6h Structured JSON · MD · OGG"]
    D --> M["context-diet-mcp / Local Review\n(Optional AI Agent Layer)"]
```

- **6 小时分块：** 自动按 `00-06`、`06-12`、`12-18`、`18-24` 输出结构化摘要。
- **零延迟 IPC 落盘：** 支持命名 Win32 事件即时刷盘。
- **默认隐私防护：** 内置密钥脱敏（`ScrubSecrets`）与密码框屏蔽（`BlockPasswordFields`）。

---

## 四大守护进程

| 进程 | 源码路径 | 采集维度 | 输出格式 | 内存 |
| :--- | :--- | :--- | :--- | :--- |
| **Seer** | [`src/Seer`](src/Seer) | 前台/后台窗口、深度专注块、离席与打断 | 6h JSON + MD | ~14 MB |
| **Typer** | [`src/Typer`](src/Typer) | 打字节奏与快捷键统计（`Ctrl+C`、`Alt+Tab`） | 6h JSON + MD | ~12 MB |
| **Clipper** | [`src/Clipper`](src/Clipper) | 语义剪贴板历史（文本、链接、代码片段） | 6h JSON + MD | ~15 MB |
| **Ears** | [`src/Ears`](src/Ears) | WASAPI 内录与麦克风静音门控录制 | `.ogg` Opus 64k | ~18 MB |

---

## 快速开始

```powershell
git clone https://github.com/scarabelotdev/win-sensory-daemons.git
cd win-sensory-daemons
dotnet build WinSensoryDaemons.sln -c Release
.\build.ps1
```

---

## 数据目录与隐私

首次运行会在 `%LOCALAPPDATA%\WinSensoryDaemons\<Daemon>\` 下自动生成 `config.json`，默认忽略常见密码管理器与浏览器无痕窗口。

---

## 常见问题

- **缺少 .NET 10 SDK：** 运行 `winget install Microsoft.DotNet.SDK.10` 后重开终端。

---

## 许可证

MIT 协议 — 详见 [LICENSE](LICENSE)。
