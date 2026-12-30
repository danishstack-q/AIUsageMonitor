using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AIUsageMonitor.Models;

namespace AIUsageMonitor.Services;

public sealed record ClaudeAccountSnapshot(
    bool IsConnected,
    string? AccessToken,
    string? TokenFingerprint,
    string? Email,
    string? OrganizationName,
    string? SubscriptionType,
    string? PlanLabel,
    DateTimeOffset? ExpiresAtUtc,
    bool HasCli,
    string? CliPath,
    string ConfigDir)
{
    public string? AccountSummary
    {
        get
        {
            if (!IsConnected)
                return null;

            if (!string.IsNullOrWhiteSpace(Email) && !string.IsNullOrWhiteSpace(PlanLabel))
                return $"{Email} · {PlanLabel}";
            if (!string.IsNullOrWhiteSpace(Email))
                return Email;
            if (!string.IsNullOrWhiteSpace(PlanLabel))
                return $"Plan: {PlanLabel}";
            return "Claude account connected";
        }
    }
}

public sealed record ClaudeQuotaSyncResult(
    bool IsConnected,
    bool NeedsReconnect,
    bool IsRateLimited,
    DateTimeOffset? RetryAfterUtc,
    DateTimeOffset? FetchedAtUtc,
    string StatusMessage,
    string? AccountSummary,
    List<QuotaWindowInfo> Windows);

public sealed partial class ClaudeOAuthService
{
    private static readonly Uri UsageEndpoint = new("https://api.anthropic.com/api/oauth/usage");
    private const string AnthropicBetaHeader = "oauth-2025-04-20";
    private const string FallbackClaudeVersion = "2.1.358";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    private string? _cachedCliVersion;

    public static string GetConfigDir()
    {
        var envDir = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        if (!string.IsNullOrWhiteSpace(envDir))
            return Path.GetFullPath(Environment.ExpandEnvironmentVariables(envDir.Trim()));

        var userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(userHome, ".claude");
    }

    public static string GetAccountConfigPath(string configDir, bool isOverrideDir = false)
    {
        var envDir = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        if (isOverrideDir || !string.IsNullOrWhiteSpace(envDir))
            return Path.Combine(configDir, ".claude.json");

        var userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(userHome, ".claude.json");
    }

    public static string? FindClaudeCliPath()
    {
        var userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roamingAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        var candidates = new[]
        {
            Path.Combine(userHome, ".local", "bin", "claude.exe"),
            Path.Combine(roamingAppData, "npm", "node_modules", "@anthropic-ai", "claude-code", "bin", "claude.exe"),
            Path.Combine(roamingAppData, "npm", "claude.cmd"),
            Path.Combine(localAppData, "Programs", "claude", "claude.exe")
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
                return candidate;
        }

        return UsageHelpers.FindOnPath("claude.exe", "claude.cmd", "claude");
    }

    public static ClaudeAccountSnapshot ReadAccountSnapshot(string? overrideConfigDir = null)
    {
        bool isOverride = !string.IsNullOrWhiteSpace(overrideConfigDir);
        var configDir = isOverride ? Path.GetFullPath(overrideConfigDir!) : GetConfigDir();
        var cliPath = FindClaudeCliPath();
        bool hasCli = cliPath is not null;

        string? accessToken = null;
        string? subscriptionType = null;
        DateTimeOffset? expiresAtUtc = null;

        var credsPath = Path.Combine(configDir, ".credentials.json");
        if (File.Exists(credsPath))
        {
            try
            {
                using var fs = new FileStream(credsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var doc = JsonDocument.Parse(fs);
                if (doc.RootElement.TryGetProperty("claudeAiOauth", out var oauth) &&
                    oauth.ValueKind == JsonValueKind.Object)
                {
                    accessToken = UsageHelpers.GetString(oauth, "accessToken")?.Trim();
                    subscriptionType = UsageHelpers.GetString(oauth, "subscriptionType")?.Trim();
                    expiresAtUtc = UsageHelpers.ParseTimestamp(oauth, "expiresAt");
                }
            }
            catch
            {
                // Ignore unreadable credentials file
            }
        }

        string? email = null;
        string? orgName = null;
        var accountConfigPath = GetAccountConfigPath(configDir, isOverride);
        if (File.Exists(accountConfigPath))
        {
            try
            {
                using var fs = new FileStream(accountConfigPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var doc = JsonDocument.Parse(fs);
                if (doc.RootElement.TryGetProperty("oauthAccount", out var account) &&
                    account.ValueKind == JsonValueKind.Object)
                {
                    email = UsageHelpers.GetString(account, "emailAddress")?.Trim();
                    orgName = UsageHelpers.GetString(account, "organizationName")?.Trim();
                }
            }
            catch
            {
                // Ignore unreadable account config
            }
        }

        bool isConnected = !string.IsNullOrWhiteSpace(accessToken);
        string? fingerprint = isConnected ? ComputeFingerprint(accessToken!) : null;

        return new ClaudeAccountSnapshot(
            IsConnected: isConnected,
            AccessToken: accessToken,
            TokenFingerprint: fingerprint,
            Email: string.IsNullOrWhiteSpace(email) ? null : email,
            OrganizationName: string.IsNullOrWhiteSpace(orgName) ? null : orgName,
            SubscriptionType: string.IsNullOrWhiteSpace(subscriptionType) ? null : subscriptionType,
            PlanLabel: FormatSubscriptionLabel(subscriptionType),
            ExpiresAtUtc: expiresAtUtc,
            HasCli: hasCli,
            CliPath: cliPath,
            ConfigDir: configDir);
    }

    public async Task<ClaudeQuotaSyncResult> FetchUsageAsync(
        ClaudeAccountSnapshot account,
        CancellationToken ct = default)
    {
        if (!account.IsConnected || string.IsNullOrWhiteSpace(account.AccessToken))
        {
            return new ClaudeQuotaSyncResult(
                IsConnected: false,
                NeedsReconnect: true,
                IsRateLimited: false,
                RetryAfterUtc: null,
                FetchedAtUtc: null,
                StatusMessage: "Connect your Claude account above to display live 5h & weekly % limits left.",
                AccountSummary: null,
                Windows: new());
        }

        try
        {
            var version = await GetClaudeVersionAsync(account.CliPath, ct);

            using var req = new HttpRequestMessage(HttpMethod.Get, UsageEndpoint);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", account.AccessToken);
            req.Headers.TryAddWithoutValidation("anthropic-beta", AnthropicBetaHeader);
            req.Headers.TryAddWithoutValidation("User-Agent", $"claude-code/{version}");
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var resp = await Http.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);

            if (resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden)
            {
                return new ClaudeQuotaSyncResult(
                    IsConnected: true,
                    NeedsReconnect: true,
                    IsRateLimited: false,
                    RetryAfterUtc: null,
                    FetchedAtUtc: null,
                    StatusMessage: "Claude OAuth token expired or unauthorized — click Reconnect.",
                    AccountSummary: account.AccountSummary,
                    Windows: new());
            }

            if ((int)resp.StatusCode == 429)
            {
                var retryAfter = ParseRetryAfter(resp);
                return new ClaudeQuotaSyncResult(
                    IsConnected: true,
                    NeedsReconnect: false,
                    IsRateLimited: true,
                    RetryAfterUtc: retryAfter,
                    FetchedAtUtc: null,
                    StatusMessage: $"Anthropic rate-limited usage check (429) — retrying at {retryAfter.ToLocalTime():h:mm:ss tt}.",
                    AccountSummary: account.AccountSummary,
                    Windows: new());
            }

            if (!resp.IsSuccessStatusCode)
            {
                return new ClaudeQuotaSyncResult(
                    IsConnected: true,
                    NeedsReconnect: false,
                    IsRateLimited: false,
                    RetryAfterUtc: null,
                    FetchedAtUtc: null,
                    StatusMessage: $"Claude OAuth usage check failed (HTTP {(int)resp.StatusCode}).",
                    AccountSummary: account.AccountSummary,
                    Windows: new());
            }

            return ParseUsageResponse(body, account);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ClaudeQuotaSyncResult(
                IsConnected: true,
                NeedsReconnect: false,
                IsRateLimited: false,
                RetryAfterUtc: null,
                FetchedAtUtc: null,
                StatusMessage: $"Claude OAuth sync failed: {ex.Message}",
                AccountSummary: account.AccountSummary,
                Windows: new());
        }
    }

    public static ClaudeQuotaSyncResult ParseUsageResponse(string json, ClaudeAccountSnapshot account)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var windows = new List<QuotaWindowInfo>();

        TryAddWindow(root, "five_hour", "Hourly (5h) Limit", 5.0, isSession: true, isWeekly: false, windows);
        TryAddWindow(root, "seven_day", "Weekly Limit", 168.0, isSession: false, isWeekly: true, windows);
        TryAddWindow(root, "seven_day_sonnet", "Weekly (Sonnet)", 168.0, isSession: false, isWeekly: false, windows);
        TryAddWindow(root, "seven_day_opus", "Weekly (Opus)", 168.0, isSession: false, isWeekly: false, windows);
        TryAddWindow(root, "seven_day_cowork", "Weekly (Cowork)", 168.0, isSession: false, isWeekly: false, windows);
        TryAddWindow(root, "seven_day_oauth_apps", "Weekly (OAuth Apps)", 168.0, isSession: false, isWeekly: false, windows);

        if (root.TryGetProperty("limits", out var limits) && limits.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in limits.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object)
                    continue;

                var kind = UsageHelpers.GetString(entry, "kind");
                if (!string.Equals(kind, "weekly_scoped", StringComparison.OrdinalIgnoreCase))
                    continue;

                var displayName = entry.TryGetProperty("scope", out var scope) &&
                                  scope.ValueKind == JsonValueKind.Object &&
                                  scope.TryGetProperty("model", out var model) &&
                                  model.ValueKind == JsonValueKind.Object
                    ? UsageHelpers.GetString(model, "display_name")
                    : null;

                if (string.IsNullOrWhiteSpace(displayName))
                    continue;

                var pct = TryGetDouble(entry, "percent_precise") ?? TryGetDouble(entry, "percent");
                if (!pct.HasValue)
                    continue;

                var resetTs = UsageHelpers.ParseTimestamp(entry, "resets_at");
                var label = $"Weekly ({displayName})";
                if (!windows.Any(w => string.Equals(w.Label, label, StringComparison.OrdinalIgnoreCase)))
                {
                    windows.Add(new QuotaWindowInfo
                    {
                        Label = label,
                        PercentLeft = Math.Clamp(100.0 - pct.Value, 0, 100),
                        ResetText = UsageHelpers.FormatResetCountdown(resetTs),
                        ResetsAtUtc = resetTs,
                        WindowDurationHours = 168.0
                    });
                }
            }
        }

        TryAddSpendWindow(root, windows);

        var breakdownSummary = TryReadBreakdownSummary(root);
        var now = DateTimeOffset.Now;
        var status = windows.Count > 0
            ? string.IsNullOrWhiteSpace(breakdownSummary)
                ? $"Synced via Claude OAuth at {now:h:mm tt}"
                : $"Synced via Claude OAuth at {now:h:mm tt} · {breakdownSummary}"
            : "Connected to Claude, but no rate-limit windows were returned for this account.";

        return new ClaudeQuotaSyncResult(
            IsConnected: true,
            NeedsReconnect: false,
            IsRateLimited: false,
            RetryAfterUtc: null,
            FetchedAtUtc: DateTimeOffset.UtcNow,
            StatusMessage: status,
            AccountSummary: account.AccountSummary,
            Windows: windows);
    }

    public async Task<bool> InstallCliAsync(IProgress<string>? status, CancellationToken ct)
    {
        status?.Report("Installing Claude Code CLI (claude.ai/install.ps1)...");

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"irm https://claude.ai/install.ps1 | iex\"",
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
        return proc.ExitCode == 0 && FindClaudeCliPath() is not null;
    }

    public async Task<(bool Success, string Message)> ConnectAsync(
        string cliPath,
        IProgress<string>? status,
        Func<string?, Task<string?>>? promptCodeAsync,
        CancellationToken ct)
    {
        status?.Report("Opening browser to sign in with Claude...");

        using var proc = StartClaudeProcess(cliPath, "auth login --claudeai", redirectStdio: true);
        if (proc is null)
            return (false, "Could not launch Claude CLI sign-in.");

        using var reg = ct.Register(() =>
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
        });

        string? signInUrl = null;
        bool promptedForCode = false;
        var outputLines = new List<string>();
        var syncLock = new object();

        var stdoutTask = Task.Run(async () =>
        {
            while (!proc.StandardOutput.EndOfStream)
            {
                var line = await proc.StandardOutput.ReadLineAsync(ct);
                if (line is null)
                    break;

                var clean = AnsiEscapeRegex().Replace(line, "");
                var urlMatch = HttpsUrlRegex().Match(clean);
                if (urlMatch.Success)
                    signInUrl = urlMatch.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', '>', ']', '"', '\'');

                lock (syncLock)
                {
                    outputLines.Add(clean);
                }
            }
        }, ct);

        var stderrTask = proc.StandardError.ReadToEndAsync(ct);

        // Poll briefly for "Paste code" only if localhost callback hasn't completed login
        var waitExitTask = proc.WaitForExitAsync(ct);
        while (!waitExitTask.IsCompleted)
        {
            var finished = await Task.WhenAny(waitExitTask, Task.Delay(1500, ct));
            if (finished == waitExitTask)
                break;

            bool needsCode;
            lock (syncLock)
            {
                needsCode = !promptedForCode &&
                            outputLines.Any(l => l.Contains("Paste code", StringComparison.OrdinalIgnoreCase)) &&
                            signInUrl is not null &&
                            !UsesLoopbackCallback(signInUrl);
            }

            if (needsCode && promptCodeAsync is not null)
            {
                promptedForCode = true;
                status?.Report("Paste the sign-in code from claude.ai...");
                var code = await promptCodeAsync(signInUrl);
                if (string.IsNullOrWhiteSpace(code))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    return (false, "Claude sign-in cancelled.");
                }

                await proc.StandardInput.WriteLineAsync(code.Trim());
                await proc.StandardInput.FlushAsync(ct);
            }
        }

        await Task.WhenAll(waitExitTask, stdoutTask, stderrTask);

        if (ct.IsCancellationRequested)
            return (false, "Claude sign-in cancelled.");

        var snapshot = ReadAccountSnapshot();
        if (proc.ExitCode == 0 && snapshot.IsConnected)
            return (true, $"Connected {snapshot.AccountSummary ?? "Claude account"}.");

        var errText = (await stderrTask).Trim();
        if (!string.IsNullOrWhiteSpace(errText))
            return (false, $"Claude sign-in failed: {errText}");

        return snapshot.IsConnected
            ? (true, $"Connected {snapshot.AccountSummary ?? "Claude account"}.")
            : (false, "Claude sign-in did not complete.");
    }

    public async Task<bool> DisconnectAsync(CancellationToken ct = default)
    {
        var cliPath = FindClaudeCliPath();
        if (cliPath is not null)
        {
            try
            {
                using var proc = StartClaudeProcess(cliPath, "auth logout", redirectStdio: true);
                if (proc is not null)
                {
                    await proc.WaitForExitAsync(ct);
                    if (!ReadAccountSnapshot().IsConnected)
                        return true;
                }
            }
            catch
            {
                // Fallback to direct credentials cleanup below
            }
        }

        var credsPath = Path.Combine(GetConfigDir(), ".credentials.json");
        if (File.Exists(credsPath))
        {
            try
            {
                File.Delete(credsPath);
                return true;
            }
            catch
            {
                return false;
            }
        }

        return true;
    }

    private async Task<string> GetClaudeVersionAsync(string? cliPath, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(_cachedCliVersion))
            return _cachedCliVersion;

        if (string.IsNullOrWhiteSpace(cliPath))
            return FallbackClaudeVersion;

        try
        {
            using var proc = StartClaudeProcess(cliPath, "--version", redirectStdio: true);
            if (proc is null)
                return FallbackClaudeVersion;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));

            var output = await proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            await proc.WaitForExitAsync(timeoutCts.Token);

            var m = SemVerRegex().Match(output);
            if (m.Success)
            {
                _cachedCliVersion = m.Value;
                return _cachedCliVersion;
            }
        }
        catch
        {
            // Fallback to pinned known-good Claude Code version
        }

        return FallbackClaudeVersion;
    }

    private static Process? StartClaudeProcess(string cliPath, string args, bool redirectStdio)
    {
        var isCmd = cliPath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
                    cliPath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);

        var psi = new ProcessStartInfo
        {
            FileName = isCmd ? "cmd.exe" : cliPath,
            Arguments = isCmd ? $"/d /c \"\"{cliPath}\" {args}\"" : args,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = redirectStdio,
            RedirectStandardError = redirectStdio,
            RedirectStandardInput = redirectStdio
        };

        var configDir = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        if (!string.IsNullOrWhiteSpace(configDir))
            psi.Environment["CLAUDE_CONFIG_DIR"] = configDir;

        return Process.Start(psi);
    }

    private static void TryAddWindow(
        JsonElement root,
        string propName,
        string label,
        double durationHours,
        bool isSession,
        bool isWeekly,
        List<QuotaWindowInfo> windows)
    {
        if (!root.TryGetProperty(propName, out var win) || win.ValueKind != JsonValueKind.Object)
            return;

        var usedPct = TryGetDouble(win, "utilization_precise") ?? TryGetDouble(win, "utilization");
        if (!usedPct.HasValue)
            return;

        var resetTs = UsageHelpers.ParseTimestamp(win, "resets_at");
        windows.Add(new QuotaWindowInfo
        {
            Label = label,
            PercentLeft = Math.Clamp(100.0 - usedPct.Value, 0, 100),
            ResetText = UsageHelpers.FormatResetCountdown(resetTs),
            ResetsAtUtc = resetTs,
            WindowDurationHours = durationHours,
            IsSessionWindow = isSession,
            IsWeeklyWindow = isWeekly
        });
    }

    private static void TryAddSpendWindow(JsonElement root, List<QuotaWindowInfo> windows)
    {
        if (root.TryGetProperty("spend", out var spend) &&
            spend.ValueKind == JsonValueKind.Object &&
            spend.TryGetProperty("enabled", out var enabledEl) &&
            enabledEl.ValueKind == JsonValueKind.True)
        {
            if (spend.TryGetProperty("used", out var usedEl) &&
                spend.TryGetProperty("limit", out var limitEl) &&
                usedEl.ValueKind == JsonValueKind.Object &&
                limitEl.ValueKind == JsonValueKind.Object)
            {
                var usedMinor = TryGetDouble(usedEl, "amount_minor");
                var limitMinor = TryGetDouble(limitEl, "amount_minor");
                var exp = (int)(TryGetDouble(limitEl, "exponent") ?? 2);
                var currency = UsageHelpers.GetString(limitEl, "currency") ?? "USD";

                if (usedMinor.HasValue && limitMinor.HasValue && limitMinor.Value > 0)
                {
                    var usedPct = Math.Clamp((usedMinor.Value / limitMinor.Value) * 100.0, 0, 100);
                    var scale = Math.Pow(10, exp);
                    var resetText = string.Equals(currency, "USD", StringComparison.OrdinalIgnoreCase)
                        ? $"${usedMinor.Value / scale:0.00} / ${limitMinor.Value / scale:0.00} used"
                        : $"{usedMinor.Value / scale:0.00} / {limitMinor.Value / scale:0.00} {currency} used";

                    windows.Add(new QuotaWindowInfo
                    {
                        Label = "Monthly Spend",
                        PercentLeft = Math.Clamp(100.0 - usedPct, 0, 100),
                        ResetText = resetText
                    });
                    return;
                }
            }
        }

        if (root.TryGetProperty("extra_usage", out var extra) &&
            extra.ValueKind == JsonValueKind.Object &&
            extra.TryGetProperty("is_enabled", out var extraEnabled) &&
            extraEnabled.ValueKind == JsonValueKind.True)
        {
            var used = TryGetDouble(extra, "used_credits");
            var limit = TryGetDouble(extra, "monthly_limit");
            var util = used.HasValue && limit.HasValue && limit.Value > 0
                ? (used.Value / limit.Value) * 100.0
                : TryGetDouble(extra, "utilization");

            if (util.HasValue)
            {
                windows.Add(new QuotaWindowInfo
                {
                    Label = "Extra Usage (Monthly)",
                    PercentLeft = Math.Clamp(100.0 - util.Value, 0, 100)
                });
            }
        }
    }

    private static string? TryReadBreakdownSummary(JsonElement root)
    {
        if (!root.TryGetProperty("seven_day_breakdown", out var bd) ||
            bd.ValueKind != JsonValueKind.Object ||
            !bd.TryGetProperty("rows", out var rows) ||
            rows.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var parts = new List<string>();
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object)
                continue;

            var name = UsageHelpers.GetString(row, "display_name");
            var pctOfLimit = TryGetDouble(row, "percent_of_limit");
            if (!string.IsNullOrWhiteSpace(name) && pctOfLimit.HasValue && pctOfLimit.Value > 0)
                parts.Add($"{name} {pctOfLimit.Value:0.#}%");
        }

        return parts.Count > 0 ? string.Join(" · ", parts) : null;
    }

    private static double? TryGetDouble(JsonElement el, string propName)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(propName, out var prop))
            return null;

        return prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var d) && double.IsFinite(d)
            ? d
            : null;
    }

    private static DateTimeOffset ParseRetryAfter(HttpResponseMessage resp)
    {
        if (resp.Headers.RetryAfter?.Delta is { } delta && delta.TotalSeconds > 0)
            return DateTimeOffset.UtcNow.Add(delta);

        if (resp.Headers.RetryAfter?.Date is { } date)
            return date.ToUniversalTime();

        return DateTimeOffset.UtcNow.AddMinutes(2);
    }

    private static string? FormatSubscriptionLabel(string? subscriptionType)
    {
        if (string.IsNullOrWhiteSpace(subscriptionType))
            return null;

        var normalized = new string(subscriptionType
            .Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant)
            .ToArray());

        return normalized switch
        {
            "claudemaxsubscription" or "claudemax5xsubscription" or "max" or "maxplan" or "max5" => "Max",
            "claudemax20xsubscription" or "max20" => "Ultra",
            "claudeenterprisesubscription" or "enterprise" => "Enterprise",
            "claudeteamsubscription" or "team" => "Team",
            "claudeprosubscription" or "pro" => "Pro",
            "claudefreesubscription" or "free" => "Free",
            _ => char.ToUpperInvariant(subscriptionType[0]) + subscriptionType[1..]
        };
    }

    private static string ComputeFingerprint(string token)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(bytes);
    }

    private static bool UsesLoopbackCallback(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;

        var query = uri.Query;
        var idx = query.IndexOf("redirect_uri=", StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return false;

        var raw = query[(idx + "redirect_uri=".Length)..];
        var amp = raw.IndexOf('&');
        if (amp >= 0)
            raw = raw[..amp];

        var decoded = Uri.UnescapeDataString(raw);
        if (!Uri.TryCreate(decoded, UriKind.Absolute, out var redirectUri))
            return false;

        return string.Equals(redirectUri.Scheme, "http", StringComparison.OrdinalIgnoreCase) &&
               (string.Equals(redirectUri.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(redirectUri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(redirectUri.Host, "::1", StringComparison.OrdinalIgnoreCase));
    }

    [GeneratedRegex(@"\u001b(?:\][^\u0007\u001b]*(?:\u0007|\u001b\\)|\[[0-9;?]*[ -/]*[@-~])")]
    private static partial Regex AnsiEscapeRegex();

    [GeneratedRegex(@"https://\S+")]
    private static partial Regex HttpsUrlRegex();

    [GeneratedRegex(@"\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?")]
    private static partial Regex SemVerRegex();
}
