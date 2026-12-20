<div align="center">

# AI Usage Monitor

**Real-time 5-hour & weekly usage quota rings directly in your Windows 11 taskbar**  
for **Claude Code**, **Google Antigravity (Gemini & Claude/GPT)**, and **OpenAI Codex**.

**English** | [日本語](README.ja.md)

[![Release](https://img.shields.io/github/v/release/kitsunejai/AiUsageMonitor?style=flat-square&color=3B82F6)](https://github.com/kitsunejai/AiUsageMonitor/releases/latest)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011%20(x64)-0078D4?style=flat-square)](https://github.com/kitsunejai/AiUsageMonitor/releases/latest)
[![Runtime](https://img.shields.io/badge/.NET-10%20LTS%20WPF-512BD4?style=flat-square)](https://dotnet.microsoft.com/download/dotnet/10.0)
[![License](https://img.shields.io/badge/License-MIT-10B981?style=flat-square)](LICENSE)

<br />

<img src="docs/images/taskbar-widget.png" alt="Windows 11 Taskbar Dual-Ring Widget" width="380" />

*Always-visible dual concentric rings docked cleanly next to your system tray.*

</div>

---

## Screenshots

<div align="center">
<table>
  <tr>
    <th align="center">Usage Overview Popup</th>
    <th align="center">Settings &amp; Provider Toggles</th>
  </tr>
  <tr>
    <td align="center" valign="top">
      <img src="docs/images/popup-en.png" alt="Usage Overview Popup (English)" width="330" />
    </td>
    <td align="center" valign="top">
      <img src="docs/images/settings-en.png" alt="Settings Panel (English)" width="330" />
    </td>
  </tr>
</table>
</div>

---

## How to Read the Rings & Bars

- **Outer ring / Top `%`** — **5-hour rolling window** (or primary window such as 30 days on Codex Free)
- **Inner ring / Bottom `%`** — **7-day weekly window**
- **White tick mark** — **Elapsed time pace marker** in the current window:
  - Fill **behind** the white tick → comfortable pace (*pts to spare*)
  - Fill **past** the white tick → burning ahead of pace (*pts above · estimated time until limit*)
- **Optional labels & row swap** — Toggle small `5h` / `7d` (or dynamic e.g. `30d`) tags next to taskbar percentages and swap the top/bottom row order (`7d` top / `5h` bottom) from Settings or the widget's right-click menu.

---

## Supported Providers

Each provider can be independently toggled **ON / OFF** in Settings (hiding it from both the taskbar and popup, and skipping background polling).

| Provider | Icon Accent | Data Source (Local-First) |
| :--- | :--- | :--- |
| **Claude Code** | Terracotta Starburst | Local Claude CLI OAuth credentials (`~/.claude/.credentials.json`) |
| **Antigravity (Gemini)** | Rainbow-Blue Arch | Official Antigravity CLI (`agy usage --json`, auto-detected in `%LOCALAPPDATA%\agy\bin\agy.exe` or `PATH`) |
| **Antigravity (Claude / GPT)** | Violet-Rose Arch | Shared single call to `agy usage --json` (separate card & ring from Gemini group) |
| **Codex (OpenAI)** | Emerald Hex Blossom | Local Codex CLI OAuth credentials (`~/.codex/auth.json` or `%CODEX_HOME%\auth.json`) |

---

## Key Features

- **Lightweight Native Windows App** — Built with C# / WPF (.NET 10 LTS) for crisp high-DPI vector rendering and low memory footprint (no Electron).
- **Windows 11 Fluent Dark Glass UI** — Native DWM Acrylic translucency, rounded corners, specular card borders, and dynamic color-coded pace badges (`Relaxed`, `On pace`, `Elevated`, `High pace`, `Near limit`).
- **Bilingual UI (English / Japanese)** — Switch instantly between **Auto** (matches Windows language), **Japanese**, and **English** with no restart required.
- **Smart Taskbar Docking** — Stays visible above the taskbar even when expanding or collapsing the system tray (`^`), hides instantly during fullscreen apps/videos (`F11` / games), recovers automatically if `explorer.exe` restarts, supports horizontal offset fine-tuning via slider, and includes a system tray icon menu.
- **Optional 5h / 7d Window Labels & Row Swap** — Show small `5h` / `7d` tags next to each taskbar percentage (off by default), and swap the top/bottom rows so the weekly value comes first. Both toggles are in Settings and the widget's right-click menu.
- **Used % / Remaining % Toggle** — Switch between showing consumed quota (`30% used`) or remaining capacity (`70% left`) across both the taskbar rings and popup bars.
- **Seconds-Level Auto-Refresh** — Choose presets (`30s`, `60s`, `3m`, `5m`, `10m`) or enter any custom interval from `10` to `3600` seconds.
- **Built-in Auto-Updater** — Automatically checks public GitHub Releases (no token required) at startup and every 6 hours, with one-click download, SHA-256 verification, and self-restart.
- **Privacy First** — 100% local. Never sends your tokens, credentials, or usage data to any third-party relay server.

---

## Prerequisites: CLI Installation & Sign-In

> **Important:** To fetch usage limits locally without storing third-party API keys, **AI Usage Monitor reads the local authentication / CLI of each provider**. You need to install and sign in to the official CLI for each service you want to monitor.  
> *(You only need to set up the providers you use — any others can be turned OFF in Settings.)*

### 1. Claude Code CLI (`claude`)

Install via PowerShell (recommended) or npm, then launch `claude` to sign in with your Claude account (Pro / Max, etc.):

```powershell
# Install (PowerShell — Official Native Installer)
irm https://claude.ai/install.ps1 | iex
# Alternatively: winget install Anthropic.ClaudeCode
# Or via npm:   npm install -g @anthropic-ai/claude-code

# Launch & sign in (creates ~/.claude/.credentials.json)
claude
```

> **Note:** Claude Code's OAuth access token expires every 8 hours when the CLI is idle. To avoid conflicts or token-rotation issues with Claude Code, `AiUsageMonitor` does not overwrite your credentials; instead, it distinguishes token expiry from sign-out, keeps showing the last cached reading with a notice, and auto-resumes as soon as Claude Code updates `~/.claude/.credentials.json`. Note also that Claude Code and Codex usage endpoints are unofficial and may change in the future.

### 2. Google Antigravity CLI (`agy`)

Install via PowerShell, then launch `agy` to sign in with your Google account (Google AI Pro / Ultra, etc.):

```powershell
# Install (PowerShell)
irm https://antigravity.google/cli/install.ps1 | iex

# Launch & sign in via browser
agy

# Optional: verify quota output works
agy usage --json
```

> **Note:** `AiUsageMonitor` automatically detects `%LOCALAPPDATA%\agy\bin\agy.exe` even if it is not on your `PATH`. Quota tracking requires a Google account sign-in (raw Gemini API key login is not supported by `agy usage`).

### 3. OpenAI Codex CLI (`codex`)

Install via npm (requires Node.js), then sign in with your ChatGPT account using `codex login`:

```powershell
# Install (npm)
npm install -g @openai/codex

# Sign in with your ChatGPT account (creates ~/.codex/auth.json)
codex login
```

> **Note:** Quota monitoring requires ChatGPT OAuth sign-in via `codex login` (API key-only authentication does not expose usage windows).

---

## Quick Start

1. Install and sign in to the CLIs you want to monitor (see [Prerequisites](#prerequisites-cli-installation--sign-in) above).
2. Download **`AiUsageMonitor.exe`** (single-file executable) from the [Latest Release](https://github.com/kitsunejai/AiUsageMonitor/releases/latest).
   - Requires [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) if not already installed on your PC.
3. Place `AiUsageMonitor.exe` in any folder and launch it.
4. Click the rings on your taskbar to open the detail popup, then click the **gear icon** to customize:
   - Display language (**Auto / 日本語 / English**) and percentage mode (**Used % / Remaining %**)
   - Visible providers (**Claude Code / Antigravity Gemini / Antigravity Claude・GPT / Codex**)
   - Auto-refresh interval (`30s`, `60s`, `3m`, `5m`, `10m`, or custom `10–3600s`)
   - Taskbar horizontal offset slider
   - Taskbar display options (`Show 5h / 7d labels on taskbar`, `Swap taskbar rows (7d top / 5h bottom)`)
   - Hide in fullscreen, Launch at Windows startup, and Auto-check for updates

---

## Build from Source

Requires [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows.

```powershell
git clone https://github.com/kitsunejai/AiUsageMonitor.git
cd AiUsageMonitor

dotnet publish AiUsageMonitor.csproj -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

The single-file executable is generated at `publish\AiUsageMonitor.exe`.

---

## License

[MIT License](LICENSE)
