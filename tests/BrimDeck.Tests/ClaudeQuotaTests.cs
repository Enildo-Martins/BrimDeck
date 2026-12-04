using System.Text.Json;
using BrimDeck.Core;

internal static class ClaudeQuotaTests
{
    public static async Task Run(string root, Action<string, bool> check)
    {
        var now = DateTimeOffset.Now;
        var locations = DataLocations.Resolve(Path.Combine(root, "home"), Path.Combine(root, "roaming"), Path.Combine(root, "local"), null, "");
        check("Provider paths resolve without saved configuration", locations.ClaudeHome == Path.Combine(root, "home", ".claude") &&
            locations.CodexHome == Path.Combine(root, "home", ".codex") && locations.CursorDatabase == Path.Combine(root, "roaming", "Cursor", "User", "globalStorage", "state.vscdb"));
        var relocated = DataLocations.Resolve(root, root, root, Path.Combine(root, "custom-claude"), Path.Combine(root, "custom-codex"));
        check("Existing provider environment overrides are respected", relocated.ClaudeHome.EndsWith("custom-claude") && relocated.CodexHome.EndsWith("custom-codex"));
        var classicProfile = Path.Combine(locations.Roaming, "Claude");
        var storeProfile = Path.Combine(locations.Local, "Packages", "Claude_testfamily", "LocalCache", "Roaming", "Claude");
        Directory.CreateDirectory(classicProfile); Directory.CreateDirectory(storeProfile);
        Directory.CreateDirectory(Path.Combine(locations.Local, "Packages", "Unrelated_testfamily", "LocalCache", "Roaming", "Claude"));
        check("Classic and Store Claude profiles discovered automatically", locations.ClaudeDesktopProfiles().Count == 2 && locations.ClaudeDesktopProfiles().Contains(storeProfile));
        var movedProfile = Path.Combine(locations.Local, "Claude-Data", "claude_testfamily");
        Directory.CreateDirectory(movedProfile);
        Directory.CreateDirectory(Path.Combine(locations.Local, "Claude-Data", "claude_unwritten"));
        File.WriteAllText(Path.Combine(locations.Local, "Claude-Data", "README.txt"), "");
        File.WriteAllText(Path.Combine(movedProfile, "config.json"), "{}");
        check("Claude profile moved to Claude-Data is discovered and read first, without folders the app has not written",
            locations.ClaudeDesktopProfiles() is { Count: 3 } withMoved && withMoved[0] == movedProfile);
        File.WriteAllText(Path.Combine(storeProfile, ".user-data-left.claude_testfamily"), "");
        check("A profile folder the desktop app moved away from is no longer used",
            locations.ClaudeDesktopProfiles() is { Count: 2 } afterMove && !afterMove.Contains(storeProfile) && afterMove[0] == movedProfile);
        File.WriteAllText(Path.Combine(storeProfile, "config.json"), "{}");
        File.SetLastWriteTimeUtc(Path.Combine(storeProfile, "config.json"), DateTime.UtcNow.AddDays(-1));
        check("A marked folder that another install still keeps its config in remains a profile",
            locations.ClaudeDesktopProfiles() is { Count: 3 } shared && shared.Contains(storeProfile) && shared[0] == movedProfile);
        File.Delete(Path.Combine(storeProfile, "config.json"));
        var publisherStoreProfile = Path.Combine(locations.Local, "Packages", "AnthropicPBC.Claude_fnn82j28hfe8t", "LocalCache", "Roaming", "Claude");
        Directory.CreateDirectory(publisherStoreProfile);
        File.WriteAllText(Path.Combine(publisherStoreProfile, "config.json"), "{}");
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(publisherStoreProfile)!, ".user-data-leaving.anthropicpbc.claude_fnn82j28hfe8t"), "");
        check("Publisher-prefixed Claude Store profile is discovered while its config remains during migration",
            locations.ClaudeDesktopProfiles() is { Count: 3 } withPublisher && withPublisher.Contains(publisherStoreProfile) && withPublisher.Contains(movedProfile));
        object CachedToken(string token, long expires) => new { token, expiresAt = expires, subscriptionType = "max", rateLimitTier = "default_claude_max_20x" };
        string CacheKey(string account, string scope, string host = "https://api.anthropic.com") => $"acct:{account}|client:org:{host}:{scope}";
        var future = now.AddHours(1).ToUnixTimeMilliseconds();
        var cacheFixture = JsonSerializer.SerializeToElement(new Dictionary<string, object?>
        {
            [CacheKey("current", "user:inference user:profile")] = CachedToken("test-inference", future),
            [CacheKey("current", "user:profile")] = CachedToken("test-profile", future),
            [CacheKey("previous", "user:profile")] = CachedToken("test-other-account", future),
            [CacheKey("current", "user:profile", "https://example.invalid")] = CachedToken("test-other-host", future),
            [CacheKey("current", "user:inference")] = CachedToken("test-no-profile", future),
            [CacheKey("current", "user:profile expired")] = CachedToken("test-expired", now.AddSeconds(-1).ToUnixTimeMilliseconds()),
            [CacheKey("current", "user:profile cleared")] = null
        });
        var desktopCredentials = ClaudeDesktopCache.Parse(cacheFixture, "current", now);
        check("Desktop selects active account, provider host, valid expiry and profile scope", desktopCredentials.Count == 2 && desktopCredentials[0].Token == "test-profile");
        check("Scoped desktop tokens require a known current account", ClaudeDesktopCache.Parse(cacheFixture, "", now).Count == 0);
        check("Credential formatting does not expose secrets", !desktopCredentials[0].ToString()!.Contains("test-profile"));
        var desktopFixture = new ClaudeFixtureSources { State = new(true, desktopCredentials) };
        var usageClock = now;
        using (var quotaHandler = new ClaudeQuotaHandler())
        using (var quotaClient = new HttpClient(quotaHandler))
        using (var service = new UsageService(desktopFixture, locations, quotaClient, () => usageClock))
        {
            // Match the panel's shared 60-second refresh cycle without waiting on the wall clock.
            Task<List<ProviderSnapshot>> Refresh(DeckSettings settings, CancellationToken ct = default) { usageClock = usageClock.AddSeconds(60); return service.RefreshAsync(settings, ct); }
            var onlyClaude = ClaudeSettings();
            var result = (await Refresh(onlyClaude)).Single();
            check("Desktop-only login connects without Claude Code credentials", result.LiveQuota && result.Quotas.Count == 2 && result.Plan == "Ultra");
            check("Desktop quota resets come from server", result.Quotas.All(quota => quota.ResetAt is not null) && result.Quotas.Single(quota => quota.Minutes == 300).UsedPercent == 9);
            Directory.CreateDirectory(locations.ClaudeHome);
            var credentialPath = Path.Combine(locations.ClaudeHome, ".credentials.json");
            File.WriteAllText(credentialPath, """{"claudeAiOauth":{"accessToken":"test-rejected","subscriptionType":"pro"}}""");
            result = (await Refresh(onlyClaude)).Single();
            check("Rejected Code login falls back to Desktop and replaces its plan", quotaHandler.Rejected == 1 && result.LiveQuota && result.Plan == "Ultra");
            File.WriteAllText(credentialPath, "broken");
            result = (await Refresh(onlyClaude)).Single();
            check("Damaged Code login does not prevent Desktop connection", result.LiveQuota);

            File.WriteAllText(credentialPath, """{"claudeAiOauth":{"accessToken":"test-code","subscriptionType":"pro"}}""");
            desktopFixture.State = new(false, []);
            quotaHandler.Requests.Clear();
            result = (await Refresh(onlyClaude)).Single();
            check("CLI-only installation connects and displays its own plan", result.LiveQuota && result.Plan == "pro" && quotaHandler.Requests.Count == 1);
            // A token that still carries the old plan must not hide a Max account: the account endpoint is asked first,
            // and without it the local account record outranks the token's copy.
            var profilePath = Path.Combine(locations.ClaudeHome, ".claude.json");
            File.WriteAllText(profilePath, """{"oauthAccount":{"organizationRateLimitTier":"default_claude_max_20x"}}""");
            result = (await Refresh(onlyClaude)).Single();
            check("Local account record outranks a stale sign-in plan", result.LiveQuota && result.Plan == "Ultra");
            quotaHandler.Profile = """{"organization":{"organization_type":"claude_max","rate_limit_tier":"default_claude_max_5x"}}""";
            result = (await Refresh(onlyClaude)).Single();
            check("Account endpoint decides the Claude plan", result.Plan == "Max");
            quotaHandler.Profile = null; File.Delete(profilePath);
            check("Claude organization type names the plan without a tier", PlanParser.ClaudeOrganization(Json("""{"organization":{"organization_type":"claude_pro"}}""")) == "Pro");
            check("The account endpoint's display name outranks the tier, and a blank one falls back to it",
                PlanParser.ClaudeOrganization(Json("""{"organization":{"organization_type":"claude_max","rate_limit_tier":"default_claude_max_20x","plan_display_name":" Ultra "}}""")) == "Ultra" &&
                PlanParser.ClaudeOrganization(Json("""{"organization":{"organization_type":"claude_max","rate_limit_tier":"default_claude_max_5x","plan_display_name":"Max"}}""")) == "Max" &&
                PlanParser.ClaudeOrganization(Json("""{"organization":{"organization_type":"claude_max","rate_limit_tier":"default_claude_max_20x","plan_display_name":" "}}""")) == "Ultra");
            check("A Team seat keeps its seat name over the display name",
                PlanParser.ClaudeOrganization(Json("""{"organization":{"organization_type":"claude_team","rate_limit_tier":"default_claude_max_5x","seat_tier":"team_tier_1","plan_display_name":"Team"}}""")) == "Team Premium");
            check("Claude tiers read with the names from the October 2026 rename",
                PlanParser.ClaudeTier("default_claude_max_20x", "max") == "Ultra" && PlanParser.ClaudeTier("default_claude_ultra", "max") == "Ultra" &&
                PlanParser.ClaudeTier("default_claude_max_5x", "max") == "Max" && PlanParser.ClaudeTier("default_claude_max_10x", "max") == "Max 10x" &&
                PlanParser.ClaudeTier("", "max") == "max");
            var readCalls = desktopFixture.ReadCalls;
            desktopFixture.ReadFailure = new IOException("Test desktop cache unavailable");
            result = (await Refresh(onlyClaude)).Single();
            check("A successful CLI result does not depend on Desktop discovery", result.LiveQuota && desktopFixture.ReadCalls == readCalls);
            desktopFixture.ReadFailure = null;
            desktopFixture.State = new(true, desktopCredentials);

            foreach (var fault in new[] { "timeout", "malformed", "limited" })
            {
                quotaHandler.Requests.Clear();
                quotaHandler.Override = (token, _) => token != "test-code" ? null : fault switch
                {
                    "timeout" => throw new TaskCanceledException("Test timeout"),
                    "malformed" => new(System.Net.HttpStatusCode.OK) { Content = new StringContent("invalid json") },
                    _ => new(System.Net.HttpStatusCode.TooManyRequests)
                };
                result = (await Refresh(onlyClaude)).Single();
                check($"CLI {fault} failure falls back to one successful Desktop result", result.LiveQuota && result.Quotas.Count == 2 &&
                    result.Plan == "Ultra" && quotaHandler.Requests.SequenceEqual(["test-code", "test-profile"]));
            }

            quotaHandler.Override = null; quotaHandler.Requests.Clear();
            result = (await Refresh(onlyClaude)).Single();
            var requestsSoFar = quotaHandler.Requests.Count;
            result = (await Refresh(onlyClaude)).Single();
            check("Claude requests fresh account quotas on the next 60-second cycle", result.LiveQuota && result.Quotas.Count == 2 && result.QuotaTime == usageClock && quotaHandler.Requests.Count == requestsSoFar + 1);
            result = (await service.RefreshAsync(onlyClaude)).Single();
            check("Manual refresh immediately requests account quotas", result.LiveQuota && quotaHandler.Requests.Count == requestsSoFar + 2);
            var previousTime = result.QuotaTime;
            quotaHandler.Override = (_, _) => new(System.Net.HttpStatusCode.ServiceUnavailable);
            quotaHandler.Requests.Clear();
            result = (await Refresh(onlyClaude)).Single();
            check("Transient failure keeps the last account quotas with their time", result.LiveQuota && result.Quotas.Count == 2 && result.QuotaTime == previousTime && quotaHandler.Requests.Count == 2);
            quotaHandler.Profile = """{"organization":{"organization_type":"claude_max","rate_limit_tier":"default_claude_max_20x"}}""";
            result = (await Refresh(onlyClaude)).Single();
            check("Plan follows the account endpoint while the quota request fails", result.Quotas.Count == 2 && result.Plan == "Ultra");
            quotaHandler.Profile = null; quotaHandler.Requests.Clear();
            quotaHandler.Override = (_, _) => new(System.Net.HttpStatusCode.TooManyRequests);
            quotaHandler.Requests.Clear();
            result = (await Refresh(onlyClaude)).Single();
            check("Rate limiting does not cycle every Desktop scope", result.Quotas.Count == 2 && quotaHandler.Requests.Count == 2);
            // The 429s above started a pause; a rejected login is only learned from a request that goes out.
            usageClock = usageClock.AddHours(2);
            quotaHandler.Override = (_, _) => new(System.Net.HttpStatusCode.Unauthorized);
            quotaHandler.Requests.Clear();
            result = (await Refresh(onlyClaude)).Single();
            check("Rejected logins do not keep showing earlier account quotas", !result.LiveQuota && result.Quotas.Count == 0);
            using (var fresh = new UsageService(desktopFixture, locations, quotaClient, () => usageClock))
            {
                quotaHandler.Override = (_, _) => new(System.Net.HttpStatusCode.ServiceUnavailable);
                quotaHandler.Requests.Clear();
                var unavailable = (await fresh.RefreshAsync(onlyClaude)).Single();
                check("Both sources failing leaves quota unavailable instead of inventing a value", !unavailable.LiveQuota && unavailable.Quotas.Count == 0 && quotaHandler.Requests.Count == 2);
            }

            desktopFixture.State = new(true, [new("test-code", "pro", ClaudeSignIn.Desktop), desktopCredentials[0]]);
            quotaHandler.Override = (token, _) => token == "test-code" ? new(System.Net.HttpStatusCode.Unauthorized) : null;
            quotaHandler.Requests.Clear();
            result = (await Refresh(onlyClaude)).Single();
            check("The same credential shared by CLI and Desktop is queried once", result.LiveQuota && quotaHandler.Requests.SequenceEqual(["test-code", "test-profile"]));
            desktopFixture.State = new(true, desktopCredentials);

            using (var cancelled = new CancellationTokenSource())
            {
                readCalls = desktopFixture.ReadCalls;
                quotaHandler.Override = (_, ct) => { cancelled.Cancel(); ct.ThrowIfCancellationRequested(); return null; };
                bool propagated = false;
                try { await Refresh(onlyClaude, cancelled.Token); } catch (OperationCanceledException) { propagated = true; }
                check("User cancellation stops reading instead of starting the other source", propagated && desktopFixture.ReadCalls == readCalls);
            }
            quotaHandler.Override = null;
            File.Delete(credentialPath);
            desktopFixture.State = new(true, [], true);
            result = (await Refresh(onlyClaude)).Single();
            check("Unreadable Desktop login is not reported as missing installation", !result.LiveQuota && result.StatusLabel == "读取失败" && result.Status.Contains("桌面版"));
            desktopFixture.State = new(true, []);
            result = (await Refresh(onlyClaude)).Single();
            check("Installed Desktop without valid cache prompts original app login", result.StatusLabel == "等待登录" && !result.LiveQuota);

            desktopFixture.State = new(true, desktopCredentials);
            var historyPath = Path.Combine(classicProfile, "plan-usage-history.json");
            string History(DateTimeOffset time, int fiveHour, int sevenDay) => JsonSerializer.Serialize(new { version = 2, samples = new[] {
                new { t = time.AddMinutes(-30).ToUnixTimeMilliseconds(), org = "org", u = new { fh = 60, sd = 50 } },
                new { t = time.ToUnixTimeMilliseconds(), org = "org", u = new { fh = fiveHour, sd = sevenDay } } } });
            check("Desktop usage history yields its newest sample", ClaudeUsageHistory.Parse(Json(History(now, 37, 7))) is { FiveHour: 37, SevenDay: 7 } parsedSample && parsedSample.Time == DateTimeOffset.FromUnixTimeMilliseconds(now.ToUnixTimeMilliseconds()));
            quotaHandler.Override = (_, _) => new(System.Net.HttpStatusCode.TooManyRequests);
            File.WriteAllText(historyPath, History(usageClock.AddMinutes(2), 37, 7));
            result = (await Refresh(onlyClaude)).Single();
            check("Rate limiting without any earlier reading falls back to the desktop application's local history", result.LiveQuota &&
                result.Quotas.Single(q => q.Minutes == 300).UsedPercent == 37 && result.Quotas.Single(q => q.Minutes == 10080).UsedPercent == 7 && result.Plan == "Ultra");
            quotaHandler.Override = null;
            usageClock = usageClock.AddHours(2);
            result = (await Refresh(onlyClaude)).Single();
            check("A successful account reading replaces the local history sample", result.LiveQuota && result.Quotas.Single(q => q.Minutes == 300).UsedPercent == 9);
            var readingTime = result.QuotaTime;
            quotaHandler.Override = (_, _) => new(System.Net.HttpStatusCode.TooManyRequests);
            File.WriteAllText(historyPath, History(usageClock.AddMinutes(2), 41, 8));
            result = (await Refresh(onlyClaude)).Single();
            check("A newer local sample wins over the stored reading and keeps the reset time still ahead", result.Quotas.Single(q => q.Minutes == 300).UsedPercent == 41 &&
                result.Quotas.Single(q => q.Minutes == 10080).ResetAt is not null && result.QuotaTime > readingTime);

            // The last online reading survives a restart, so a start while rate limited still shows the per-model quotas.
            var quotaFile = Path.Combine(root, "claude-quota-cache", ClaudeQuotaCache.FileName);
            string Fable(DateTimeOffset reset) => JsonSerializer.Serialize(new
            {
                five_hour = new { utilization = 12, resets_at = reset.AddDays(-3).AddHours(4) },
                seven_day = new { utilization = 30, resets_at = reset },
                limits = new[] { new { kind = "weekly_scoped", group = "weekly", percent = 44, resets_at = reset, scope = new { model = new { display_name = "Fable" } } } }
            });
            quotaHandler.Override = (_, _) => new(System.Net.HttpStatusCode.OK) { Content = new StringContent(Fable(usageClock.AddDays(3))) };
            using (var beforeRestart = new UsageService(desktopFixture, locations, quotaClient, () => usageClock, quotaCache: quotaFile))
            {
                var online = (await beforeRestart.RefreshAsync(onlyClaude)).Single();
                check("An online Claude reading with a per-model quota is kept on disk", online.Quotas.Any(q => q.Label == "Fable 每周") && File.Exists(quotaFile));
            }
            var cacheText = File.ReadAllText(quotaFile);
            check("The kept Claude reading holds no sign-in token", !cacheText.Contains("test-code") && !cacheText.Contains("test-desktop") && !cacheText.Contains("accessToken", StringComparison.OrdinalIgnoreCase));
            check("The kept Claude reading names its account by a hash, never the id", !cacheText.Contains("current") && cacheText.Contains(ClaudeQuotaCache.AccountHash("current")));
            check("The kept Claude reading keeps its sources without the text of the language of the day", !cacheText.Contains("账户配额") && !cacheText.Contains("桌面版"));
            quotaHandler.Override = (_, _) => new(System.Net.HttpStatusCode.TooManyRequests);
            File.WriteAllText(historyPath, History(usageClock.AddMinutes(10), 41, 8));
            // A switch of account while BrimDeck was closed: the other account's reading is not shown as this one's.
            desktopFixture.State = new(true, ClaudeDesktopCache.Parse(cacheFixture, "previous", now));
            using (var switched = new UsageService(desktopFixture, locations, quotaClient, () => usageClock.AddMinutes(5), quotaCache: quotaFile))
            {
                var limited = (await switched.RefreshAsync(onlyClaude)).Single();
                check("After a switch of account, rate limiting does not show the previous account's kept quotas", !limited.Quotas.Any(q => q.Label == "Fable 每周") && File.Exists(quotaFile));
            }
            desktopFixture.State = new(true, desktopCredentials);
            var restartedAt = usageClock.AddMinutes(5);
            using (var restarted = new UsageService(desktopFixture, locations, quotaClient, () => restartedAt, quotaCache: quotaFile))
            {
                var limited = (await restarted.RefreshAsync(onlyClaude)).Single();
                check("After a restart, rate limiting still shows the per-model quota read before it", limited.LiveQuota && limited.Quotas.Any(q => q.Label == "Fable 每周" && q.UsedPercent == 44));
                check("The desktop app's newer local sample still decides the 5-hour and weekly shares", limited.Quotas.Single(q => q.Minutes == 300).UsedPercent == 41);
                check("The status says when the carried-over per-model quotas were read", limited.Status.Contains("按模型的额度为") && limited.Status.Contains(usageClock.LocalDateTime.ToString("HH:mm")));
                // A sign-in that cannot be read for a moment drops only this run's reading; the kept one comes back with the sign-in.
                desktopFixture.State = new(true, [], true);
                var unreadable = (await restarted.RefreshAsync(onlyClaude)).Single();
                desktopFixture.State = new(true, desktopCredentials);
                var readable = (await restarted.RefreshAsync(onlyClaude)).Single();
                check("After the sign-in was unreadable for a moment, rate limiting shows the kept per-model quotas again",
                    !unreadable.LiveQuota && File.Exists(quotaFile) && readable.Quotas.Any(q => q.Label == "Fable 每周" && q.UsedPercent == 44));
                restartedAt = restartedAt.AddHours(2);
                quotaHandler.Override = (_, _) => new(System.Net.HttpStatusCode.Unauthorized);
                await restarted.RefreshAsync(onlyClaude);
                check("A rejected sign-in removes the kept Claude reading", !File.Exists(quotaFile));
            }
            var keptReading = new ClaudeQuotaSnapshot(usageClock, "Max 20x", "Claude 账户", "Claude Code", [new("Fable 每周", 44, usageClock.AddDays(2), 10080), new("5 小时额度", 12, usageClock.AddHours(2), 300)]);
            var keptText = ClaudeQuotaCache.Serialize(keptReading, "current", ClaudeSignIn.Code, ClaudePlanOrigin.Account);
            check("A kept Claude reading reads back whole", ClaudeQuotaCache.Parse(keptText, usageClock.AddMinutes(1), "current") is { Plan: "Max 20x", Quotas.Count: 2 });
            check("A quota whose window has reset since is left out", ClaudeQuotaCache.Parse(keptText, usageClock.AddHours(3), "current") is { Quotas: [{ Label: "Fable 每周" }] });
            check("A kept reading older than a week is not used", ClaudeQuotaCache.Parse(keptText, usageClock.AddDays(8), "current") is null);
            check("A kept reading from the future is not used", ClaudeQuotaCache.Parse(keptText, usageClock.AddHours(-1), "current") is null);
            check("A damaged kept reading is ignored", ClaudeQuotaCache.Parse("{ not json", usageClock, "current") is null && ClaudeQuotaCache.Parse("null", usageClock, "current") is null);
            check("A kept reading of another account is not used", ClaudeQuotaCache.Parse(keptText, usageClock.AddMinutes(1), "previous") is null);
            check("A kept reading is not used while the current account cannot be told", ClaudeQuotaCache.Parse(keptText, usageClock.AddMinutes(1), "") is null);
            check("A kept reading that names no account, as earlier versions wrote it, is not used",
                ClaudeQuotaCache.Parse(JsonSerializer.Serialize(keptReading), usageClock.AddMinutes(1), "current") is null);
            // A reading kept while BrimDeck showed Chinese names its sources in English after a change of language and a restart.
            ClaudeQuotaSnapshot? readInEnglish;
            Loc.Use(Loc.English);
            try { readInEnglish = ClaudeQuotaCache.Parse(keptText, usageClock.AddMinutes(1), "current"); }
            finally { Loc.Use(Loc.Chinese); }
            check("A kept reading names its sources in the language shown now", readInEnglish is { Source: "Claude Code · account quota", PlanSource: "Claude account" } &&
                ClaudeQuotaCache.Parse(keptText, usageClock.AddMinutes(1), "current") is { Source: "Claude Code · 账户配额", PlanSource: "Claude 账户" });
            // A Claude Code sign-in names its account in the local account record that Claude Code writes when signing in.
            File.WriteAllText(credentialPath, """{"claudeAiOauth":{"accessToken":"test-code","subscriptionType":"pro"}}""");
            File.WriteAllText(profilePath, """{"oauthAccount":{"accountUuid":"code-account"}}""");
            quotaHandler.Override = (_, _) => new(System.Net.HttpStatusCode.OK) { Content = new StringContent(Fable(usageClock.AddDays(3))) };
            using (var codeSignIn = new UsageService(desktopFixture, locations, quotaClient, () => usageClock, quotaCache: quotaFile))
            {
                await codeSignIn.RefreshAsync(onlyClaude);
                check("A Claude Code reading is kept for the account its local record names", File.ReadAllText(quotaFile).Contains(ClaudeQuotaCache.AccountHash("code-account")));
            }
            File.Delete(credentialPath); File.Delete(profilePath); File.Delete(quotaFile);
            // The kept reading's time follows the latest online reading even when the values stay the same, without a write every refresh.
            var cacheClock = usageClock;
            using (var steady = new UsageService(desktopFixture, locations, quotaClient, () => cacheClock, quotaCache: quotaFile))
            {
                DateTimeOffset? KeptTime() => ClaudeQuotaCache.Load(quotaFile, cacheClock, "current", "org")?.Time;
                await steady.RefreshAsync(onlyClaude);
                var firstKept = KeptTime();
                cacheClock = usageClock.AddMinutes(5);
                await steady.RefreshAsync(onlyClaude);
                check("A refresh that reads the same values soon after does not write the kept reading again", firstKept == usageClock && KeptTime() == usageClock);
                cacheClock = usageClock.AddMinutes(12);
                await steady.RefreshAsync(onlyClaude);
                check("Once the kept reading is ten minutes old, a refresh with the same values updates its time", KeptTime() == usageClock.AddMinutes(12));
            }
            File.Delete(quotaFile);
            quotaHandler.Override = null;

            // An account with a personal subscription and a Team seat: the desktop app keeps a sign-in for each organization, and one
            // Claude row shows both, the personal one first.
            object Seat(string token, string subscription, string tier) => new { token, expiresAt = future, subscriptionType = subscription, rateLimitTier = tier };
            var seats = JsonSerializer.SerializeToElement(new Dictionary<string, object?>
            {
                ["acct:current|client:org-team:https://api.anthropic.com:user:profile"] = Seat("test-team", "team", "default_claude_max_5x"),
                ["acct:current|client:org-pro:https://api.anthropic.com:user:profile"] = Seat("test-pro", "pro", "default_claude_ai")
            });
            var seatCredentials = ClaudeDesktopCache.Parse(seats, "current", now);
            check("Desktop sign-ins name their organization, and a Team seat is not taken for Max",
                seatCredentials.Count == 2 && seatCredentials.Any(c => c is { Organization: "org-team", Plan: "Team Premium" }) && seatCredentials.Any(c => c is { Organization: "org-pro", Plan: "pro" }));
            check("The account endpoint names Team Standard and Team Premium seats",
                PlanParser.ClaudeOrganization(Json("""{"organization":{"organization_type":"claude_team","rate_limit_tier":"default_claude_max_5x","seat_tier":"team_tier_1"}}""")) == "Team Premium" &&
                PlanParser.ClaudeOrganization(Json("""{"organization":{"organization_type":"claude_team","rate_limit_tier":"default_raven","seat_tier":"team_standard"}}""")) == "Team Standard" &&
                PlanParser.ClaudeOrganization(Json("""{"organization":{"organization_type":"claude_team","rate_limit_tier":"default_claude_max_5x"}}""")) == "Team Premium" &&
                PlanParser.ClaudeOrganization(Json("""{"organization":{"organization_type":"claude_team","rate_limit_tier":"default_raven"}}""")) == "Team");
            check("The local record names the seat by its own tier, not the Team's default",
                PlanParser.ClaudeProfile(Json("""{"oauthAccount":{"organizationType":"claude_team","organizationRateLimitTier":"default_raven","userRateLimitTier":"default_claude_max_5x","seatTier":"team_tier_1"}}""")) == "Team Premium" &&
                PlanParser.ClaudeProfile(Json("""{"oauthAccount":{"organizationType":"claude_team","organizationRateLimitTier":"default_raven"}}""")) == "Team" &&
                PlanParser.ClaudeTier("default_raven", "team") == "Team");
            check("The local record names Pro and Max by the organization's type and tier",
                PlanParser.ClaudeProfile(Json("""{"oauthAccount":{"organizationType":"claude_pro","organizationRateLimitTier":"default_claude_ai"}}""")) == "Pro" &&
                PlanParser.ClaudeProfile(Json("""{"oauthAccount":{"organizationType":"claude_max","organizationRateLimitTier":"default_claude_max_20x"}}""")) == "Ultra" &&
                PlanParser.ClaudeProfile(Json("""{"oauthAccount":{"organizationType":"claude_max"}}""")) == "Max");
            string Usage(int fiveHour, int weekly, int? fable = null) => JsonSerializer.Serialize(new
            {
                five_hour = new { utilization = fiveHour, resets_at = usageClock.AddHours(3) },
                seven_day = new { utilization = weekly, resets_at = usageClock.AddDays(3) },
                limits = fable is { } share ? new object[] { new { kind = "weekly_scoped", group = "weekly", percent = share, resets_at = usageClock.AddDays(3), scope = new { model = new { display_name = "Fable" } } } } : []
            });
            desktopFixture.State = new(true, seatCredentials);
            // Claude Code itself uses the Team, as Claude Code in the desktop app does when the app has the Team selected.
            File.WriteAllText(profilePath, """{"oauthAccount":{"accountUuid":"current","organizationUuid":"org-team","organizationType":"claude_team","seatTier":"team_tier_1"}}""");
            quotaHandler.Override = (token, _) => new(System.Net.HttpStatusCode.OK) { Content = new StringContent(token == "test-team" ? Usage(4, 1, 0) : Usage(20, 30)) };
            using (var seatsService = new UsageService(desktopFixture, locations, quotaClient, () => usageClock, quotaCache: quotaFile))
            {
                var statistics = (await seatsService.RefreshAsync(new DeckSettings { Apps = [new AppEntry { Id = ProviderId.Claude, QuotaOnline = false }] }))
                    .Single(snapshot => !snapshot.Configurations.Contains(ProviderCatalog.LocalQuota));
                check("Without an online Claude row, the statistics snapshot names the local account record's plan for a row switched on to show before its first reading",
                    statistics.Plan == "Team Premium" && statistics.PlanSource == "Claude 本地账户记录");
                var both = (await seatsService.RefreshAsync(onlyClaude)).Single();
                check("Each organization of the account is read, the personal one first and each under its name", both.LiveQuota && both.Plan == "Pro + Team Premium" &&
                    both.Quotas.Select(q => q.Label).SequenceEqual(["Pro · 5 小时额度", "Pro · 每周额度", "Team · 5 小时额度", "Team · 每周额度", "Team · Fable 每周"]) &&
                    both.Quotas.Single(q => q.Label == "Team · 5 小时额度").UsedPercent == 4 && both.Quotas.Single(q => q.Label == "Pro · 5 小时额度").UsedPercent == 20);
                check("Each organization's reading is kept apart on disk", ClaudeQuotaCache.Load(quotaFile, usageClock, "current", "org-team") is { Quotas.Count: 3 } &&
                    ClaudeQuotaCache.Load(quotaFile, usageClock, "current", "org-pro") is { Quotas.Count: 2 });
                quotaHandler.Override = (token, _) => token == "test-team" ? new(System.Net.HttpStatusCode.ServiceUnavailable)
                    : new(System.Net.HttpStatusCode.OK) { Content = new StringContent(Usage(21, 30)) };
                var held = (await seatsService.RefreshAsync(onlyClaude)).Single();
                check("An organization that fails for a moment keeps showing its last reading beside the other's new one",
                    held.Quotas.Count == 5 && held.Quotas.Single(q => q.Label == "Pro · 5 小时额度").UsedPercent == 21 && held.Quotas.Single(q => q.Label == "Team · 5 小时额度").UsedPercent == 4);
            }
            using (var withoutKept = new UsageService(desktopFixture, locations, quotaClient, () => usageClock))
            {
                var partial = (await withoutKept.RefreshAsync(onlyClaude)).Single();
                check("An organization that cannot be read is named in the status while the other's quotas show",
                    partial.LiveQuota && partial.Quotas.Count == 2 && partial.Quotas.All(q => q.Label.StartsWith("Pro · ", StringComparison.Ordinal)) && partial.Status.Contains("Team 暂时无法读取"));
            }
            File.Delete(profilePath); File.Delete(quotaFile);
            desktopFixture.State = new(true, desktopCredentials);
            quotaHandler.Override = null;

            var savedRow =System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(ClaudeSettings()))!.AsObject();
            foreach (var app in savedRow["Apps"]!.AsArray()) app!.AsObject().Remove("QuotaOnline");
            check("Claude rows read online by default, including in files saved before the setting existed",
                new AppEntry().QuotaOnline && SettingsMigrations.Read(savedRow.ToJsonString()).Apps.Single().QuotaOnline);
            DeckSettings ClaudeRows(params bool[] online) => new() { Apps = online.Select(o => new AppEntry { Id = ProviderId.Claude, QuotaOnline = o }).ToList() };
            quotaHandler.Override = null;
            usageClock = usageClock.AddHours(2);
            quotaHandler.Requests.Clear();
            await Refresh(ClaudeRows(true));
            int oneRowRequests = quotaHandler.Requests.Count;
            quotaHandler.Requests.Clear();
            var twoOnline = await Refresh(ClaudeRows(true, true));
            check("Two online Claude rows share one online reading", quotaHandler.Requests.Count == oneRowRequests && twoOnline.Count(s => s.Id == ProviderId.Claude) == 1);

            File.WriteAllText(historyPath, History(usageClock.AddMinutes(2), 44, 9));
            var bothLocal = ClaudeRows(false, false);
            quotaHandler.Requests.Clear(); readCalls = desktopFixture.ReadCalls;
            var localResults = await Refresh(bothLocal);
            var localColumns = DashboardUsage.Columns(bothLocal, localResults);
            check("Offline Claude rows send no request and read no sign-in", quotaHandler.Requests.Count == 0 && desktopFixture.ReadCalls == readCalls);
            check("Two offline Claude rows share one local reading", localResults.Count(s => s.Configurations.Contains(ProviderCatalog.LocalQuota)) == 1 &&
                localColumns.All(c => c.Quota.LiveQuota && c.Quota.IsStale && c.Quota.StatusLabel == "本地记录" && c.Quota.Quotas.Single(q => q.Minutes == 300).UsedPercent == 44));
            check("An offline Claude reading is timed when BrimDeck read it and names the time of the desktop record", localColumns.All(c => c.Quota.QuotaTime == usageClock &&
                c.Quota.Status.StartsWith("来自 Claude 桌面版，最新记录于 ", StringComparison.Ordinal)));

            var mixed = ClaudeRows(true, false);
            quotaHandler.Requests.Clear();
            var mixedColumns = DashboardUsage.Columns(mixed, await Refresh(mixed));
            check("An online and an offline Claude row are configured separately", quotaHandler.Requests.Count == oneRowRequests &&
                !mixedColumns[0].Quota.IsStale && mixedColumns[0].Quota.Quotas.Single(q => q.Minutes == 300).UsedPercent == 9 &&
                mixedColumns[1].Quota.IsStale && mixedColumns[1].Quota.Quotas.Single(q => q.Minutes == 300).UsedPercent == 44);
            check("Token statistics never use the local quota snapshot", DashboardUsage.Statistics(mixed, await Refresh(mixed)).All(s => !s.Configurations.Contains(ProviderCatalog.LocalQuota)) &&
                mixedColumns.All(c => !c.Usage.Configurations.Contains(ProviderCatalog.LocalQuota)));
            File.Delete(historyPath);
            quotaHandler.Requests.Clear();
            var emptyColumn = DashboardUsage.Columns(bothLocal, await Refresh(bothLocal))[0].Quota;
            check("Offline Claude without a local record says so instead of inventing a value", !emptyColumn.LiveQuota && emptyColumn.Quotas.Count == 0 &&
                emptyColumn.StatusLabel == "无本地记录" && quotaHandler.Requests.Count == 0);

        }
    }

    private static DeckSettings ClaudeSettings() => new() { Apps = [new AppEntry { Id = ProviderId.Claude }] };
    private static JsonElement Json(string text) => JsonSerializer.Deserialize<JsonElement>(text);
}

sealed class ClaudeFixtureSources : IDesktopSources
{
    public ClaudeDesktopState State { get; set; } = new(false, []);
    public Exception? ReadFailure { get; set; }
    public int ReadCalls { get; private set; }
    public ClaudeDesktopState ReadClaudeDesktop(DataLocations locations)
    { ReadCalls++; if (ReadFailure is not null) throw ReadFailure; return State; }
    public string? ReadCursorToken(string database) => null;
    public Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation) => Task.FromResult<IReadOnlyList<LocalEndpoint>>([]);
}

sealed class ClaudeQuotaHandler : HttpMessageHandler
{
    public int Rejected { get; private set; }
    public List<string> Requests { get; } = [];
    public Func<string, CancellationToken, HttpResponseMessage?>? Override { get; set; }
    // Body of the account endpoint; without it the endpoint answers 404 and is not counted in Requests.
    public string? Profile { get; set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri?.AbsoluteUri == "https://api.anthropic.com/api/oauth/profile")
            return Task.FromResult(Profile is null ? new HttpResponseMessage(System.Net.HttpStatusCode.NotFound)
                : new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(Profile) });
        if (request.RequestUri?.AbsoluteUri != "https://api.anthropic.com/api/oauth/usage" || !request.Headers.Contains("anthropic-beta"))
            throw new InvalidOperationException("Unexpected quota destination or headers");
        var token = request.Headers.Authorization?.Parameter ?? "";
        Requests.Add(token);
        if (Override?.Invoke(token, cancellationToken) is { } response) return Task.FromResult(response);
        if (token == "test-rejected")
        { Rejected++; return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized)); }
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new
        {
            five_hour = new { utilization = 9, resets_at = DateTimeOffset.UtcNow.AddHours(4) },
            seven_day = new { utilization = 4, resets_at = DateTimeOffset.UtcNow.AddDays(5) }
        })) });
    }
}
