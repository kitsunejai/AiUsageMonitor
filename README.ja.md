<div align="center">

# AI 使用量モニター (AI Usage Monitor)

**Claude Code**・**Google Antigravity（Gemini 群 / Claude・GPT 群）**・**OpenAI Codex** の  
5時間枠・7日間（週次）枠の使用制限量を **Windows 11 タスクバーに常時表示** する軽量ネイティブアプリです。

[English](README.md) | **日本語**

[![Release](https://img.shields.io/github/v/release/kitsunejai/AiUsageMonitor?style=flat-square&color=3B82F6)](https://github.com/kitsunejai/AiUsageMonitor/releases/latest)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011%20(x64)-0078D4?style=flat-square)](https://github.com/kitsunejai/AiUsageMonitor/releases/latest)
[![Runtime](https://img.shields.io/badge/.NET-10%20LTS%20WPF-512BD4?style=flat-square)](https://dotnet.microsoft.com/ja-jp/download/dotnet/10.0)
[![License](https://img.shields.io/badge/License-MIT-10B981?style=flat-square)](LICENSE)

<br />

<img src="docs/images/taskbar-widget.png" alt="Windows 11 タスクバー2重リングウィジェット" width="380" />

*システムトレイ横に常時表示される2重リング＋`%` ウィジェット*

</div>

---

## スクリーンショット

<div align="center">
<table>
  <tr>
    <th align="center">使用量ポップアップ（詳細表示）</th>
    <th align="center">設定パネル（表示切替・言語・自動更新）</th>
  </tr>
  <tr>
    <td align="center" valign="top">
      <img src="docs/images/popup-ja.png" alt="使用量ポップアップ（日本語）" width="330" />
    </td>
    <td align="center" valign="top">
      <img src="docs/images/settings-ja.png" alt="設定画面（日本語）" width="330" />
    </td>
  </tr>
</table>
</div>

---

## リングとプログレスバーの見方

- **外周リング ／ 上段の `%`** — **5時間枠**（Codex Free プランなどでは30日間枠などプライマリ枠を表示）
- **内周リング ／ 下段の `%`** — **7日間（週次）枠**
- **白い目盛り（縦線）** — **現在までの経過時間（ペース基準線）**
  - バーが白い目盛りより **左側** → ペースに余裕あり（`余裕 +XXpt`）
  - バーが白い目盛りより **右側** → 消費ペースが速い状態（`超過 +XXpt・あと ○時間○分 で上限予測`）
- **枠ラベル表示と上下段入れ替え** — タスクバーの各％の左に小さな `5h` / `7d`（または `30d` 等）の枠ラベルを表示したり、上下段を入れ替える（`7dを上に / 5hを下に`）ことができます（設定画面およびウィジェットの右クリックメニューから切替可能）。

---

## 対応プロバイダー

設定画面のトグルから、4項目をそれぞれ独立して **ON / OFF** できます（OFF にした項目はタスクバー・ポップアップの両方から非表示になり、バックグラウンド取得もスキップされます）。

| プロバイダー | アイコン色 | データ取得元（ローカル完結） |
| :--- | :--- | :--- |
| **Claude Code** | テラコッタ（星型） | ローカルの Claude CLI 認証情報（`~/.claude/.credentials.json`） |
| **Antigravity（Gemini 群）** | レインボー・ブルー | 公式 Antigravity CLI（`agy usage --json`、`%LOCALAPPDATA%\agy\bin\agy.exe` や `PATH` を自動検出） |
| **Antigravity（Claude / GPT 群）** | バイオレット・ローズ | `agy usage --json` の1回の取得結果を分離して独立表示 |
| **Codex (OpenAI)** | エメラルドグリーン | ローカルの Codex CLI 認証情報（`~/.codex/auth.json` または `%CODEX_HOME%\auth.json`） |

---

## 主な特徴

- **軽量ネイティブ Windows アプリ** — C# / WPF（.NET 10 LTS）製。Electron 不使用で省メモリかつ高DPI環境でもくっきり描画。
- **Windows 11 Fluent ダークガラス UI** — ネイティブ Acrylic 透過・角丸フレームを採用。ペース判定バッジ（`余裕あり` / `ペース良好` / `やや高め` / `ハイペース` / `上限間近`）や週間内訳をひと目で確認できます。
- **日本語・英語 バイリンガル対応** — 設定画面から **自動（OS言語連動） / 日本語 / English** を再起動なしで即時切替可能。
- **スマートなタスクバー連携** — 通知領域の展開・格納（`^`）時にもタスクバー前面に維持され、フルスクリーンアプリ・動画・`F11` 全画面化時は即座に自動非表示、`explorer.exe` 再起動時の自動復帰にも対応。スライダーによる水平位置のリアルタイム微調整や、システムトレイメニューも備えています。
- **5h / 7d 枠ラベルと上下段の入れ替え** — タスクバーの各％の左に小さな `5h` / `7d` ラベルを表示可能（既定はOFF）。上下段を入れ替えて週次を上に表示することもできます。どちらも設定画面とウィジェットの右クリックメニューから切り替えられます。
- **使用済み / 残り 割合の表示切替** — 「使用済み 30%」と「残り 70%」をワンクリックで切り替え可能（タスクバーのリング・％数値・ポップアップのバーすべてに連動）。
- **秒単位の自動更新間隔** — プリセット（`30秒` / `60秒` / `3分` / `5分` / `10分`）に加え、`10〜3600秒` の任意の秒数で細かく設定可能。
- **GitHub Releases 自動更新機能** — 起動時および6時間ごとに最新版をトークン不要で自動チェック。新バージョン公開時はポップアップ上部のバナーからワンクリックでダウンロード・SHA-256 検証・自動再起動します。
- **プライバシー重視** — 第三者の中継サーバーは一切使用せず、お使いのPC内の認証情報・CLIのみをローカル参照します。

---

## 事前準備：各 CLI の導入とログイン

> **重要：** 本アプリは外部サーバーを介さずにローカル環境から直接クォータを取得するため、**監視したいプロバイダーの公式 CLI をインストールし、アカウントにログインしておく必要があります。**  
> ※ すべての CLI を入れる必要はありません。使わないプロバイダーは設定画面のトグルで OFF にできます。

### 1. Claude Code CLI（`claude`）

PowerShell（推奨）または npm でインストールし、`claude` を起動して Claude アカウント（Pro / Max 等）でログインします。

```powershell
# インストール（PowerShell 公式インストーラー）
irm https://claude.ai/install.ps1 | iex
# WinGet の場合: winget install Anthropic.ClaudeCode
# npm の場合:    npm install -g @anthropic-ai/claude-code

# 起動してログイン（~/.claude/.credentials.json が作成されます）
claude
```

> **補足：** Claude Code の OAuth アクセストークンは、CLI を起動しない状態が続くと 8 時間で期限切れになります。本アプリは Claude Code 本体とのトークンローテーション競合や設定ファイル破損を防ぐため、直接トークンの書き換えは行わず、期限切れ時は「未ログイン」と区別して前回値を保持・案内表示し、Claude Code 側で `~/.claude/.credentials.json` が更新された瞬間に自動で取得を再開します。なお、Claude Code および Codex の使用量取得エンドポイントは非公式仕様のため、将来的に仕様変更される可能性があります。

### 2. Google Antigravity CLI（`agy`）

PowerShell でインストールし、`agy` を起動してブラウザから Google アカウント（Google AI Pro / Ultra 等）でログインします。

```powershell
# インストール（PowerShell）
irm https://antigravity.google/cli/install.ps1 | iex

# 起動してブラウザからログイン
agy

# 任意：クォータが取得できるか確認
agy usage --json
```

> **補足：** `PATH` に通っていない場合でも `%LOCALAPPDATA%\agy\bin\agy.exe` を自動検出します。なお、Gemini API キー単体でのログインでは `agy usage` が利用できないため、Google アカウントでログインしてください。

### 3. OpenAI Codex CLI（`codex`）

npm（要 Node.js）でインストールし、`codex login` で ChatGPT アカウントにログインします。

```powershell
# インストール（npm）
npm install -g @openai/codex

# ChatGPT アカウントでログイン（~/.codex/auth.json が作成されます）
codex login
```

> **補足：** 使用枠の取得には `codex login` による ChatGPT アカウントでの OAuth ログインが必要です（API キーのみの設定では使用枠が取得できません）。

---

## インストール・使い方

1. 監視したいサービスの CLI を導入・ログインします（上記の [事前準備](#事前準備各-cli-の導入とログイン) を参照）。
2. [最新リリース (Releases)](https://github.com/kitsunejai/AiUsageMonitor/releases/latest) から **`AiUsageMonitor.exe`**（単一実行ファイル）をダウンロードします。
   - 未導入の場合は [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/ja-jp/download/dotnet/10.0) が必要です。
3. 任意のフォルダに配置して `AiUsageMonitor.exe` を起動します。
4. タスクバーのリングをクリックしてポップアップを開き、右下の **歯車アイコン（設定）** からお好みに調整します：
   - 表示言語（`自動` / `日本語` / `English`）および割合の表示モード（`使用済み (%)` / `残り (%)`）
   - 表示するプロバイダー（4項目を個別 ON/OFF）
   - 自動更新の間隔（`30秒` / `60秒` / `3分` / `5分` / `10分` または `10〜3600秒` のカスタム指定）
   - タスクバー水平位置の微調整スライダー
   - タスクバー表示オプション（`タスクバーに枠ラベル (5h / 7d) を表示` / `タスクバーの上下段を入替 (7dを上 / 5hを下)`）
   - フルスクリーン時自動非表示・Windows 起動時の自動起動・自動アップデート確認

---

## ソースからのビルド

Windows 上で [.NET 10 SDK](https://dotnet.microsoft.com/ja-jp/download/dotnet/10.0) が必要です。

```powershell
git clone https://github.com/kitsunejai/AiUsageMonitor.git
cd AiUsageMonitor

dotnet publish AiUsageMonitor.csproj -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

`publish\AiUsageMonitor.exe` に単一実行ファイルが生成されます。

---

## ライセンス

[MIT License](LICENSE)
