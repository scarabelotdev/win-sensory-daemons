<p align="right">
  <a href="./README.md"><img src="./assets/flags/us.svg" width="16" align="absmiddle" alt="EN" /> EN</a>
  &nbsp;·&nbsp;
  <a href="./README.pt-BR.md"><img src="./assets/flags/br.svg" width="16" align="absmiddle" alt="PT-BR" /> PT-BR</a>
  &nbsp;·&nbsp;
  <img src="./assets/flags/jp.svg" width="16" align="absmiddle" alt="日本語" /> <strong>日本語</strong>
  &nbsp;·&nbsp;
  <a href="./README.zh-CN.md"><img src="./assets/flags/cn.svg" width="16" align="absmiddle" alt="中文" /> 中文</a>
</p>

# win-sensory-daemons

**純 C# / .NET 10 製の超軽量ローカル Windows テレメトリスイート（1 デーモン 20 MB 未満・Electron 不使用・クラウド不使用）— Windows Recall / Rewind AI / ActivityWatch のオープンソース代替。**

常駐型コンテキスト記録ツールはメモリ消費やクラウド送信が課題です。**win-sensory-daemons** は 4 つの軽量ネイティブ常駐アプリ（`Seer`・`Typer`・`Clipper`・`Ears`）で 6 時間単位の JSON＋Markdown＋軽量 Opus 音声をローカルへ静かに保存します。

![win-sensory-daemons preview](assets/preview.png)

---

## なぜネイティブ C# / .NET なのか

8 GB RAM 環境でもコンパイラやゲームの邪魔をせず **12〜18 MB** で常駐し、パスワード管理アプリやシークレットウィンドウを自動除外します。[`context-diet-mcp`](https://github.com/scarabelotdev/context-diet-mcp) と連携すれば LLM へ 15〜1,500 倍圧縮して渡せます。

| 項目 | win-sensory-daemons | Windows Recall / Rewind | Electron 系ツール |
| :--- | :--- | :--- | :--- |
| **常駐 RAM** | **12〜18 MB** | 500 MB〜2 GB+ | 250〜500 MB |
| **保存形式** | **6 時間 JSON + MD + `.ogg`** | 独自 DB / クラウド | SQLite / クラウド |
| **機密保護** | パスワード管理＆シークレット自動除外 | 制限あり | 手動設定 |
| **ビルド品質** | `dotnet build -c Release`（警告 0・エラー 0） | クローズド | 重量ランタイム |

---

## アーキテクチャ

```mermaid
flowchart LR
    W["Windows Desktop\nWin32 · WASAPI"] --> S["Seer\nWindows & Deep Focus"]
    W --> T["Typer\nCadence & Shortcuts"]
    W --> C["Clipper\nSemantic Clipboard"]
    W --> E["Ears\nLoopback / Mic Ogg-Opus"]
    S & T & C & E --> D["%LOCALAPPDATA%/WinSensoryDaemons/\n6h Structured JSON · MD · OGG"]
    D --> M["context-diet-mcp / Local Review\n(Optional AI Agent Layer)"]
```

- **6 時間ローテーション:** `00-06`・`06-12`・`12-18`・`18-24` の軽量ログに自動分割。
- **即時 IPC フラッシュ:** Win32 名前付きイベントでオンデマンド書込に対応。
- **プライバシー優先:** `ScrubSecrets`・`BlockPasswordFields` を標準搭載。

---

## 4 つのデーモン

| デーモン | パス | 記録内容 | 形式 | RAM |
| :--- | :--- | :--- | :--- | :--- |
| **Seer** | [`src/Seer`](src/Seer) | アクティブウィンドウ・集中ブロック・離席・割り込み | 6h JSON + MD | ~14 MB |
| **Typer** | [`src/Typer`](src/Typer) | タイピングリズム・ショートカット使用状況 | 6h JSON + MD | ~12 MB |
| **Clipper** | [`src/Clipper`](src/Clipper) | クリップボード履歴（テキスト・URL・コード） | 6h JSON + MD | ~15 MB |
| **Ears** | [`src/Ears`](src/Ears) | WASAPI ループバック＆マイク（無音ゲート付） | `.ogg` Opus 64k | ~18 MB |

---

## クイックスタート

```powershell
git clone https://github.com/scarabelotdev/win-sensory-daemons.git
cd win-sensory-daemons
dotnet build WinSensoryDaemons.sln -c Release
.\build.ps1
```

---

## 保存先とプライバシー

初回起動時に `%LOCALAPPDATA%\WinSensoryDaemons\<Daemon>\config.json` が自動生成されます。1Password・Bitwarden・KeePassXC・シークレットウィンドウは初期設定で記録対象外です。

---

## トラブルシューティング

- **.NET 10 SDK 未導入:** `winget install Microsoft.DotNet.SDK.10` でインストールしてください。

---

## ライセンス

MIT License — 詳細は [LICENSE](LICENSE) を参照してください。
