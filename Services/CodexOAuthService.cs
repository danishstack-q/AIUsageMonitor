using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AIUsageMonitor.Models;

namespace AIUsageMonitor.Services;

public sealed record CodexAccountSnapshot(
    bool IsConnected,
    string? AccessToken,
    string? AccountId,
    string? TokenFingerprint,
    bool HasCli,
    string? CliPath,
    string CodexHome);

public sealed record CodexQuotaSyncResult(
    bool IsConnected,
    bool NeedsReconnect,
    bool IsRateLimited,
    DateTimeOffset? RetryAfterUtc,
    DateTimeOffset? FetchedAtUtc,
    string StatusMessage,
    string? AccountSummary,
    List<QuotaWindowInfo> Windows);

public sealed class CodexOAuthService
{
    private static readonly Uri UsageEndpoint = new("https://chatgpt.com/backend-api/wham/usage");

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    public static string GetCodexHome()
    {
        var codexHome = Environment.GetEnvironmentVariable("CODEX_HOME");
        if (!string.IsNullOrWhiteSpace(codexHome))
            return Path.GetFullPath(Environment.ExpandEnvironmentVariables(codexHome.Trim()));

        var userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(userHome, ".codex");
    }

    public static string? FindCodexCliPath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roamingAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        var candidates = new[]
        {
            Path.Combine(localAppData, "Programs", "OpenAI", "Codex", "bin", "codex.exe"),
            Path.Combine(roamingAppData, "npm", "codex.cmd"),
            Path.Combine(localAppData, "codex", "codex.exe")
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
                return candidate;
        }

        return UsageHelpers.FindOnPath("codex.exe", "codex.cmd", "codex");
    }

    public static CodexAccountSnapshot ReadAccountSnapshot()
    {
        var codexHome = GetCodexHome();
        var cliPath = FindCodexCliPath();

        string? accessToken = null;
        string? accountId = null;

        var authPath = Path.Combine(codexHome, "auth.json");
        if (File.Exists(authPath))
        {
            try
            {
                using var fs = new FileStream(authPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var doc = JsonDocument.Parse(fs);
                if (doc.RootElement.TryGetProperty("tokens", out var tokens) &&
                    tokens.ValueKind == JsonValueKind.Object)
                {
                    accessToken = UsageHelpers.GetString(tokens, "access_token")?.Trim();
                    accountId = UsageHelpers.GetString(tokens, "account_id")?.Trim();
                }
            }
            catch
            {
                // Ignore unreadable auth file
            }
        }

        bool isConnected = !string.IsNullOrWhiteSpace(accessToken);
        string? fingerprint = isConnected ? ComputeFingerprint(accessToken!) : null;

        return new CodexAccountSnapshot(
            IsConnected: isConnected,
            AccessToken: accessToken,
            AccountId: string.IsNullOrWhiteSpace(accountId) ? null : accountId,
            TokenFingerprint: fingerprint,
            HasCli: cliPath is not null,
            CliPath: cliPath,
            CodexHome: codexHome);
    }

    public async Task<CodexQuotaSyncResult> FetchUsageAsync(
        CodexAccountSnapshot account,
        CancellationToken ct = default)
    {
        if (!account.IsConnected || string.IsNullOrWhiteSpace(account.AccessToken))
        {
            return new CodexQuotaSyncResult(
                IsConnected: false,
                NeedsReconnect: true,
                IsRateLimited: false,
                RetryAfterUtc: null,
                FetchedAtUtc: null,
                StatusMessage: "Connect your ChatGPT / Codex account for live 5h & weekly % limits.",
                AccountSummary: null,
                Windows: new());
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, UsageEndpoint);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", account.AccessToken);
            req.Headers.TryAddWithoutValidation("OpenAI-Beta", "codex-1");
            req.Headers.TryAddWithoutValidation("Originator", "Codex Desktop");
            if (!string.IsNullOrWhiteSpace(account.AccountId))
                req.Headers.TryAddWithoutValidation("Chatgpt-Account-Id", account.AccountId);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var resp = await Http.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);

            if (resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden)
            {
                return new CodexQuotaSyncResult(
                    IsConnected: true,
                    NeedsReconnect: true,
                    IsRateLimited: false,
                    RetryAfterUtc: null,
                    FetchedAtUtc: null,
                    StatusMessage: "ChatGPT session expired — click Reconnect or run a Codex session.",
                    AccountSummary: null,
                    Windows: new());
            }

            if ((int)resp.StatusCode == 429)
            {
                var retry = resp.Headers.RetryAfter?.Delta is { } d && d.TotalSeconds > 0
                    ? DateTimeOffset.UtcNow.Add(d)
                    : DateTimeOffset.UtcNow.AddMinutes(2);

                return new CodexQuotaSyncResult(
                    IsConnected: true,
                    NeedsReconnect: false,
                    IsRateLimited: true,
                    RetryAfterUtc: retry,
                    FetchedAtUtc: null,
                    StatusMessage: $"Rate limited (429) — retrying at {retry.ToLocalTime():h:mm:ss tt}.",
                    AccountSummary: null,
                    Windows: new());
            }

            if (!resp.IsSuccessStatusCode)
            {
                return new CodexQuotaSyncResult(
                    IsConnected: true,
                    NeedsReconnect: false,
                    IsRateLimited: false,
                    RetryAfterUtc: null,
                    FetchedAtUtc: null,
                    StatusMessage: $"ChatGPT usage check failed (HTTP {(int)resp.StatusCode}).",
                    AccountSummary: null,
                    Windows: new());
            }

            return ParseUsageResponse(body);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new CodexQuotaSyncResult(
                IsConnected: true,
                NeedsReconnect: false,
                IsRateLimited: false,
                RetryAfterUtc: null,
                FetchedAtUtc: null,
                StatusMessage: $"ChatGPT usage sync failed: {ex.Message}",
                AccountSummary: null,
                Windows: new());
        }
    }

    public static CodexQuotaSyncResult ParseUsageResponse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var windows = new List<QuotaWindowInfo>();

        var email = UsageHelpers.GetString(root, "email");
        var plan = UsageHelpers.GetString(root, "plan_type");

        if (root.TryGetProperty("rate_limit", out var rl) && rl.ValueKind == JsonValueKind.Object)
        {
            TryAddWindow(rl, "primary_window", "Hourly (5h) Limit", 5.0, isSession: true, isWeekly: false, windows);
            TryAddWindow(rl, "secondary_window", "Weekly Limit", 168.0, isSession: false, isWeekly: true, windows);
        }

        string? summary = null;
        var planNice = string.IsNullOrWhiteSpace(plan)
            ? null
            : char.ToUpperInvariant(plan[0]) + plan[1..];
        if (!string.IsNullOrWhiteSpace(email) && !string.IsNullOrWhiteSpace(planNice))
            summary = $"{email} · {planNice}";
        else if (!string.IsNullOrWhiteSpace(email))
            summary = email;
        else if (!string.IsNullOrWhiteSpace(planNice))
            summary = $"Plan: {planNice}";

        return new CodexQuotaSyncResult(
            IsConnected: true,
            NeedsReconnect: false,
            IsRateLimited: false,
            RetryAfterUtc: null,
            FetchedAtUtc: DateTimeOffset.UtcNow,
            StatusMessage: $"Synced via ChatGPT OAuth at {DateTimeOffset.Now:h:mm tt}",
            AccountSummary: summary,
            Windows: windows);
    }

    public async Task<bool> InstallCliAsync(CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"$env:CODEX_NON_INTERACTIVE='1'; irm https://chatgpt.com/codex/install.ps1 | iex\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        using var proc = Process.Start(psi);
        if (proc is null)
            return false;

        using var reg = ct.Register(() =>
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
        });

        await proc.WaitForExitAsync(ct);
        return proc.ExitCode == 0 && FindCodexCliPath() is not null;
    }

    public async Task<(bool Success, string Message)> ConnectAsync(string cliPath, CancellationToken ct)
    {
        var isCmd = cliPath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
                    cliPath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);

        var psi = new ProcessStartInfo
        {
            FileName = isCmd ? "cmd.exe" : cliPath,
            Arguments = isCmd ? $"/d /c \"\"{cliPath}\" login\"" : "login",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        var codexHome = Environment.GetEnvironmentVariable("CODEX_HOME");
        if (!string.IsNullOrWhiteSpace(codexHome))
            psi.Environment["CODEX_HOME"] = codexHome;

        using var proc = Process.Start(psi);
        if (proc is null)
            return (false, "Could not start Codex CLI sign-in.");

        using var reg = ct.Register(() =>
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
        });

        var errTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);

        var snap = ReadAccountSnapshot();
        if (proc.ExitCode == 0 && snap.IsConnected)
            return (true, "Connected ChatGPT / Codex account.");

        var err = (await errTask).Trim();
        return snap.IsConnected
            ? (true, "Connected ChatGPT / Codex account.")
            : (false, string.IsNullOrWhiteSpace(err) ? "ChatGPT sign-in did not complete." : err);
    }

    public async Task<bool> DisconnectAsync(CancellationToken ct = default)
    {
        var cliPath = FindCodexCliPath();
        if (cliPath is not null)
        {
            try
            {
                var isCmd = cliPath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
                            cliPath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);
                var psi = new ProcessStartInfo
                {
                    FileName = isCmd ? "cmd.exe" : cliPath,
                    Arguments = isCmd ? $"/d /c \"\"{cliPath}\" logout\"" : "logout",
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var proc = Process.Start(psi);
                if (proc is not null)
                    await proc.WaitForExitAsync(ct);
            }
            catch
            {
                // Fallback below
            }
        }

        var authPath = Path.Combine(GetCodexHome(), "auth.json");
        if (File.Exists(authPath))
        {
            try { File.Delete(authPath); } catch { return false; }
        }
        return true;
    }

    private static void TryAddWindow(
        JsonElement rl,
        string propName,
        string label,
        double defaultDurationHours,
        bool isSession,
        bool isWeekly,
        List<QuotaWindowInfo> windows)
    {
        if (!rl.TryGetProperty(propName, out var win) || win.ValueKind != JsonValueKind.Object)
            return;

        if (!win.TryGetProperty("used_percent", out var usedProp) || usedProp.ValueKind != JsonValueKind.Number)
            return;

        double left = Math.Clamp(100.0 - usedProp.GetDouble(), 0, 100);
        var resetTs = UsageHelpers.ParseTimestamp(win, "reset_at");
        if (!resetTs.HasValue &&
            win.TryGetProperty("reset_after_seconds", out var afterProp) &&
            afterProp.ValueKind == JsonValueKind.Number &&
            afterProp.TryGetDouble(out var afterSec) &&
            afterSec > 0)
        {
            resetTs = DateTimeOffset.UtcNow.AddSeconds(afterSec);
        }

        double durationHours = defaultDurationHours;
        if (win.TryGetProperty("limit_window_seconds", out var durProp) &&
            durProp.ValueKind == JsonValueKind.Number &&
            durProp.TryGetDouble(out var durSec) &&
            durSec > 0)
        {
            durationHours = durSec / 3600.0;
        }

        windows.Add(new QuotaWindowInfo
        {
            Label = label,
            PercentLeft = left,
            ResetText = UsageHelpers.FormatResetCountdown(resetTs),
            ResetsAtUtc = resetTs,
            WindowDurationHours = durationHours,
            IsSessionWindow = isSession,
            IsWeeklyWindow = isWeekly
        });
    }

    private static string ComputeFingerprint(string token)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(bytes);
    }
}
