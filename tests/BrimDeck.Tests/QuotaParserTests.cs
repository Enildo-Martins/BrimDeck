using System.Text.Json;
using BrimDeck.Core;

internal static class QuotaParserTests
{
    public static async Task Run(Action<string, bool> check)
    {
        var now = DateTimeOffset.Now;
        var quotas = QuotaParser.Codex(Json("""
            {"rate_limit":{"primary_window":{"used_percent":16,"limit_window_seconds":604800,"reset_after_seconds":3600}}}
            """), now, true);
        check("Codex primary can be weekly", quotas.Single().Minutes == 10080);
        check("Codex reset relative", Math.Abs((quotas[0].ResetAt!.Value - now).TotalSeconds - 3600) < .1);
        var plusQuotas = QuotaParser.Codex(Json("""
            {"plan_type":"plus","rate_limit":{"primary_window":{"used_percent":42,"limit_window_seconds":18000,"reset_after_seconds":1800},"secondary_window":{"used_percent":16,"limit_window_seconds":604800,"reset_after_seconds":3600}}}
            """), now, true);
        check("Codex Plus retains both five-hour and weekly windows", plusQuotas.Count == 2 &&
            plusQuotas.Single(x => x.Minutes == 300).UsedPercent == 42 && plusQuotas.Single(x => x.Minutes == 10080).UsedPercent == 16);
        var localQuotas = QuotaParser.Codex(Json("""
            {"primary":{"used_percent":16,"window_minutes":10080},"secondary":{"used_percent":42,"window_minutes":300}}
            """), now, false);
        check("Codex local windows use duration rather than primary/secondary position", localQuotas.Count == 2 &&
            localQuotas.Single(x => x.Minutes == 300).UsedPercent == 42 && localQuotas.Single(x => x.Minutes == 10080).UsedPercent == 16);
        var weeklyOnly = QuotaParser.Codex(Json("""
            {"plan_type":"pro","rate_limit":{"primary_window":null,"secondary_window":{"used_percent":26,"limit_window_seconds":604800}}}
            """), now, true);
        check("Codex weekly-only account does not invent a five-hour window", weeklyOnly.Count == 1 && weeklyOnly[0].Minutes == 10080);
        check("Missing quota stays unknown", QuotaParser.Codex(Json("{}"), now, true).Count == 0);
        check("Zero quota is known", QuotaParser.Codex(Json("""{"primary":{"used_percent":0,"window_minutes":300}}"""), now, false).Single().Remaining == 100);
        check("Claude fractional reset", QuotaParser.Claude(Json("""{"five_hour":{"utilization":25,"resets_at":"2026-09-06T12:33:44.123456Z"}}""")).Single().ResetAt is not null);
        var cursor = QuotaParser.Cursor(Json("""{"individualUsage":{"plan":{"autoPercentUsed":"12.5","apiPercentUsed":20}},"billingCycleEnd":"1789000000000"}"""));
        check("Cursor fractional percent preserved", cursor.Count == 2 && cursor[0].UsedPercent == 12.5 && cursor[0].ResetAt is not null);
        var unifiedCursor = Json("""{"billingCycleStart":"1793589134270","billingCycleEnd":"1794193934270","planUsage":{"autoPercentUsed":0.2,"apiPercentUsed":0,"totalPercentUsed":0.2}}""");
        check("A merged Cursor plan is one weekly quota of the total share", QuotaParser.Cursor(unifiedCursor, unified: true).Single() is { Label: "每周额度", UsedPercent: 0.2, Minutes: 10080 });
        check("A merged Cursor plan without a total share invents no quota", QuotaParser.Cursor(Json("""{"planUsage":{"autoPercentUsed":0.2}}"""), unified: true).Count == 0);
        var grokBot = QuotaParser.SandUsage(Json("""{"usagePercent":0.856,"nextResetTimestampUtc":"2026-10-18T07:21:38.721Z"}"""));
        check("Grok Bot usage becomes a quota row with its reset", grokBot is { Label: "Grok Bot", UsedPercent: 0.856 } && grokBot.ResetAt is not null);
        check("Grok Bot usage without a percent is skipped", QuotaParser.SandUsage(Json("""{"nextResetTimestampUtc":"2026-10-18T07:21:38.721Z"}""")) is null);
        check("Antigravity missing fraction is unknown", QuotaParser.Antigravity(Json("""{"userStatus":{"cascadeModelConfigData":{"clientModelConfigs":[{"label":"A","quotaInfo":{}}]}}}""")).Count == 0);
        check("Antigravity zero fraction means depleted", QuotaParser.Antigravity(Json("""{"groups":[{"buckets":[{"bucketId":"gemini-5h","remainingFraction":0}]}]}""")).Single().Remaining == 0);
        var antigravityQuotas = QuotaParser.Antigravity(Json("""
            {"response":{"groups":[
              {"displayName":"Gemini Models","buckets":[
                {"bucketId":"gemini-weekly","window":"weekly","remainingFraction":0.75},
                {"bucketId":"gemini-5h","window":"5h","remainingFraction":1},
                {"bucketId":"gemini-4-argon-weekly","window":"weekly","remainingFraction":0.5}]},
              {"displayName":"Claude and GPT models","buckets":[{"bucketId":"3p-weekly","window":"weekly","remainingFraction":1}]},
              {"displayName":"Preview Models","buckets":[
                {"bucketId":"preview-weekly","window":"weekly","remainingFraction":1},
                {"bucketId":"preview-burst","displayName":"Burst Limit","remainingFraction":1},
                {"bucketId":"preview-off","window":"5h","remainingFraction":1,"disabled":true}]}]}}
            """));
        check("Antigravity quota summary keeps the known groups and periods",
            antigravityQuotas.Take(2).Select(q => (q.Label, q.Minutes)).SequenceEqual([("Gemini · 每周", (int?)10080), ("Gemini · 5 小时", 300)]) &&
            antigravityQuotas[3] is { Label: "Claude · 每周", Minutes: 10080 });
        check("Antigravity weekly Argon quota gets its own group and a weekly window", antigravityQuotas[2] is { Label: "Argon · 每周", Minutes: 10080, UsedPercent: 50 });
        check("Antigravity unknown buckets use the service's group name, window and bucket name",
            antigravityQuotas.Skip(4).Select(q => (q.Label, q.Minutes)).SequenceEqual([("Preview Models · 每周", (int?)10080), ("Preview Models · Burst Limit", null)]));
        check("Antigravity bucket ids without a window still give the period",
            QuotaParser.Antigravity(Json("""{"groups":[{"buckets":[{"bucketId":"argon-weekly","remainingFraction":1}]}]}""")).Single() is { Label: "Argon · 每周", Minutes: 10080 });
        check("Cursor free membership is displayed as a real plan", PlanParser.Cursor(Json("""{"membershipType":"free"}""")) == "free");
        check("Cursor quota alone does not imply a paid plan", PlanParser.Cursor(Json("""{"planUsage":{"totalPercentUsed":0}}""")) == "");
        check("Antigravity uses the named user tier before its service plan", PlanParser.Antigravity(Json("""{"userStatus":{"userTier":{"name":"Example Tier"},"planStatus":{"planInfo":{"planName":"Pro"}}}}""")) == "Example Tier");
        check("Missing Antigravity subscription is not inferred from quota", PlanParser.Antigravity(Json("""{"groups":[{"buckets":[{"bucketId":"gemini-weekly","remainingFraction":1}]}]}""")) == "");
        check("Unknown Claude profile does not invent a plan", PlanParser.ClaudeProfile(Json("""{"oauthAccount":{"organizationRateLimitTier":"unknown"}}""")) == "");

        var failingDesktop = new FailingDesktopSources();
        using (var service = new UsageService(failingDesktop))
        {
            var onlyAntigravity = new DeckSettings { Apps = [new AppEntry { Id = ProviderId.Antigravity }] };
            var failed = (await service.RefreshAsync(onlyAntigravity)).Single();
            check("Process discovery failure is not mislabeled as signed out", failed.StatusLabel == "检测失败" && !failed.Status.Contains("登录", StringComparison.Ordinal));
            failingDesktop.Fail = false;
            var recovered = (await service.RefreshAsync(onlyAntigravity)).Single();
            check("Discovery errors do not prevent subsequent refresh", recovered.StatusLabel != failed.StatusLabel);
            failingDesktop.Unreadable = true;
            var elevated = (await service.RefreshAsync(onlyAntigravity)).Single();
            check("An Antigravity language server that cannot be read says it runs as administrator", elevated.StatusLabel == "无法读取" && elevated.Status.Contains("管理员", StringComparison.Ordinal));
        }
    }

    private static JsonElement Json(string text) => JsonSerializer.Deserialize<JsonElement>(text);
}

sealed class FailingDesktopSources : IDesktopSources
{
    public bool Fail { get; set; } = true;
    public bool Unreadable { get; set; }
    public bool AntigravityUnreadable => Unreadable;
    public string? ReadCursorToken(string database) => null;
    public Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation)
        => Fail ? Task.FromException<IReadOnlyList<LocalEndpoint>>(new System.Runtime.InteropServices.COMException()) : Task.FromResult<IReadOnlyList<LocalEndpoint>>([]);
}
