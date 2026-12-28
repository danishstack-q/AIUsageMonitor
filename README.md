# AI Usage Monitor

A lightweight Windows (.NET 8 WPF) desktop application that tracks usage, burn rate, and quota limits across **Claude**, **Gemini (Antigravity)**, and **ChatGPT (Codex)**.

## Features

- **Separate Per-Provider Dashboard Cards**
  - **Estimated Hours Left** at current burn rate, **Tokens Spent This Session** (5h window), and **Tokens Spent This Week** (7d).
  - **Hourly (5h) Usage Left** and **Weekly Usage Left** meter bars with reset countdowns.
  - **24-Hour Hourly Token Activity** bar chart and **Weekly Share** pie chart on every card.
- **Claude**
  - Connects via **Claude Code OAuth** (`%CLAUDE_CONFIG_DIR%` / `~\.claude\.credentials.json`) with one-click **Connect** / **Reconnect** / **Sign Out** (`claude auth login` / `claude auth logout`).
  - Queries `https://api.anthropic.com/api/oauth/usage` directly (5-minute auto-sync, preserving cached readings on `429` rate limits).
  - Parses local session logs in `~\.claude\projects\**\*.jsonl` with `stats-cache.json` fallback.
- **Gemini (Antigravity)**
  - Parses local transcripts in `~\.gemini\antigravity\brain\**\transcript.jsonl` and counts saved `.pb` conversations.
  - Automatically queries `agy usage --json` if the `agy` CLI is installed.
- **ChatGPT (Codex)**
  - Connects via **Codex / ChatGPT OAuth** (`%CODEX_HOME%` / `~\.codex\auth.json`) to query `https://chatgpt.com/backend-api/wham/usage`, with local `rate_limits` fallback from `sessions\**\*.jsonl` and `archived_sessions\**\*.jsonl`.

## Build

Requires the **.NET 8 Desktop SDK** (`net8.0-windows`):

```powershell
dotnet restore
dotnet publish -c Release -o dist
```

Produces a single-file `dist\AIUsageMonitor.exe` that can be copied anywhere.
