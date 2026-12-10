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

> **C# / .NET 10 原生 Windows 本地个人遥测套件（单进程 <20 MB 内存、零 Electron、零云端上传）— Windows Recall / Rewind AI / ActivityWatch 的极简开源替代。**

![win-sensory-daemons preview](assets/preview.png)

4 个原生 Win32 托盘守护进程将日常工作流整理为清晰的 6 小时 JSON / Markdown 日志与轻量化 Ogg/Opus 音频块，全部存储在 `%LOCALAPPDATA%\WinSensoryDaemons\`，可配合 [`context-diet-mcp`](https://github.com/scarabelotdev/context-diet-mcp) 供本地 AI 代理低 Token 检索。

---

## 四个原生守护进程

| 进程 | 源码 | 采集内容 | 输出格式 | 典型内存 |
| :--- | :--- | :--- | :--- | :--- |
| **Seer** | [`src/Seer`](src/Seer) | 活跃/打开窗口、深度专注块、离席与打断统计 | 6h JSON + MD | ~14 MB |
| **Typer** | [`src/Typer`](src/Typer) | 输入会话、打字节奏与快捷键统计 | 6h JSON + MD | ~12 MB |
| **Clipper** | [`src/Clipper`](src/Clipper) | 语义剪贴板历史（文本、链接、代码、截图） | 6h JSON + MD | ~15 MB |
| **Ears** | [`src/Ears`](src/Ears) | WASAPI 系统内录与可选麦克风（智能静音门控） | `.ogg` Opus 64kbps | ~18 MB |

---

## 隐私保护与源码构建

默认自动忽略密码管理器（1Password / Bitwarden / KeePass 等）与无痕浏览窗口，内置密码框拦截与密钥自动脱敏。

```powershell
git clone https://github.com/scarabelotdev/win-sensory-daemons.git
cd win-sensory-daemons
dotnet build WinSensoryDaemons.sln -c Release
.uild.ps1
```

## 开源协议

[MIT](LICENSE)
