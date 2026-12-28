# AI Usage Monitor

A lightweight Windows (.NET 8 WPF) desktop application that detects and displays usage for **Claude**, **Antigravity**, and **Codex**.

## Features

- **Claude**
  - Connects directly via your **Claude Code OAuth** account (`%CLAUDE_CONFIG_DIR%` / `~\.claude\.credentials.json`) — automatically detects an existing login or lets you click **Connect Claude** (`claude auth login`) right from the Claude card without any embedded browser.
  - Queries `https://api.anthropic.com/api/oauth/usage` with your OAuth token to display live **Current Session (5h)**, **Weekly (All Models)**, model-scoped, and extra-usage `% limits left` with reset countdowns and 5-minute auto-sync (preserving cached readings on `429` rate limits).
  - Parses local session logs in `%CLAUDE_CONFIG_DIR%` / `~\.claude\projects\**\*.jsonl` (deduplicating streaming message chunks) with `stats-cache.json` fallback.
- **Antigravity**
  - Parses local transcripts in `~\.gemini\antigravity\brain\**\transcript.jsonl` and counts saved `.pb` conversations.
  - Automatically queries `agy usage --json` if the `agy` CLI is installed.
- **Codex**
  - Parses `%CODEX_HOME%` / `~\.codex\sessions\**\*.jsonl` and `archived_sessions\**\*.jsonl`.
  - Extracts `rate_limits` (`primary` 5-hour and `secondary` weekly `% left` + reset countdowns) alongside token breakdowns.
- **Timeframe Filters & Auto-Refresh**
  - Switch between `Today`, `7 Days`, `30 Days`, and `All Time`, with 30-second local log polling and 5-minute Claude OAuth quota sync.

## Build

Requires the **.NET 8 Desktop SDK** (`net8.0-windows`):

```powershell
dotnet restore
dotnet publish -c Release -o dist
```
