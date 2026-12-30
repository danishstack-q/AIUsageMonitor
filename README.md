# AI Usage Monitor

A native Windows 11 (.NET 8 WPF) desktop application that tracks token consumption, burn-rate ETA, and live quota limits across **Claude**, **Gemini (Antigravity)**, and **ChatGPT (Codex)**.

## Features

- **Native Windows 11 UI & High-DPI Support**
  - Dark Windows 11 title bar & Fluent controls (`Segoe UI Variable`, `PerMonitorV2` DPI awareness, WCAG AA accessible contrast, keyboard navigation, and `F5` / `Ctrl+R` refresh).
  - Responsive 3-card dashboard (`3`, `2`, or `1` column adaptive layout) with loading indicators and semantic warning/error banners.
- **Per-Provider Analytics & Charts**
  - **Est. Hours Left** at current burn rate, **This Session** (5-hour rolling window tokens), and **This Week** (7-day tokens).
  - **Hourly (5h) Usage Left** & **Weekly Usage Left** progress bars with reset countdowns.
  - **24-Hour Hourly Token Activity** bar chart and **Weekly Share** pie chart per provider.
- **Provider Integrations**
  - **Claude:** Reads `%CLAUDE_CONFIG_DIR%` / `~\.claude\.credentials.json` + `.claude.json` and queries `https://api.anthropic.com/api/oauth/usage` with 5-minute auto-sync (preserving cached readings on HTTP `429`), plus one-click **Connect** / **Reconnect** / **Sign Out** via `claude auth`. Parses `projects\**\*.jsonl` with `stats-cache.json` fallback.
  - **Gemini (Antigravity):** Parses local transcripts in `~\.gemini\antigravity\brain\**\transcript.jsonl` and saved `.pb` conversations, and queries `agy usage --json` when `agy` CLI is installed.
  - **ChatGPT (Codex):** Reads `%CODEX_HOME%` / `~\.codex\auth.json` and queries `https://chatgpt.com/backend-api/wham/usage` with one-click **Connect** / **Reconnect** / **Sign Out** via `codex`, plus local `sessions\**\*.jsonl` and `archived_sessions\**\*.jsonl` parsing.

## Prerequisites

- **Windows 10 / Windows 11 (x64)**
- **.NET 8 Desktop SDK / Runtime (`net8.0-windows`)**

## Build, Test & Publish

```powershell
dotnet restore AIUsageMonitor.sln
dotnet test AIUsageMonitor.sln -c Release --no-restore
dotnet publish AIUsageMonitor.csproj -c Release -o dist --no-restore
```

Or run the build script:

```powershell
.\scripts\build.ps1
```

Publishing produces a standalone single-file executable at `dist\AIUsageMonitor.exe` that can be copied and launched from any folder (such as `Downloads` or Desktop).

## Project Structure

- `Controls/` — Custom Fluent-styled WPF cards, vector brand logos, 24h bar chart, pie chart, and OAuth code dialog
- `Models/` — Domain models for token usage, hourly buckets, and quota windows
- `Services/` — Local session log detectors, OAuth quota sync services, and Windows 11 DWM backdrop helper
- `Styles/` — Shared Fluent dark theme resources, buttons, toggle switches, scrollbars, and focus rings
- `ViewModels/` — Card and dashboard view models managing refresh cadence and loading/error/empty states
- `tests/AIUsageMonitor.Tests/` — Isolated xUnit unit tests for parsers, OAuth payload mapping, ETA math, and view-model states

## License

[MIT](LICENSE)
