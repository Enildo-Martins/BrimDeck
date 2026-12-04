using System.Text.Json;
using BrimDeck.Core;

internal static class UsageLogTests
{
    public static void Run(string root, Action<string, bool> check)
    {
        var now = DateTimeOffset.Now;
        var codexRoot = Path.Combine(root, "codex"); var sessions = Path.Combine(codexRoot, "sessions"); Directory.CreateDirectory(sessions);
        string Event(DateTimeOffset timestamp, long total, long input, long cache, long output) => JsonSerializer.Serialize(new
        {
            timestamp, type = "event_msg", payload = new { type = "token_count", info = new
            { total_token_usage = new { total_tokens = total }, last_token_usage = new { input_tokens = input, cached_input_tokens = cache, cache_write_input_tokens = 10, output_tokens = output, reasoning_output_tokens = 5 } },
            rate_limits = new { limit_id = "codex", primary = new { used_percent = 10, window_minutes = 10080, resets_at = now.AddDays(1).ToUnixTimeSeconds() } } }
        });
        var first2 = Event(now.AddMinutes(-5), 120, 100, 80, 20);
        var duplicate = Event(now.AddMinutes(-4), 120, 100, 80, 20);
        var second = Event(now.AddMinutes(-3), 250, 110, 90, 20);
        string context = """{"type":"turn_context","payload":{"model":"gpt-6-astra"}}""";
        var quotaOnly = JsonSerializer.Serialize(new { timestamp = now.AddMinutes(-4), type = "event_msg", payload = new { type = "token_count", info = (object?)null } });
        File.WriteAllLines(Path.Combine(sessions, "session.jsonl"), [context, first2, duplicate, quotaOnly, duplicate, second, "{\"type\":\"token_count\",broken"]);
        File.WriteAllLines(Path.Combine(sessions, "fork.jsonl"), [context, first2]);
        var logs = new LogReader();
        var parsed = logs.Read(ProviderId.Codex, codexRoot, now);
        check("Codex duplicate snapshots and forks deduplicated", parsed.Entries.Count == 2);
        check("Quota-only event does not reset deduplication", parsed.Entries.Sum(x => x.Output) == 40);
        check("Codex cache input not double counted; reasoning not added", parsed.Entries.Sum(x => x.Total) == 270);
        check("Codex model context retained", parsed.Entries.All(x => x.Model == "gpt-6-astra"));
        check("Malformed JSONL reported, valid rows retained", parsed.UsageNote.Contains("未能读取") && parsed.Entries.Count == 2);
        check("Cached reads stable", logs.Read(ProviderId.Codex, codexRoot, now).Entries.Count == 2);
        var older = Event(now.AddDays(-45), 90, 30, 10, 5);
        var oldFile = Path.Combine(sessions, "older.jsonl");
        File.WriteAllLines(oldFile, [context, older]);
        File.SetLastWriteTimeUtc(oldFile, now.AddDays(-45).UtcDateTime);
        check("Default history skips files outside 30 days", logs.Read(ProviderId.Codex, codexRoot, now).Entries.Count == 2);
        check("Custom dates read older files", logs.Read(ProviderId.Codex, codexRoot, now, now.LocalDateTime.Date.AddDays(-60)).Entries.Count == 3);
        File.AppendAllText(Path.Combine(sessions, "fork.jsonl"), Event(now.AddDays(-40), 80, 25, 10, 5) + Environment.NewLine);
        _ = logs.Read(ProviderId.Codex, codexRoot, now);
        check("An earlier date reparses cached files without dropping older entries", logs.Read(ProviderId.Codex, codexRoot, now, now.LocalDateTime.Date.AddDays(-60)).Entries.Count == 4);
        File.AppendAllText(Path.Combine(sessions, "session.jsonl"), Event(now.AddMinutes(-1), 370, 100, 80, 20) + Environment.NewLine);
        check("Appended logs invalidate cache", logs.Read(ProviderId.Codex, codexRoot, now).Entries.Count == 3);
        var claudeRoot = Path.Combine(root, "claude"); var projects = Path.Combine(claudeRoot, "projects"); Directory.CreateDirectory(projects);
        string ClaudeEvent(long output) => JsonSerializer.Serialize(new { timestamp = now.AddMinutes(-1), type = "assistant", message = new { id = "same-message", model = "claude-sonnet-4-6", usage = new { input_tokens = 100, cache_read_input_tokens = 200, cache_creation_input_tokens = 30, cache_creation = new { ephemeral_1h_input_tokens = 10 }, output_tokens = output } } });
        File.WriteAllLines(Path.Combine(projects, "session.jsonl"), [ClaudeEvent(10), ClaudeEvent(40)]);
        var claude = logs.Read(ProviderId.Claude, claudeRoot, now);
        check("Claude streamed messages use complete counters once", claude.Entries.Count == 1 && claude.Entries.Single().Total == 370);
        check("Claude 1-hour writes separated", claude.Entries.Single().CacheWriteHour == 10 && claude.Entries.Single().CacheWrite == 20);
        // Lines over the reader's limit are skipped and counted once, when complete; lines under it grow the buffer.
        string Padded(string id, int padding) => JsonSerializer.Serialize(new { timestamp = now.AddMinutes(-1), type = "assistant", pad = new string('x', padding),
            message = new { id, model = "claude-sonnet-4-6", usage = new { input_tokens = 1, output_tokens = 1 } } });
        var longRoot = Path.Combine(root, "long-lines"); var longProjects = Path.Combine(longRoot, "projects"); Directory.CreateDirectory(longProjects);
        var longFile = Path.Combine(longProjects, "session.jsonl");
        File.WriteAllLines(longFile, [Padded("before", 10), Padded("too-long", 20_000), Padded("after", 10)]);
        var smallReader = new LogReader(4096);
        var skippedRead = smallReader.Read(ProviderId.Claude, longRoot, now);
        check("A line over the limit is skipped and the lines around it are read",
            skippedRead.Entries.Select(e => e.Key).SequenceEqual(["claude:before", "claude:after"]) && skippedRead.UsageNote.Contains("1 处记录未能读取"));
        File.AppendAllText(longFile, Padded("unfinished", 20_000)[..15_000]);
        var unfinished = smallReader.Read(ProviderId.Claude, longRoot, now);
        check("A long line still being written is not counted yet", unfinished.Entries.Count == 2 && unfinished.UsageNote.Contains("1 处记录未能读取"));
        File.AppendAllText(longFile, Padded("unfinished", 20_000)[15_000..] + "\n" + Padded("last", 10) + "\n");
        var finished = smallReader.Read(ProviderId.Claude, longRoot, now);
        check("A long line is counted once it is complete and reading goes on after it",
            finished.Entries.Count == 3 && finished.Entries.Any(e => e.Key == "claude:last") && finished.UsageNote.Contains("2 处记录未能读取"));
        File.WriteAllLines(Path.Combine(longProjects, "large.jsonl"), [Padded("large", 3_000_000)]);
        check("A line longer than the first buffer but under the limit is read whole",
            new LogReader().Read(ProviderId.Claude, longRoot, now).Entries.Any(e => e.Key == "claude:large"));
        // A long line without usage, such as a tool result or an attached file, is dropped without counting.
        var quietRoot = Path.Combine(root, "quiet-lines"); Directory.CreateDirectory(Path.Combine(quietRoot, "projects"));
        File.WriteAllLines(Path.Combine(quietRoot, "projects", "session.jsonl"),
            [Padded("q1", 10), JsonSerializer.Serialize(new { type = "user", content = new string('x', 20_000) }), Padded("q2", 10)]);
        var quiet = new LogReader(4096).Read(ProviderId.Claude, quietRoot, now);
        check("A long line without usage is dropped quietly", quiet.Entries.Count == 2 && quiet.UsageComplete && !quiet.UsageNote.Contains("未能读取"));
        // "usage" starts 4 bytes before the end of the first 4096-byte read, so the key is split between two reads.
        File.WriteAllLines(Path.Combine(quietRoot, "projects", "session.jsonl"),
            ["{\"p\":\"" + new string('x', 4084) + "\",\"usage\":1,\"q\":\"" + new string('y', 10_000) + "\"}"]);
        var split = new LogReader(4096).Read(ProviderId.Claude, quietRoot, now);
        check("A dropped line whose usage key is split between two reads is still counted", !split.UsageComplete && split.UsageNote.Contains("1 处记录未能读取"));
        // The limit is the one given, not the size of the array the pool hands out (8192 for 5000).
        string near = Padded("near", 4_700), over = Padded("over", 5_900);
        File.WriteAllLines(Path.Combine(quietRoot, "projects", "session.jsonl"), [near, over]);
        var exact = new LogReader(5000).Read(ProviderId.Claude, quietRoot, now);
        check("The line limit is exactly the one given",
            near.Length < 5000 && over.Length is > 5000 and < 8192 && exact.Entries.Select(e => e.Key).SequenceEqual(["claude:near"]) && exact.UsageNote.Contains("1 处记录未能读取"));
        // A WSL distribution's file system: a user's .claude and .codex folders, and a user without any.
        var wslRoot = Path.Combine(root, "wsl-distribution");
        var wslClaude = Path.Combine(wslRoot, "home", "dev", ".claude"); Directory.CreateDirectory(Path.Combine(wslClaude, "projects"));
        Directory.CreateDirectory(Path.Combine(wslRoot, "home", "dev", ".codex")); Directory.CreateDirectory(Path.Combine(wslRoot, "home", "guest"));
        var wslHomes = WslLocations.Homes("Test", wslRoot);
        check("WSL homes list only users with Claude or Codex records", wslHomes.Count == 1 && wslHomes[0].Claude == wslClaude && wslHomes[0].Codex.EndsWith(".codex"));
        File.WriteAllLines(Path.Combine(wslClaude, "projects", "wsl.jsonl"), [JsonSerializer.Serialize(new { timestamp = now.AddMinutes(-2), type = "assistant", message = new { id = "wsl-message", model = "claude-sonnet-4-6", usage = new { input_tokens = 7, output_tokens = 3 } } })]);
        var withWsl = logs.Read(ProviderId.Claude, [wslHomes[0].Claude], now, null, "WSL");
        check("WSL records are read from their own folders", withWsl.Entries.Count == 1 && withWsl.Entries.Single().Total == 10 && withWsl.UsageNote.StartsWith("WSL"));
        check("WSL records are left out unless asked for", logs.Read(ProviderId.Claude, claudeRoot, now).Entries.Count == 1);
        // The parsed Claude entry: input 100, cache read 200, cache write 20, one-hour cache write 10, output 40.
        using (var claudePricing = new Pricing(Path.Combine(root, "claude-prices")))
        {
            const decimal M = 1_000_000m;
            var claudeEntry = claude.Entries.Single();
            bool Priced(TokenPrices prices, bool replace, decimal perMillion) =>
                claudePricing.TrySetManual("claude-sonnet-4-6", prices, replace, out _) && claudePricing.Estimate(claudeEntry) == perMillion / M;
            check("A parsed Claude one-hour write follows a manual cache write price when left blank",
                Priced(new(3 / M, 15 / M, null, 3.75m / M, null), false, 100 * 3 + 20 * 3.75m + 10 * 3.75m + 40 * 15));
            check("A parsed Claude one-hour write falls back to the input price when both writes are blank",
                Priced(new(3 / M, 15 / M, null, null, null), true, 100 * 3 + 20 * 3 + 10 * 3 + 40 * 15));
            check("A parsed Claude one-hour write uses its own manual price when filled",
                Priced(new(3 / M, 15 / M, null, 3.75m / M, 6 / M), true, 100 * 3 + 20 * 3.75m + 10 * 6 + 40 * 15));
        }
        check("Missing source is unavailable, not zero", !logs.Read(ProviderId.Claude, Path.Combine(root, "missing"), now).UsageAvailable);
    }
}
