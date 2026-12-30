# Contributing to AI Usage Monitor

Contributions are welcome.

## Development Setup

- Windows 10 or Windows 11 (x64)
- [.NET 8 Desktop SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (`net8.0-windows`)

## Building and Testing

```powershell
dotnet restore AIUsageMonitor.sln
dotnet test AIUsageMonitor.sln -c Release
dotnet publish AIUsageMonitor.csproj -c Release -o dist
```

Or run the helper script:

```powershell
.\scripts\build.ps1
```

## Guidelines

- Keep changes scoped, well-formatted (see `.editorconfig`), and covered by unit tests in `tests/AIUsageMonitor.Tests`.
- Never commit API tokens, OAuth credentials (`.credentials.json`, `auth.json`), or personal session logs.
- Use standard git author attribution matching your GitHub account.
