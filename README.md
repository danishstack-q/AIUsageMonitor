# AI Usage Monitor

A lightweight Windows (.NET 8 WPF) desktop application that detects and displays usage for **Claude**, **Antigravity**, and **Codex**.

## Features

- **Claude**
  - Parses local session logs in `%CLAUDE_CONFIG_DIR%` / `~\.claude\projects\**\*.jsonl` (deduplicating streaming message chunks) with `stats-cache.json` fallback.
  - Includes an embedded **Claude Browser (`WebView2`)** tab that persists your `claude.ai` sign-in, reloads `https://claude.ai/settings/usage` every 5 minutes, and syncs live `% limits left` into the overview card.
- **Antigravity**
  - Parses local transcripts in `~\.gemini\antigravity\brain\**\transcript.jsonl` and counts saved `.pb` conversations.
  - Automatically queries `agy usage --json` if the `agy` CLI is installed.
- **Codex**
  - Parses `%CODEX_HOME%` / `~\.codex\sessions\**\*.jsonl` and `archived_sessions\**\*.jsonl`.
  - Extracts `rate_limits` (`primary` 5-hour and `secondary` weekly `% left` + reset countdowns) alongside token breakdowns.
- **Timeframe Filters & Auto-Refresh**
  - Switch between `Today`, `7 Days`, `30 Days`, and `All Time`, with 30-second local log polling and 5-minute Claude Browser sync.

## Build

Requires the **.NET 8 Desktop SDK** (`net8.0-windows`):

```powershell
dotnet restore
dotnet publish -c Release -o dist
```
