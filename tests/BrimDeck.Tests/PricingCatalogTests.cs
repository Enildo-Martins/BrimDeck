using System.Text.Json;
using BrimDeck.Core;

internal static class PricingCatalogTests
{
    public static async Task Run(string root, Action<string, bool> check)
    {
        var now = DateTimeOffset.Now;
        var priceTime = DateTimeOffset.UtcNow;
        const string catalogJson = """
            {"data":[
              {"id":"openai/gpt-6-astra","pricing":{"prompt":"0.00001","completion":"0.00005","input_cache_read":"0.000001","input_cache_write":"0.0000125","overrides":[{"min_prompt_tokens":272000,"prompt":"0.00002","completion":"0.000075","input_cache_read":"0.000002","input_cache_write":"0.000025"}]}},
              {"id":"anthropic/claude-fable-5.1","pricing":{"prompt":"0.00001","completion":"0.00005","input_cache_read":"0.00000025","input_cache_write":"0.0000125","input_cache_write_1h":"0.00002"}},
              {"id":"anthropic/claude-sonnet-4.5","pricing":{"prompt":"0.000003","completion":"0.000015"}},
              {"id":"vendor/free-model:free","pricing":{"prompt":"0","completion":"0"}},
              {"id":"vendor/dynamic-price","pricing":{"prompt":"-1","completion":"0.00001"}}
            ]}
            """;
        using var handler = new CatalogHandler(catalogJson);
        using var priceClient = new HttpClient(handler);
        var priceDirectory = Path.Combine(root, "prices");
        using var pricing = new Pricing(priceDirectory, priceClient, () => priceTime);
        await pricing.RefreshAsync();
        // DeepSeek's own prices and Seed 2.1 Pro's are built in beside the catalog's.
        int builtIn = Pricing.BuiltInModels.Count;
        check("Live catalog loaded without credentials", pricing.ModelCount == 4 + builtIn && handler.Calls == 1 && !handler.SawAuthorization);
        await pricing.RefreshAsync();
        check("Catalog refresh is throttled within 24 hours", handler.Calls == 1);
        check("Provider-qualified model and Claude version aliases match", pricing.Find("claude-fable-5-1")?.Model == "anthropic/claude-fable-5.1" && pricing.Find("openai/gpt-6-astra") is not null);
        // DeepSeek's own dollar prices: Wednesday 10:00 Beijing time is peak, 20:00 and a Saturday are off-peak at half the price.
        var peakEntry = new TokenEntry("dsh:peak", DateTimeOffset.Parse("2026-11-04T02:00:00Z"), "deepseek-flash", 1_000_000, 1_000_000, 0, 0, 1_000_000);
        check("DeepSeek Flash takes DeepSeek's own dollar prices at peak hours", pricing.Estimate(peakEntry) == 1.506m);
        check("DeepSeek records outside peak hours and on weekends cost half",
            pricing.Estimate(peakEntry with { Time = DateTimeOffset.Parse("2026-11-04T12:00:00Z") }) == .753m &&
            pricing.Estimate(peakEntry with { Time = DateTimeOffset.Parse("2026-11-07T02:00:00Z") }) == .753m);
        check("A DeepSeek cache write costs the input price, and the retired Flash name costs as Flash",
            pricing.Estimate(peakEntry with { Input = 0, CacheRead = 0, CacheWrite = 1_000_000, Output = 0 }) == .3m &&
            pricing.Estimate(peakEntry with { Model = "deepseek-v4-flash" }) == 1.506m);
        using (var deepSeekHandler = new CatalogHandler("""{"data":[{"id":"deepseek/deepseek-v4-pro","pricing":{"prompt":"0.000002","completion":"0.000004"}}]}"""))
        using (var deepSeekClient = new HttpClient(deepSeekHandler))
        using (var deepSeek = new Pricing(Path.Combine(root, "deepseek-prices"), deepSeekClient, () => priceTime))
        {
            await deepSeek.RefreshAsync();
            var pro = peakEntry with { Model = "deepseek-v4-pro", CacheRead = 0 };
            check("DeepSeek's bare model ID takes its own price, and the catalog ID keeps the catalog's",
                deepSeek.Estimate(pro) == 5.28m && deepSeek.Estimate(pro with { Model = "deepseek/deepseek-v4-pro" }) == 6m);
            check("A price added by hand for a DeepSeek model replaces its own peak and off-peak prices",
                deepSeek.TrySetManual("deepseek-v4-pro", new(.000001m, .000001m, 0, 0, 0), true, out _) &&
                deepSeek.Estimate(pro) == 2m && deepSeek.Estimate(pro with { Time = DateTimeOffset.Parse("2026-11-04T12:00:00Z") }) == 2m);
        }
        using (var cached = new Pricing(priceDirectory, priceClient, () => priceTime))
        {
            check("Downloaded catalog survives restart", cached.ModelCount == 4 + builtIn && cached.UpdatedAt == pricing.UpdatedAt);
            await cached.RefreshAsync();
            check("Restart with a fresh cache sends no request", handler.Calls == 1);
        }
        // After the clock was set back the saved catalog lies in the future: it is still used, marked as old, and asked for again at once.
        var setBackDirectory = Path.Combine(root, "prices-set-back");
        Directory.CreateDirectory(setBackDirectory);
        File.Copy(Path.Combine(priceDirectory, "model-prices.json"), Path.Combine(setBackDirectory, "model-prices.json"));
        using (var setBackHandler = new CatalogHandler(catalogJson) { Fail = true })
        using (var setBackClient = new HttpClient(setBackHandler))
        using (var setBack = new Pricing(setBackDirectory, setBackClient, () => priceTime.AddHours(-8)))
        {
            check("A catalog saved before the clock was set back is still used after a restart, marked as old",
                setBack.ModelCount == 4 + builtIn && setBack.LastError is null && setBack.IsStale);
            await setBack.RefreshAsync();
            check("That catalog is asked for again at once and kept when the request fails",
                setBackHandler.Calls == 1 && setBack.ModelCount == 4 + builtIn && setBack.LastError is not null);
        }

        // The editable layer is independent of downloaded prices and must survive refresh and restart.
        var manualDirectory = Path.Combine(root, "manual-prices");
        using var manualHandler = new CatalogHandler(catalogJson);
        using var manualHttp = new HttpClient(manualHandler);
        using var editable = new Pricing(manualDirectory, manualHttp, () => priceTime);
        await editable.RefreshAsync();
        var ownPrice = new TokenPrices(.000002m, .000009m, .0000002m, .0000025m, .000004m);
        check("A new manual model is persisted", editable.TrySetManual("local/new-model", ownPrice, false, out _));
        check("Manual model is immediately available for cost calculation", editable.Estimate(new TokenEntry("manual", priceTime, "new-model", 1_000_000, 0, 0, 0, 1_000_000, null)) == 11m);
        check("Duplicate model creation is case insensitive", !editable.TrySetManual("LOCAL/NEW-MODEL", ownPrice, false, out _));
        check("Remote aliases cannot be added as duplicate manual models", !editable.TrySetManual("claude-sonnet-4-5", ownPrice, false, out _));
        check("Manual editing uses the exact existing model", editable.TrySetManual("openai/gpt-6-astra", ownPrice, true, out _));
        manualHandler.Json = catalogJson.Replace("0.00001", "0.00008", StringComparison.Ordinal);
        await editable.RefreshAsync(true);
        check("Remote conflicts do not overwrite manually edited values", editable.Find("gpt-6-astra")!.Prices == ownPrice && editable.IsManual("openai/gpt-6-astra"));
        check("Manual additions remain after a remote refresh", editable.Find("local/new-model")!.Prices == ownPrice);
        check("Manual prices are not overridden by a remote long-context tier", editable.Find("gpt-6-astra")!.Tiers.Count == 0);
        check("Negative and malformed manual values are rejected", !editable.TrySetManual("local/invalid", ownPrice with { Input = -1 }, false, out _) && !editable.TrySetManual("bad model id", ownPrice, false, out _));
        check("Unavailable cache prices remain unspecified", editable.TrySetManual("local/without-cache", new(0, 0, null, null, null), false, out _) && editable.Find("local/without-cache")!.Prices.CacheRead is null);
        // 1M tokens of each cache kind; input 2 USD/M, output 8 USD/M.
        var cacheUse = (string model) => new TokenEntry("manual", priceTime, model, 0, 1_000_000, 1_000_000, 1_000_000, 0, null);
        check("Blank manual cache prices: reads cost nothing, both writes cost the input price",
            editable.TrySetManual("local/blank-cache", new(.000002m, .000008m, null, null, null), false, out _)
            && editable.Find("local/blank-cache")!.Prices.CacheRead is null && editable.Estimate(cacheUse("local/blank-cache")) == 4m);
        check("A blank one-hour cache write price follows the cache write price",
            editable.TrySetManual("local/write-only", new(.000002m, .000008m, null, .000003m, null), false, out _) && editable.Estimate(cacheUse("local/write-only")) == 6m);
        check("Manual cache prices entered as zero charge nothing",
            editable.TrySetManual("local/zero-cache", new(.000002m, .000008m, 0, 0, 0), false, out _) && editable.Estimate(cacheUse("local/zero-cache")) == 0m);
        check("A bare manual ID can be added before online discovery", editable.TrySetManual("future-model", ownPrice, false, out _));
        manualHandler.Json = """{"data":[{"id":"vendor/future-model","pricing":{"prompt":"0.0009","completion":"0.0009"}},{"id":"vendor/another-model","pricing":{"prompt":"0.000001","completion":"0.000002"}}]}""";
        await editable.RefreshAsync(true);
        check("Online discovery respects an existing bare manual ID", editable.Find("vendor/future-model")!.Prices == ownPrice && editable.Models.Count(m => m.Model.Contains("future-model", StringComparison.Ordinal)) == 1);
        check("Incremental refresh retains other catalog rows and adds new models", editable.Find("claude-sonnet-4.5") is not null && editable.Find("vendor/another-model") is not null);
        using (var restarted = new Pricing(manualDirectory, manualHttp, () => priceTime))
        {
            check("Manual values and models survive restart", restarted.Find("openai/gpt-6-astra")!.Prices == ownPrice && restarted.Find("local/new-model")!.Prices == ownPrice);
            await restarted.RefreshAsync();
            check("First refresh after restart still protects manual changes", restarted.Find("gpt-6-astra")!.Prices == ownPrice);
        }
        var damagedDirectory = Path.Combine(root, "damaged-manual"); Directory.CreateDirectory(damagedDirectory);
        File.WriteAllText(Path.Combine(damagedDirectory, "manual-model-prices.json"), "broken");
        using (var damaged = new Pricing(damagedDirectory, manualHttp))
            check("A corrupt manual file is preserved and cannot be overwritten by an empty replacement", damaged.ManualLoadWarning is not null && !damaged.TrySetManual("local/new", ownPrice, false, out _) && File.ReadAllText(Path.Combine(damagedDirectory, "manual-model-prices.json")) == "broken");
        var blockedDirectory = Path.Combine(root, "blocked-manual"); Directory.CreateDirectory(blockedDirectory);
        Directory.CreateDirectory(Path.Combine(blockedDirectory, "manual-model-prices.json.tmp"));
        using (var blocked = new Pricing(blockedDirectory, manualHttp))
            check("A failed manual write does not change the active catalog", !blocked.TrySetManual("local/new", ownPrice, false, out _) && blocked.Find("local/new") is null);

        var eventItem = UsageService.ParseCursorEvent(Json("""{"timestamp":"1789000000000","model":"composer-2.5","tokenUsage":{"inputTokens":100,"cacheReadTokens":900,"cacheWriteTokens":20,"outputTokens":30,"totalCents":3.45131}}"""));
        check("Cursor token categories are disjoint", eventItem!.Total == 1050);
        var billingItem = UsageService.ParseCursorBillingItem(Json("""{"billingItemId":"b-1","eventTime":"2026-11-02T03:20:43.357Z","product":"grok-bot","chargeCategory":"usage","usageType":"included","usage":{"cache-write-text-tokens":"17128","cached-prompt-text-tokens":"22031","completion-text-tokens":"664","prompt-text-tokens":"4","web-search-calls":"2"},"pricing":{"currency":"USD","contracted":"0.0000000000"},"totalTokens":"39827"}"""));
        check("A merged Cursor billing item keeps its token kinds apart and is named by its product",
            billingItem is { Key: "cursor:b-1", Model: "Grok Bot", Input: 4, CacheRead: 22031, CacheWrite: 17128, Output: 664, Total: 39827, ReportedCostUsd: null });
        check("A merged Cursor billing item outside the included usage keeps its amount and model",
            UsageService.ParseCursorBillingItem(Json("""{"billingItemId":"b-2","eventTime":"2026-11-02T03:20:43Z","product":"agent","chargeCategory":"usage","usageType":"on_demand","usage":{"prompt-text-tokens":"10"},"pricing":{"contracted":"0.0123000000"},"displayExtras":{"model":"composer-2.5"}}""")) is { Model: "composer-2.5", ReportedCostUsd: 0.0123m });
        check("A Cursor credit grant is not a usage record",
            UsageService.ParseCursorBillingItem(Json("""{"billingItemId":"b-3","eventTime":"2026-11-02T03:20:43Z","chargeCategory":"credit","usageType":"credits","usage":{},"pricing":{"contracted":"-5.0000000000"}}""")) is null);
        check("Cursor API cost cents converted", pricing.Estimate(eventItem!) == .0345131m);
        check("Reported cost is not marked as an estimate", pricing.Summarize([eventItem!]) is { Reported: 1, Estimated: 0, IsEstimate: false });
        TokenEntry Charged(int i, long input, long output, long write, long read, decimal perInput = 2, decimal perOutput = 6) =>
            new($"cursor:{i}", now, "grok-bot-default", input, read, write, 0, output, Math.Round((input * perInput + output * perOutput + write * 2 + read * .5m) / 1_000_000m, 7));
        var charged = new[] { Charged(1, 4, 215, 5954, 0), Charged(2, 120, 3000, 800, 90_000), Charged(3, 7, 40, 0, 12_000), Charged(4, 2000, 900, 15_000, 400_000), Charged(5, 1, 1, 1, 1), Charged(6, 50, 7000, 300, 1_000_000), Charged(7, 900, 20, 10, 5) };
        check("Prices behind API amounts are recovered", Pricing.FromReported(charged) is { Status: RecoveryStatus.Recovered, Records: 7 } recovery &&
            recovery.Prices == new TokenPrices(.000002m, .000006m, .0000005m, .000002m, null));
        check("Too few records are reported with their count", Pricing.FromReported(charged[..5]) is { Status: RecoveryStatus.TooFewRecords, Prices: null, Records: 5, Needed: 7 });
        check("A category without tokens has no recovered price", Pricing.FromReported(charged.Select(t => t with { CacheWrite = 0, ReportedCostUsd = t.ReportedCostUsd - t.CacheWrite * 2 / 1_000_000m })).Prices is { CacheWrite: null, CacheRead: .0000005m });
        check("Amounts that fixed prices cannot reproduce are reported as inconsistent",
            Pricing.FromReported(charged.Select((t, i) => i == 3 ? Charged(4, 2000, 900, 15_000, 400_000, 4, 12) : t)) is { Status: RecoveryStatus.Inconsistent, Prices: null });
        check("Repeated records cannot determine each price", Pricing.FromReported(Enumerable.Range(1, 8).Select(i => Charged(i, 10, 20, 30, 40))) is { Status: RecoveryStatus.Undetermined, Prices: null });
        check("Estimated records give no recovered prices", Pricing.FromReported(charged.Select(t => t with { ReportedCostUsd = null })) is { Status: RecoveryStatus.TooFewRecords, Records: 0 });

        var entry = new TokenEntry("test", now, "claude-fable-5-1", 1_000_000, 1_000_000, 1_000_000, 1_000_000, 1_000_000);
        check("Cache read and both cache durations priced", pricing.Estimate(entry) == 92.75m);
        check("Unknown model unpriced", pricing.Estimate(entry with { Model = "unreleased-unknown" }) is null);
        check("Model variant not assigned base price", pricing.Find("gpt-6-astra-pro") is null);
        check("Dated model matches exact base", pricing.Find("claude-sonnet-4-5-20250929")?.Prices.Input == .000003m);
        check("Unknown cache price is not invented", pricing.Estimate(entry with { Model = "claude-sonnet-4-5" }) is null);
        check("Token calculation is marked as an estimate", pricing.Summarize([entry]) is { Estimated: 1, IsEstimate: true });
        check("Mixed known and unknown costs retain incompleteness", pricing.Summarize([entry, entry with { Model = "unknown" }]) is { Estimated: 1, Unpriced: 1 });
        using (var agPricing = new Pricing(Path.Combine(root, "antigravity-prices")))
        {
            var agPrice = new TokenPrices(.000001m, .000002m, .0000001m, null, null);
            foreach (var name in new[] { "google/gemini-3.8-flash", "google/gemini-3.1-pro-preview", "anthropic/claude-sonnet-4.6", "openai/gpt-oss-120b" })
                agPricing.TrySetManual(name, agPrice, false, out _);
            var agEntry = new TokenEntry("ag:test", now, "gemini-3.8-flash", 1000, 100, 0, 0, 200);
            check("Antigravity reasoning suffixes use the base price", new[] { "gemini-3.8-flash-low", "google/gemini-3.1-pro-preview-high", "claude-sonnet-4.6-thinking", "openai/gpt-oss-120b-medium" }
                .All(name => agPricing.Estimate(agEntry with { Model = name }) == .00141m));
            check("Distinct or unknown variants remain unpriced", new[] { "gemini-3.8-flash:free-high", "other/gemini-3.8-flash-high" }
                .All(name => agPricing.Estimate(agEntry with { Model = name }) is null));
            check("Reasoning fallback is confined to Antigravity", agPricing.Estimate(agEntry with { Key = "other:test", Model = "gemini-3.8-flash-high" }) is null);
            check("Reasoning aliases do not change catalog lookup", agPricing.Find("gemini-3.8-flash-high") is null);
            check("Reported amount takes precedence", agPricing.Estimate(agEntry with { Model = "gemini-3.8-flash-high", ReportedCostUsd = 7m }) == 7m);
            check("Base price updates reach reasoning variants", agPricing.TrySetManual("google/gemini-3.8-flash", agPrice with { Input = .000002m }, true, out _) && agPricing.Estimate(agEntry with { Model = "gemini-3.8-flash-high" }) == .00241m);
            check("Explicit variant price takes precedence", agPricing.TrySetManual("google/gemini-3.8-flash-high", agPrice with { Input = .000003m }, false, out _) && agPricing.Estimate(agEntry with { Model = "gemini-3.8-flash-high" }) == .00341m);
            check("A blank cache price in a manual base price charges the input price", agPricing.Estimate(agEntry with { Model = "gemini-3.8-flash-low", CacheWrite = 1 }) == .002412m);
            var empty = new TokenEntry("ag:empty", now, "", 0, 0, 0, 0, 0);
            check("Empty steps do not mark totals incomplete", agPricing.Summarize([empty, agEntry]) is { Estimated: 1, Unpriced: 0 });
            check("Unknown model with real usage stays incomplete", agPricing.Summarize([empty with { Input = 1 }]) is { Unpriced: 1 });
            check("Empty model with reported cost is retained", agPricing.Summarize([empty with { ReportedCostUsd = 2m }]) is { Amount: 2m, Reported: 1 });
        }
        var longContext = new TokenEntry("long", now, "gpt-6-astra", 300_000, 0, 0, 0, 100);
        check("Remote long-context tier used", pricing.Estimate(longContext) == 6.0075m);
        check("Missing one-hour cache price stays unknown", pricing.Estimate(longContext with { CacheWriteHour = 10 }) is null);
        check("Zero-cost models remain valid", pricing.Estimate(longContext with { Model = "free-model:free" }) == 0);
        check("Free suffix never substituted for a paid model", pricing.Find("free-model") is null);

        priceTime = priceTime.AddHours(23);
        handler.Json = catalogJson.Replace("0.000003", "0.000004", StringComparison.Ordinal).Replace("vendor/dynamic-price", "vendor/new-catalog-model", StringComparison.Ordinal).Replace("\"-1\"", "\"0.000001\"", StringComparison.Ordinal);
        priceTime = priceTime.AddMinutes(59).AddSeconds(59);
        await pricing.RefreshAsync();
        check("Daily catalog request waits for the full 24 hours", handler.Calls == 1 && !pricing.IsStale);
        priceTime = priceTime.AddSeconds(1);
        await pricing.RefreshAsync();
        check("Price changes update without a new build", handler.Calls == 2 && pricing.Find("claude-sonnet-4-5")?.Prices.Input == .000004m);
        check("New remote models require no local list update", pricing.ModelCount == 5 + builtIn && pricing.Find("new-catalog-model") is not null);
        handler.Fail = true;
        await pricing.RefreshAsync(true);
        check("Network failure keeps last successful catalog", pricing.ModelCount == 5 + builtIn && pricing.LastError is not null && pricing.Find("claude-sonnet-4-5")?.Prices.Input == .000004m);
        await pricing.RefreshAsync();
        check("Network failure does not trigger an immediate catalog retry", handler.Calls == 3);
        priceTime = priceTime.AddMinutes(6); handler.Fail = false;
        await pricing.RefreshAsync();
        check("Network failure does not add a five-minute catalog retry", handler.Calls == 3 && pricing.LastError is not null);
        priceTime = priceTime.AddHours(23).AddMinutes(54);
        await pricing.RefreshAsync();
        check("Next daily catalog refresh recovers", handler.Calls == 4 && pricing.LastError is null);
        priceTime = priceTime.AddHours(-8);
        await pricing.RefreshAsync();
        check("A clock set back does not hold the daily catalog request until it catches up", handler.Calls == 5 && pricing.LastError is null);
        await pricing.RefreshAsync();
        check("After the clock was set back the daily wait counts from the new time", handler.Calls == 5);
        var cacheBefore = File.ReadAllText(Path.Combine(priceDirectory, "model-prices.json"));
        handler.Json = "{\"data\":[]}";
        await pricing.RefreshAsync(true);
        check("Empty remote response cannot erase valid prices", pricing.ModelCount == 5 + builtIn && File.ReadAllText(Path.Combine(priceDirectory, "model-prices.json")) == cacheBefore);
        using (var missing = new Pricing(Path.Combine(root, "no-cache"), priceClient, () => priceTime))
        {
            await missing.RefreshAsync();
            check("Offline first start has only the built-in prices", missing.ModelCount == builtIn && missing.Estimate(entry) is null &&
                missing.Estimate(peakEntry) == 1.506m && missing.LastError is not null);
            check("Reported costs do not depend on catalog availability", missing.Estimate(eventItem!) == .0345131m);
        }
    }

    private static JsonElement Json(string text) => JsonSerializer.Deserialize<JsonElement>(text);
}

sealed class CatalogHandler(string json) : HttpMessageHandler
{
    public string Json { get; set; } = json;
    public bool Fail { get; set; }
    public int Calls { get; private set; }
    public bool SawAuthorization { get; private set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // Only catalog requests are counted; the Moonshot AI endpoint requests that follow each update are not.
        if (request.RequestUri!.AbsolutePath == "/api/v1/models") Calls++;
        SawAuthorization |= request.Headers.Authorization is not null;
        return Task.FromResult(new HttpResponseMessage(Fail ? System.Net.HttpStatusCode.ServiceUnavailable : System.Net.HttpStatusCode.OK) { Content = new StringContent(Json) });
    }
}
