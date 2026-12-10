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

> **C# / .NET 10 製ローカルファースト Windows パーソナル計測スイート（各デーモン <20 MB RAM・Electron 不要・クラウド送信ゼロ）— Windows Recall / Rewind AI / ActivityWatch の超軽量 OSS 代替。**

![win-sensory-daemons preview](assets/preview.png)

4 つのネイティブ Win32 トレイ常駐デーモンが、作業ログを 6 時間単位の JSON / Markdown（および軽量 Ogg/Opus 音声）として `%LOCALAPPDATA%\WinSensoryDaemons\` へローカル保存します。[`context-diet-mcp`](https://github.com/scarabelotdev/context-diet-mcp) と連携してローカル AI エージェントから最小トークンで参照可能。

---

## 4 つのデーモン

| デーモン | ソース | 記録内容 | 出力形式 | メモリ目安 |
| :--- | :--- | :--- | :--- | :--- |
| **Seer** | [`src/Seer`](src/Seer) | アクティブ窓・集中ブロック・離席・割り込み | 6h JSON + MD | ~14 MB |
| **Typer** | [`src/Typer`](src/Typer) | 入力セッション・語数ペース・ショートカット頻度 | 6h JSON + MD | ~12 MB |
| **Clipper** | [`src/Clipper`](src/Clipper) | クリップボード履歴（テキスト・URL・コード・画像） | 6h JSON + MD | ~15 MB |
| **Ears** | [`src/Ears`](src/Ears) | WASAPI ループバック＆マイク録音（無音自動ゲート） | `.ogg` Opus 64kbps | ~18 MB |

---

## プライバシー設計 & ビルド

パスワードマネージャー（1Password / Bitwarden / KeePass 等）やシークレットウィンドウを自動除外し、パスワード入力欄ブロック＆シークレット自動マスクを標準搭載。

```powershell
git clone https://github.com/scarabelotdev/win-sensory-daemons.git
cd win-sensory-daemons
dotnet build WinSensoryDaemons.sln -c Release
.uild.ps1
```

## ライセンス

[MIT](LICENSE)
