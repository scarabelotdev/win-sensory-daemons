<p align="right">
  <a href="./README.md"><img src="./assets/flags/us.svg" width="16" align="absmiddle" alt="EN" /> EN</a>
  &nbsp;·&nbsp;
  <img src="./assets/flags/br.svg" width="16" align="absmiddle" alt="PT-BR" /> <strong>PT-BR</strong>
  &nbsp;·&nbsp;
  <a href="./README.ja.md"><img src="./assets/flags/jp.svg" width="16" align="absmiddle" alt="日本語" /> 日本語</a>
  &nbsp;·&nbsp;
  <a href="./README.zh-CN.md"><img src="./assets/flags/cn.svg" width="16" align="absmiddle" alt="中文" /> 中文</a>
</p>

# win-sensory-daemons

> **Suíte de telemetria pessoal local-first para Windows em C# / .NET 10 (<20 MB RAM por daemon, zero Electron, zero nuvem) — alternativa open-source ultraleve ao Windows Recall, Rewind AI e ActivityWatch.**

![win-sensory-daemons preview](assets/preview.png)

Quatro daemons nativos de bandeja Win32 que organizam seu dia em blocos limpos de 6 horas (JSON + Markdown + áudio Ogg/Opus compacto) dentro de `%LOCALAPPDATA%\WinSensoryDaemons\`, prontos para revisão pessoal ou consumo comprimido por agentes de IA via [`context-diet-mcp`](https://github.com/scarabelotdev/context-diet-mcp).

---

## Os Quatro Daemons

| Daemon | Código | O que registra | Saída | Consumo típico |
| :--- | :--- | :--- | :--- | :--- |
| **Seer** | [`src/Seer`](src/Seer) | Janelas ativas vs. abertas, blocos de foco profundo, AFK e interrupções | JSON + Markdown (6h) | ~14 MB RAM |
| **Typer** | [`src/Typer`](src/Typer) | Sessões de digitação, cadência de palavras e atalhos (`Ctrl+C`, `Alt+Tab`) | JSON + Markdown (6h) | ~12 MB RAM |
| **Clipper** | [`src/Clipper`](src/Clipper) | Histórico semântico da área de transferência (texto, URLs, código, prints) | JSON + Markdown (6h) | ~15 MB RAM |
| **Ears** | [`src/Ears`](src/Ears) | Gravação WASAPI loopback + microfone opcional com corte inteligente de silêncio | `.ogg` Opus 64 kbps | ~18 MB RAM |

---

## Privacidade Primeiro

- **100% disco local:** zero uploads, zero endpoints de telemetria, zero nuvem.
- **Exclusões automáticas:** ignora `1Password`, `Bitwarden`, `KeePass`, `KeePassXC`, `LastPass`, `Proton Pass`, `LockApp`, `CredentialUIBroker` e abas anônimas/InPrivate.
- **Mascaramento embutido:** `Typer` bloqueia campos de senha (`BlockPasswordFields: true`) e remove padrões de segredos (`ScrubSecrets: true`) antes de gravar em disco.

---

## Como Compilar (Windows 10/11 + .NET 10 SDK)

```powershell
git clone https://github.com/scarabelotdev/win-sensory-daemons.git
cd win-sensory-daemons
dotnet build WinSensoryDaemons.sln -c Release
.uild.ps1
```

## Licença

[MIT](LICENSE)
