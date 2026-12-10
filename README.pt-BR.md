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

**Suíte local-first de telemetria pessoal para Windows em C# / .NET 10 (<20 MB de RAM por daemon, zero Electron, zero nuvem) — alternativa leve e open-source ao Windows Recall, Rewind AI e ActivityWatch.**

Ferramentas modernas de contexto pessoal ou devoram gigabytes de RAM, ou mandam prints pra nuvem, ou prendem seus dados em bancos fechados. O **win-sensory-daemons** reúne 4 daemons nativos em C#/.NET (`Seer`, `Typer`, `Clipper`, `Ears`) que rodam silenciosamente na bandeja e gravam blocos limpos de 6 horas (JSON + Markdown + áudio `.ogg` compacto) em `%LOCALAPPDATA%\WinSensoryDaemons\`.

![win-sensory-daemons preview](assets/preview.png)

---

## Por que Daemons Nativos em C#/.NET?

Num PC de 8 GB de RAM, rastreadores em Electron roubam memória de compiladores e jogos. Hooks nativos Win32 e captura WASAPI consomem **12–18 MB por daemon**, ignoram gerenciadores de senha automaticamente e conectam direto ao [`context-diet-mcp`](https://github.com/scarabelotdev/context-diet-mcp).

| Métrica | win-sensory-daemons | Windows Recall / Rewind AI | Apps Electron |
| :--- | :--- | :--- | :--- |
| **RAM por Daemon** | **12 – 18 MB** nativo .NET | 500 MB – 2+ GB | 250 – 500 MB |
| **Formato dos Dados** | **JSON + Markdown + `.ogg`** em blocos de 6h | Banco fechado / nuvem | SQLite / nuvem |
| **Proteção de Senhas** | Ignora 1Password, Bitwarden, KeePass, Anônima | Filtros limitados | Manual |
| **Flush Instantâneo** | Evento Win32 nomeado (`FlushNow`) | Latência de polling | Atraso no disco |
| **Compilação** | `dotnet build -c Release` (**0 Warnings, 0 Erros**) | Código fechado | Runtime pesado |

---

## Arquitetura

```mermaid
flowchart LR
    W["Windows Desktop\nWin32 · WASAPI"] --> S["Seer\nWindows & Deep Focus"]
    W --> T["Typer\nCadence & Shortcuts"]
    W --> C["Clipper\nSemantic Clipboard"]
    W --> E["Ears\nLoopback / Mic Ogg-Opus"]
    S & T & C & E --> D["%LOCALAPPDATA%/WinSensoryDaemons/\n6h Structured JSON · MD · OGG"]
    D --> M["context-diet-mcp / Local Review\n(Optional AI Agent Layer)"]
```

- **Blocos de 6 Horas:** Cada dia é dividido em `00-06`, `06-12`, `12-18` e `18-24` em JSON + Markdown legível.
- **Flush IPC sem Latência:** Eventos Win32 nomeados permitem descarregar buffers de memória pro disco instantaneamente sob demanda.
- **Privacidade Padrão:** Redação automática de segredos (`ScrubSecrets`), bloqueio de campos de senha (`BlockPasswordFields`) e exclusão de janelas privadas.

---

## Os Quatro Daemons

| Daemon | Caminho | O que Registra | Saída | RAM |
| :--- | :--- | :--- | :--- | :--- |
| **Seer** | [`src/Seer`](src/Seer) | Janelas abertas vs. em foco, blocos profundos, AFK e interrupções | JSON + MD (6h) | ~14 MB |
| **Typer** | [`src/Typer`](src/Typer) | Sessões de digitação, cadência e atalhos (`Ctrl+C`, `Alt+Tab`) | JSON + MD (6h) | ~12 MB |
| **Clipper** | [`src/Clipper`](src/Clipper) | Histórico semântico do Ctrl+C (texto, URLs, código) | JSON + MD (6h) | ~15 MB |
| **Ears** | [`src/Ears`](src/Ears) | Áudio WASAPI loopback e microfone com corte inteligente de silêncio | `.ogg` Opus 64k | ~18 MB |

---

## Início Rápido (Compilar do Código-Fonte)

```powershell
git clone https://github.com/scarabelotdev/win-sensory-daemons.git
cd win-sensory-daemons
dotnet build WinSensoryDaemons.sln -c Release
.\build.ps1
```

---

## Dados e Privacidade

Cada daemon gera seu próprio `config.json` em `%LOCALAPPDATA%\WinSensoryDaemons\<Daemon>\`. Gerenciadores de senha (`1Password`, `Bitwarden`, `KeePassXC`, `LastPass`, `Proton Pass`) e abas `InPrivate`/`Incognito` são ignorados por padrão.

---

## Solução de Problemas

- **SDK .NET 10 ausente:** Instale via `winget install Microsoft.DotNet.SDK.10`.
- **`Ears` sem áudio:** Confirme que o dispositivo padrão do Windows não está em modo exclusivo WASAPI.

---

## Licença

Licença MIT — veja [LICENSE](LICENSE).
