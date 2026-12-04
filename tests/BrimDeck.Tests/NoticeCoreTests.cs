using System.Text.Json;
using System.Text.Json.Nodes;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

internal static class NoticeCoreTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 22, 12, 0, 0, TimeSpan.Zero);

    public static void Run(string root, Action<string, bool> check)
    {
        Hub(check);
        LateAndRestart(root, check);
        NoticeAttentionTests.Run(check);
        History(root, check);
        Switches(check);
        SwitchesRestart(root, check);
        AgentSources(check);
        Intake(check);
        Pages(check);
        SettingsValues(root, check);
        NoticeHistoryTests.Run(root, check);
        NoticeSenderTests.Run(check);
        NoticeTextTests.Run(check);
        NoticeSourceRulesTests.Run(check);
    }

    private static NoticeInput Input(string instance, string app = "windows:Chat", string title = "Hi", string body = "Body", string? replace = null,
        string? eventId = null, double? progress = null, NoticeCategory category = NoticeCategory.Message, NoticePriority hint = NoticePriority.Normal) => new()
    {
        Origin = NoticeOrigin.Windows, AppKey = app, AppName = app.Split(':')[^1], InstanceKey = instance, Title = title, Body = body,
        ReplaceKey = replace, EventId = eventId, Progress = progress, Category = category, PriorityHint = hint
    };

    private static void Hub(Action<string, bool> check)
    {
        var rules = new Dictionary<string, NoticeAppRule>();
        var hub = new NoticeHub(key => rules.GetValueOrDefault(key));
        int changes = 0, saves = 0; hub.Changed += () => changes++; hub.Persist += _ => saves++;
        var first = hub.Receive(Input("a"), T0);
        check("A new notice is accepted and shown", first.Receipt == NoticeReceipt.Accepted && first.Present && hub.Notices.Count == 1 && hub.UnviewedCount == 1 && changes == 1 && saves == 1);
        hub.Receive(Input("b", eventId: "e1"), T0);
        var retry = hub.Receive(Input("c", eventId: "e1"), T0.AddSeconds(1));
        check("A retry with the same event id is a duplicate", retry.Receipt == NoticeReceipt.Duplicate && hub.Notices.Count == 2);
        check("The same event id from another application is not a duplicate", hub.Receive(Input("d", app: "cli:x", eventId: "e1"), T0).Receipt == NoticeReceipt.Accepted);
        check("A kept notice still recognizes its event id after ten minutes", hub.Receive(Input("e", eventId: "e1"), T0.AddMinutes(11)).Receipt == NoticeReceipt.Duplicate);
        hub.Delete(hub.FindInstance("b")!.Id);
        check("Event ids are forgotten after ten minutes once no kept notice has them", hub.Receive(Input("e", eventId: "e1"), T0.AddMinutes(11)).Receipt == NoticeReceipt.Accepted);

        var task = hub.Receive(Input("t1", app: "cli:make", title: "Build", replace: "build", progress: .1, category: NoticeCategory.Task), T0);
        var progress = hub.Receive(Input("t2", app: "cli:make", title: "Build", replace: "build", progress: .6, category: NoticeCategory.Task), T0.AddSeconds(2));
        check("A progress update changes the notice without showing it again", progress.Receipt == NoticeReceipt.Updated && !progress.Present && progress.Notice == task.Notice
            && task.Notice!.Progress == .6);
        var done = hub.Receive(Input("t3", app: "cli:make", title: "Build", replace: "build", category: NoticeCategory.Success), T0.AddSeconds(4));
        check("Finishing the task shows it again", done.Receipt == NoticeReceipt.Updated && done.Present && task.Notice!.Progress is null && task.Notice.Category == NoticeCategory.Success && hub.Notices[0] == task.Notice);
        check("The same replace key from another application is a different notice", hub.Receive(Input("t4", app: "cli:other", replace: "build"), T0).Receipt == NoticeReceipt.Accepted);
        check("The same title and body are not taken for duplicates", hub.Receive(Input("x1"), T0).Receipt == NoticeReceipt.Accepted && hub.Receive(Input("x2"), T0).Receipt == NoticeReceipt.Accepted);

        rules["windows:Muted"] = new NoticeAppRule { Key = "windows:Muted", Level = NoticeLevel.Silent };
        rules["windows:Off"] = new NoticeAppRule { Key = "windows:Off", Enabled = false };
        var muted = hub.Receive(Input("m", app: "windows:Muted"), T0);
        check("An application set to list only: its notice is kept but not shown", muted.Receipt == NoticeReceipt.Accepted && !muted.Present);
        int before = hub.Notices.Count;
        check("A disabled application's notice is filtered out entirely", hub.Receive(Input("o", app: "windows:Off"), T0).Receipt == NoticeReceipt.Filtered && hub.Notices.Count == before);
        check("A sender cannot raise its own notice's priority", hub.Receive(Input("h", hint: NoticePriority.High), T0).Notice!.Priority == NoticePriority.Normal);
        var low = hub.Receive(Input("l", hint: NoticePriority.Low), T0);
        check("A low priority hint keeps the notice quiet", low.Notice!.Priority == NoticePriority.Low && !low.Present);
        check("An alert is high priority unless its sender lowered it", NoticeHub.AlertPriority(NoticePriority.Normal) == NoticePriority.High && NoticeHub.AlertPriority(NoticePriority.Low) == NoticePriority.Low);
        var listed = new NoticeHub(key => null, key => key != "windows:Unlisted");
        check("A source that is not received is filtered and still remembered, for the settings to offer it",
            listed.Receive(Input("u", app: "windows:Unlisted"), T0).Receipt == NoticeReceipt.Filtered && listed.Notices.Count == 0 && listed.KnownApps.Any(app => app.Key == "windows:Unlisted"));

        hub.SourceRemoved("a");
        var gone = hub.FindInstance("a")!;
        check("A notice removed at its source is kept, marked as gone", !gone.SourcePresent && hub.Notices.Contains(gone));
        var unread = hub.Notices.Where(n => !n.Viewed).Take(2).ToList();
        hub.MarkViewed(unread.Select(n => n.Id));
        check("Marking selected notices as read leaves the other unread notices",
            unread.All(n => n.Viewed) && hub.UnviewedCount > 0);
        hub.MarkAllViewed();
        check("Marking all as read clears the unread count", hub.UnviewedCount == 0);

        var loaded = new NoticeHub();
        var saved = new Notice { InstanceKey = "k", AppKey = "windows:A", Title = "t", ReceivedAt = T0, Capabilities = NoticeCapabilities.Actions | NoticeCapabilities.OpenApp };
        loaded.Load([saved, saved, new Notice { Id = "", ReceivedAt = T0 }, new Notice { InstanceKey = "old", ReceivedAt = T0.AddDays(-3) }], [], T0.AddMinutes(1));
        check("Loaded notices are deduplicated, pruned and no longer present at their source", loaded.Notices.Count == 1 && !loaded.Notices[0].SourcePresent
            && loaded.Notices[0].Capabilities == NoticeCapabilities.OpenApp);

        var bodyOnly = NoticeHub.Words(Input("b", title: "", body: "First line\nSecond"));
        check("A body without title gives its first line as the title", bodyOnly.Title == "First line" && bodyOnly.Body == "Second");
    }

    // A Claude Code hook in WSL: brim-notify with one replace key per session, through the distribution's agent.
    private static NoticeMessage Hook(string eventId, string body, DateTimeOffset created, long? ageMs, string category = "success") => new()
    {
        Origin = "cli", AppName = "Claude Code", Title = "Claude Code · demo", Body = body, Category = category, ReplaceId = "claude-code:s1",
        EventId = eventId, CreatedAt = created, AgeMs = ageMs
    };

    // BrimDeck restarted: the saved notices come back, then the WSL hook keeps sending, early or late.
    private static void LateAndRestart(string root, Action<string, bool> check)
    {
        var before = new NoticeHub();
        var first = before.Receive(NoticeIntake.FromAgent(Hook("ev1", "done", T0, 0), "Ubuntu", false), T0);
        check("A fresh hook notice is shown and keeps its event id", first.Present && first.Notice!.EventId == "ev1");
        var history = new NoticeHistory(Path.Combine(root, "notices-restart"), new NoticeHistory.PlainProtector());
        history.Save(before.Notices, before.KnownApps);
        history.Load(out var saved, out var apps);
        check("A notice's event id is saved with it", saved.Single().EventId == "ev1");
        history.Delete();

        var now = T0.AddMinutes(38);
        var hub = new NoticeHub();
        hub.Load(saved, apps, now);
        hub.MarkAllViewed();
        var again = hub.Receive(NoticeIntake.FromAgent(Hook("ev1", "done", T0, 0), "Ubuntu", false), now);
        check("A message recorded before the restart is a duplicate after it", again.Receipt == NoticeReceipt.Duplicate && !again.Present
            && hub.Notices.Count == 1 && hub.UnviewedCount == 0);

        var late = hub.Receive(NoticeIntake.FromAgent(Hook("ev2", "waiting", T0, 38 * 60_000L, "info"), "Ubuntu", false), now);
        check("A message that waited 38 minutes is recorded, unviewed, but not shown", late.Receipt == NoticeReceipt.Updated && !late.Present && late.Reason == "late"
            && hub.Notices.Single().Body == "waiting" && hub.UnviewedCount == 1);

        // The distribution's clock is 10 minutes behind Windows': its own age says the message is fresh.
        now = now.AddMinutes(1);
        var fresh = hub.Receive(NoticeIntake.FromAgent(Hook("ev3", "done again", now.AddMinutes(-10), 0), "Ubuntu", false), now);
        check("A fresh message is shown even when the distribution's clock is off", fresh.Present && fresh.Receipt == NoticeReceipt.Updated);
        check("An update shown now reads as just arrived, not as old as the notice it replaced", fresh.Notice!.ReceivedAt == now
            && fresh.Notice.EventId == "ev3" && NoticeText.Relative(fresh.Notice.ReceivedAt, now) == Loc.T("刚刚", "Just now"));
        var oldAgent = hub.Receive(NoticeIntake.FromAgent(new NoticeMessage { Origin = "cli", Title = "x", EventId = "ev4", CreatedAt = now.AddHours(-2) }, "Ubuntu", false), now);
        check("A distribution's creation time alone is not trusted to hold a notice back", oldAgent.Present);

        var windowsCli = hub.Receive(NoticeIntake.FromPipe(new NoticeMessage { Title = "late", EventId = "w1", CreatedAt = now.AddMinutes(-38) }), now);
        check("A late message from a sender on Windows' clock is judged by its creation time", windowsCli.Receipt == NoticeReceipt.Accepted && !windowsCli.Present
            && hub.Receive(NoticeIntake.FromPipe(new NoticeMessage { Title = "now", EventId = "w2", CreatedAt = now.AddSeconds(-2) }), now).Present);

        var input = NoticeIntake.FromAgent(Hook("ev5", "x", now, 2 * 60_000L), "Ubuntu", false);
        check("A high priority message may be later than a normal one", NoticeHub.Late(input, NoticePriority.Normal, now) && !NoticeHub.Late(input, NoticePriority.High, now)
            && NoticeHub.Late(input with { Age = TimeSpan.FromMinutes(6) }, NoticePriority.High, now));
        check("Time-kind notices and Windows' notices keep their own rules", !NoticeHub.Late(input with { Timing = new NoticeTiming { Kind = NoticeTimeKind.Countdown } }, NoticePriority.Normal, now)
            && NoticeHub.Late(input with { Timing = new NoticeTiming { Kind = NoticeTimeKind.Mail } }, NoticePriority.Normal, now)
            && !NoticeHub.Late(Input("w") with { CreatedAt = now.AddHours(-1) }, NoticePriority.Normal, now));

        var message = new NoticeMessage { Title = "t", CreatedAt = now.AddSeconds(-90) };
        NoticeProtocol.Stamp(message, now);
        var stamped = new NoticeMessage { Title = "t" };
        NoticeProtocol.Stamp(stamped, now);
        check("A sender stamps a message's age by its own clock", message.AgeMs == 90_000 && stamped.CreatedAt == now && stamped.AgeMs == 0
            && NoticeProtocol.Deserialize(NoticeProtocol.Serialize(message))!.AgeMs == 90_000);
        check("A negative age is refused", NoticeProtocol.Validate(new NoticeMessage { Title = "t", AgeMs = -1 }) == "bad-age");
    }

    private static void History(string root, Action<string, bool> check)
    {
        var folder = Path.Combine(root, "notices");
        var history = new NoticeHistory(folder, new NoticeHistory.PlainProtector());
        check("A missing history file is empty", history.Load(out var none, out _) == NoticeHistoryState.Empty && none.Count == 0);
        var notice = new Notice { InstanceKey = "k", AppKey = "wsl:Ubuntu:make", AppName = "make", Title = "构建", Body = "完成", ReceivedAt = T0, Category = NoticeCategory.Success, Progress = .5,
            Actions = [new("open", "Open")], Viewed = true, AgendaDismissed = true };
        history.Save([notice], [new NoticeKnownApp { Key = "wsl:Ubuntu:make", Name = "make", LastSeen = T0 }]);
        var raw = File.ReadAllBytes(history.FilePath);
        check("The history file is written through the protector", raw.AsSpan(0, 4).SequenceEqual("BDN1"u8) && raw.AsSpan(4, 5).SequenceEqual("PLAIN"u8) && !File.Exists(history.FilePath + ".tmp"));
        var state = history.Load(out var notices, out var apps);
        check("Saved notices load back", state == NoticeHistoryState.Loaded && notices.Single().Title == "构建" && notices[0].Category == NoticeCategory.Success
            && notices[0].Actions.Single().Key == "open" && notices[0].Viewed && notices[0].AgendaDismissed && apps.Single().Name == "make");
        File.WriteAllBytes(history.FilePath, [.. "BDN1"u8, 1, 2, 3]);
        check("A file that cannot be decrypted is reported, not thrown", history.Load(out _, out _) == NoticeHistoryState.Unreadable);
        File.WriteAllBytes(history.FilePath, "garbage"u8.ToArray());
        check("A file of another format is reported", history.Load(out _, out _) == NoticeHistoryState.Unreadable);
        File.WriteAllBytes(history.FilePath, [.. "BDN1"u8, .. "PLAIN"u8, .. "{not json"u8]);
        check("A file with broken contents is reported", history.Load(out _, out _) == NoticeHistoryState.Unreadable);
        history.Delete();
        check("Deleting removes the file", !File.Exists(history.FilePath));
        history.Save([notice], [], wanted: () => false);
        check("A save no longer wanted when it writes leaves no file", !File.Exists(history.FilePath) && !File.Exists(history.FilePath + ".tmp"));
        var writers = Enumerable.Range(0, 8).Select(i => Task.Run(() => history.Save([notice], []))).ToArray();
        bool together = true;
        try { Task.WaitAll(writers); } catch (AggregateException) { together = false; }
        check("Saves at the same time take turns instead of failing", together && history.Load(out var last, out _) == NoticeHistoryState.Loaded && last.Count == 1);
        // A background save whose list was copied before the exit save, but which reaches the file after it.
        var stale = notice.Copy(); stale.Title = "旧";
        var fresh = notice.Copy(); fresh.Title = "新";
        long copiedFirst = history.NextOrder();
        history.Save([fresh], []);
        history.Save([stale], [], order: copiedFirst);
        check("A list copied earlier never replaces one copied later", history.Load(out var kept, out _) == NoticeHistoryState.Loaded && kept.Single().Title == "新");
        history.Save([stale], []);
        check("A list copied after that is written again", history.Load(out kept, out _) == NoticeHistoryState.Loaded && kept.Single().Title == "旧");
        history.Delete();
    }

    // The two switches of each profile (DeckSettings.NoticeIsland, NoticesPage) and the files saved while one switch every profile
    // shared received notices (SettingsMigrations.NoticeSwitchesPerProfile).
    private static void Switches(Action<string, bool> check)
    {
        var fresh = new DeckSettings();
        check("Switches: both are on for a new user, so notices are received", fresh.NoticeIsland && fresh.NoticesPage && fresh.NoticesEnabled);
        check("Switches: either one alone receives notices", new DeckSettings { NoticesPage = false }.NoticesEnabled && new DeckSettings { NoticeIsland = false }.NoticesEnabled
            && !new DeckSettings { NoticeIsland = false, NoticesPage = false }.NoticesEnabled);
        var current = Guid.NewGuid();
        var shared = new DeckSettings { NoticeIsland = false, NoticesPage = false, CurrentProfile = current,
            Profiles = [new() { Id = current, Name = "A" }, new() { Name = "B", Values = new JsonObject { ["NoticeIsland"] = true, ["NoticesPage"] = false } }] };
        check("Switches: a profile not in use that shows notices keeps them received", shared.NoticesEnabled && !shared.NoticeIsland);
        shared.Profiles[1].Values = new JsonObject { ["NoticeIsland"] = false, ["NoticesPage"] = false };
        check("Switches: with every switch of every profile off, none is received", !shared.NoticesEnabled);
        check("Switches: both belong to each profile, and whether notices are received is not saved", Profiles.IsProfileKey(nameof(DeckSettings.NoticeIsland))
            && Profiles.IsProfileKey(nameof(DeckSettings.NoticesPage)) && !JsonSerializer.SerializeToNode(new DeckSettings { NoticeIsland = true })!.AsObject().ContainsKey("NoticesEnabled"));

        Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid();
        string Old(bool received, bool island) => $$$"""
            {"AppVersion":"1.3.3","NoticesEnabled":{{{(received ? "true" : "false")}}},"NoticeIsland":{{{(island ? "true" : "false")}}},"NoticeScreen":2,"NoticesPage":true,
             "CurrentProfile":"{{{a}}}","Profiles":[{"Id":"{{{a}}}","Name":"A","Values":{"NoticesPage":true}},{"Id":"{{{b}}}","Name":"B","Values":{"NoticesPage":false}},
             {"Id":"{{{c}}}","Name":"C","Values":{}}]}
            """;
        DeckSettings Read(string json) => SettingsMigrations.Read(json, new Version(1, 3, 3), out _);
        var on = Read(Old(true, true));
        check("Migration: with notices on, every profile shows them on the island and keeps its page", on.NoticeIsland && on.NoticesPage && on.NoticesEnabled
            && Profiles.For(on, b) is { NoticeIsland: true, NoticesPage: false } && Profiles.For(on, c) is { NoticeIsland: true, NoticesPage: true });
        var pageOnly = Read(Old(true, false));
        check("Migration: the shared island switch off is off in every profile", !pageOnly.NoticeIsland && pageOnly.NoticesPage && Profiles.For(pageOnly, b) is { NoticeIsland: false, NoticesPage: false });
        var never = Read(Old(false, true));
        check("Migration: with notices off, both switches of every profile are off, as they read", !never.NoticeIsland && !never.NoticesPage && !never.NoticesEnabled
            && Profiles.For(never, b) is { NoticeIsland: false, NoticesPage: false } && Profiles.For(never, c) is { NoticeIsland: false, NoticesPage: false });
        var later = Read("""{"AppVersion":"1.3.3","NoticeIsland":false,"NoticesPage":true}""");
        check("Migration: a file written without the shared switch is left as it is", later.NoticesPage && !later.NoticeIsland && later.NoticesEnabled);
    }

    // The migrations that run on every read, through the store across restarts: a file of the same version keeps the keys this build
    // does not know, but not those a migration has removed, so each migration converts a file once and the user's later changes stay.
    private static void SwitchesRestart(string root, Action<string, bool> check)
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        var folder = Path.Combine(root, "notice-switches-restart");
        Directory.CreateDirectory(folder);
        SettingsStore Store() => new(folder, "1.3.3");
        void Write(bool received) => File.WriteAllText(Path.Combine(folder, "settings.json"), $$$"""
            {"AppVersion":"1.3.3","NoticesEnabled":{{{(received ? "true" : "false")}}},"NoticeIsland":true,"NoticeScreen":2,"NoticesPage":true,"NoticeAlign":1,
             "CurrentProfile":"{{{a}}}","Profiles":[{"Id":"{{{a}}}","Name":"A","Values":{"NoticesPage":true}},{"Id":"{{{b}}}","Name":"B","Values":{"NoticesPage":true}}]}
            """);
        JsonObject Saved() => JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(folder, "settings.json")))!.AsObject();
        static void SetOther(DeckSettings settings, Guid id, string key, bool value) => settings.Profiles.Single(profile => profile.Id == id).Values![key] = value;

        Write(received: false);
        var store = Store();
        var off = store.Load();
        check("Restart: a file with notices off reads with every switch off", !off.NoticeIsland && !off.NoticesPage && Profiles.For(off, b) is { NoticeIsland: false, NoticesPage: false });
        off.NoticeIsland = true; off.NoticesPage = true; SetOther(off, b, "NoticeIsland", true); SetOther(off, b, "NoticesPage", true);
        store.Save(off);
        var file = Saved();
        check("Restart: the keys the migration removed are not written back", !file.ContainsKey("NoticesEnabled") && !file.ContainsKey("NoticeScreen"));
        var reopened = Store().Load();
        check("Restart: notices switched on after an old file with notices off stay on", reopened.NoticeIsland && reopened.NoticesPage
            && Profiles.For(reopened, b) is { NoticeIsland: true, NoticesPage: true });

        Write(received: true);
        store = Store();
        var on = store.Load();
        var migrated = SettingsMigrations.Read(System.IO.File.ReadAllText(Path.Combine(folder, "settings.json")), new Version(1, 3, 3), out _);
        check("Restart: a file with notices on reads as the migration converts it", on.NoticeIsland && on.NoticesPage && migrated.NoticeIsland && migrated.NoticesPage
            && Profiles.For(on, b) is { NoticeIsland: true, NoticesPage: true } && Profiles.For(migrated, b) is { NoticeIsland: true, NoticesPage: true });
        store.Save(on);
        var unchanged = Store().Load();
        check("Restart: saved without changes, it reads the same again", unchanged.NoticeIsland && unchanged.NoticesPage && Profiles.For(unchanged, b) is { NoticeIsland: true, NoticesPage: true });
        var again = Store();
        var before = again.Load();
        SetOther(before, b, "NoticeIsland", false);
        again.Save(before);
        var other = Store().Load();
        check("Restart: a profile not in use keeps its own island switch off", Profiles.For(other, b) is { NoticeIsland: false, NoticesPage: true } && other.NoticeIsland);
        file = Saved();
        check("Restart: a key no migration reads is still written back for another build of the version", (int?)file["NoticeAlign"] == 1);

        // The two-line clock and the agents' rules: converted once, and the user's choice afterwards is kept.
        System.IO.File.WriteAllText(Path.Combine(folder, "settings.json"), """
            {"AppVersion":"1.3.3","ClockStyle":1,"NoticeApps":[{"Key":"cli:Codex","Name":"Codex","Enabled":false},{"Key":"cli:deploy","Name":"deploy","Enabled":false}]}
            """);
        store = Store();
        var clock = store.Load();
        check("Restart: the two-line clock reads as the minimal one with the date", clock.ClockStyle == ClockStyle.Minimal && clock.ClockDate);
        clock.ClockDate = false;
        store.Save(clock);
        var clockAgain = Store().Load();
        var rules = clockAgain.NoticeApps.Select(rule => rule.Key).ToList();
        check("Restart: the date switched off after that stays off, and the agents' old rule stays gone",
            clockAgain.ClockStyle == ClockStyle.Minimal && !clockAgain.ClockDate && !rules.Contains("cli:Codex") && rules.Contains("cli:deploy"));
    }

    // The command line's sources a coding agent's hook sends under (NoticeKnownApp.Agent), which the "应用" page leaves to the
    // "AI 编程工具" page, and the rules kept for them from before (SettingsMigrations.AgentNoticeRules).
    private static void AgentSources(Action<string, bool> check)
    {
        var hub = new NoticeHub(_ => null);
        hub.Receive(Input("a", app: "cli:Codex", replace: "agent-done:codex:s1"), T0);
        hub.Receive(Input("b", app: "cli:deploy"), T0);
        hub.Receive(Input("c", app: "cli:Codex"), T0.AddSeconds(1));
        bool Agent(NoticeHub from, string key) => from.KnownApps.Single(app => app.Key == key).Agent;
        check("Agent sources: a hook's notice marks its source, and a later plain one does not unmark it", Agent(hub, "cli:Codex") && !Agent(hub, "cli:deploy"));
        var loaded = new NoticeHub(_ => null);
        var asked = Input("d", app: "cli:My tool", replace: "agent:mytool:s2");
        var notice = new NoticeHub(_ => null).Receive(asked, T0).Notice!;
        loaded.Load([notice], [new NoticeKnownApp { Key = "cli:My tool", Name = "My tool", LastSeen = T0 }, new NoticeKnownApp { Key = "cli:deploy", Name = "deploy", LastSeen = T0 }], T0);
        check("Agent sources: a history saved before the mark gets it from its notices", Agent(loaded, "cli:My tool") && !Agent(loaded, "cli:deploy"));

        var read = SettingsMigrations.Read("""
            {"AppVersion":"1.3.3","NoticeApps":[{"Key":"cli:Codex","Name":"Codex","Enabled":false},{"Key":"cli:deploy","Name":"deploy","Enabled":false},
             {"Key":"cli:Ubuntu:Codex","Name":"Codex","Enabled":false},{"Key":"windows:Codex","Name":"Codex","Enabled":false}]}
            """, new Version(1, 3, 3), out _);
        var keys = read.NoticeApps.Select(rule => rule.Key).ToHashSet(StringComparer.Ordinal);
        check("Agent sources: a rule kept for a built-in tool's hook goes, every other stays",
            !keys.Contains("cli:Codex") && keys.Contains("cli:deploy") && keys.Contains("cli:Ubuntu:Codex") && keys.Contains("windows:Codex"));
    }

    private static void Intake(Action<string, bool> check)
    {
        var pipe = NoticeIntake.FromPipe(new NoticeMessage { Title = "x", AppName = " make ", Icon = "https://example.com/a.png", EventId = "e", Category = "error", Priority = "high", Distro = "Ubuntu" });
        check("A pipe message is a command-line notice; web icons are ignored", pipe.Origin == NoticeOrigin.Cli && pipe.AppKey == "cli:Ubuntu:make" && pipe.IconRef is null
            && pipe.Category == NoticeCategory.Error && pipe.PriorityHint == NoticePriority.High && pipe.Capabilities == NoticeCapabilities.None && pipe.EventId == "e");
        var dbus = new NoticeMessage { Origin = "dbus", AppName = "Thunderbird", NativeId = "4", Session = "server", Title = "Mail", Actions = [new() { Key = "open", Label = "Open" }], Icon = "/usr/share/icons/a.png", Distro = "Spoofed" };
        var server = NoticeIntake.FromAgent(dbus, "Ubuntu", agentIsServer: true);
        check("A desktop notice from a serving agent can be acted on and dismissed", server.Origin == NoticeOrigin.Wsl && server.AppKey == "wsl:Ubuntu:Thunderbird" && server.Distro == "Ubuntu"
            && server.InstanceKey == "wsl:Ubuntu:server:4" && server.Capabilities == (NoticeCapabilities.Actions | NoticeCapabilities.ReportDismissal) && server.Actions.Count == 1
            && server.IconRef == "wsl:Ubuntu:/usr/share/icons/a.png");
        var watched = NoticeIntake.FromAgent(dbus, "Ubuntu", agentIsServer: false);
        check("A watched desktop notice offers nothing that cannot be done", watched.Capabilities == NoticeCapabilities.None && watched.Actions.Count == 0);
        var cli = NoticeIntake.FromAgent(new NoticeMessage { Origin = "cli", Title = "t" }, "Debian", true);
        check("brim-notify through the agent is keyed by the agent's distribution", cli.Origin == NoticeOrigin.Cli && cli.AppKey == "cli:Debian:brim-notify" && cli.Distro == "Debian");
        check("Distribution names are WSL's own characters only", NoticeIntake.IsDistroName("Ubuntu-24.04") && NoticeIntake.IsDistroName("my_distro")
            && !NoticeIntake.IsDistroName("..") && !NoticeIntake.IsDistroName(@"..\server") && !NoticeIntake.IsDistroName("a/b") && !NoticeIntake.IsDistroName("Ubuntu 24")
            && !NoticeIntake.IsDistroName("") && !NoticeIntake.IsDistroName(new string('a', 65)));
        check("File URLs become paths", NoticeIntake.IconRef("file:///C:/icons/a.png", NoticeOrigin.Cli, null) == @"file:C:\icons\a.png");
    }

    private static void Pages(Action<string, bool> check)
    {
        var settings = new DeckSettings { NoticesPage = false };
        check("Opening a disabled notices page returns to the usage page", DeckPages.Resolve(settings, DeckPage.Notices) == DeckPage.Usage);
        settings.NoticesPage = true;
        check("An enabled notices page is available for selection", DeckPages.Visible(settings).Contains(DeckPage.Notices));
        var strip = new DeckSettings { NotchNotices = false, CapsuleNotices = true, NoticesPage = true };
        check("Only the selected compact style shows notifications",
            strip.ShowsNotices(CompactStyle.Capsule) && !strip.ShowsNotices(CompactStyle.Notch));

        check("The notices are part 7, added at the end of an order saved without them; the coding agents' part 8 is dropped, they show within part 7",
            (int)CompactPart.Notices == 7 && (int)CompactPart.Agents == 8 && CompactParts.Normalize([CompactPart.Rings, CompactPart.Agents]) is var order
            && order[^3] == CompactPart.Notices && order[^2] == CompactPart.Agenda && order[^1] == CompactPart.Weather && !order.Contains(CompactPart.Agents));
        strip.NotchNotices = true; strip.NoticeStripAgents = true;
        bool agentsOn = strip.ShowsAgents(CompactStyle.Notch) && !strip.ShowsAgents(CompactStyle.Line);
        strip.NoticeStripAgents = false;
        check("The coding agents show where the notices are on, and not with NoticeStripAgents off", agentsOn && !strip.ShowsAgents(CompactStyle.Notch));
    }

    private static void SettingsValues(string root, Action<string, bool> check)
    {
        var defaults = new DeckSettings();
        defaults.Normalize();
        check("Every Windows application and source is received unless switched off; a taskbar-flash chat only once listed", defaults.NoticeReceives("windows:QQ")
            && defaults.NoticeReceives("windows:Other") && defaults.NoticeReceives("cli:make") && defaults.NoticeReceives("wsl:Ubuntu:app") && !defaults.NoticeReceives("flash:wecom"));
        var odd = new DeckSettings
        {
            NoticeHistoryHours = 100_000, NoticesWidth = double.PositiveInfinity, NoticeAppsListed = true,
            NoticeStyles = new() { Flash = new() { Color = "nonsense", Seconds = 0 }, Stay = new() { Color = "ff0000", Seconds = 30 } },
            NoticeWslDistros = ["Ubuntu", " ubuntu ", "", "Debian", @"..\..\server\share", "a b"],
            NoticeApps = [new() { Key = "a", AccentColor = "ff0000", Level = NoticeLevel.Lively }, new() { Key = "a" }, new() { Key = " " }, new() { Key = "windows:Off", Enabled = false, Level = (NoticeLevel)9 }]
        };
        odd.Normalize();
        check("Normalization removes invalid distributions and duplicate or blank rules",
            odd.NoticeWslDistros.SequenceEqual(["Ubuntu", "Debian"]) && odd.NoticeApps.Count == 2 && !odd.NoticeReceives("windows:Off"));
        var older = new DeckSettings { NoticeApps = [new() { Key = "windows:QQ", Level = NoticeLevel.Silent }, new() { Key = "windows:Mail" }] };
        older.Normalize();
        check("A list saved before the default applications existed gains them once, keeping its own rules", older.NoticeApps.Count == 5 && older.NoticeRule("windows:QQ")!.Level == NoticeLevel.Silent && older.NoticeAppsListed);
        older.NoticeApps.RemoveAll(rule => rule.Key == "windows:QQ");
        older.Normalize();
        check("A default application the user removed stays removed", older.NoticeRule("windows:QQ") is null);
        const string clock = "windows:Microsoft.WindowsAlarms_8wekyb3d8bbwe!App";
        var listedClock = SettingsMigrations.Read($$"""{"AppVersion":"1.3.3","NoticeAppsListed":true,"NoticeApps":[{"Key":"windows:QQ","Name":"QQ"},{"Key":"{{clock}}","Name":"时钟","Enabled":true,"Level":0,"Styles":null,"AccentColor":""}]}""");
        var changedClock = SettingsMigrations.Read($$"""{"AppVersion":"1.3.3","NoticeAppsListed":true,"NoticeApps":[{"Key":"{{clock}}","Name":"时钟","Enabled":false}]}""");
        check("The Clock row an earlier version listed goes, unless the user changed it", listedClock.NoticeRule(clock) is null && listedClock.NoticeRule("windows:QQ") is not null
            && listedClock.NoticeClockUnlisted && changedClock.NoticeRule(clock) is { Enabled: false } && defaults.NoticeClockUnlisted);
        listedClock.NoticeApps.Add(new() { Key = clock, Name = "时钟" });
        listedClock.Normalize();
        check("A Clock row the user adds again stays", listedClock.NoticeRule(clock) is not null);
        var asideRead = SettingsMigrations.Read("""{"AppVersion":"1.3.3","NoticeApps":[{"Key":"flash:wechat","ReadContent":true,"SavedStyles":{"Flash":{"Seconds":5}}},{"Key":"flash:dingtalk","Styles":{},"SavedStyles":{},"Calls":false}]}""");
        check("Looks put aside are kept only while the general ones are followed, and calls show unless turned off",
            asideRead.NoticeRule("flash:wechat") is { Calls: true, Styles: null, SavedStyles.Flash.Seconds: 5 } && asideRead.NoticeRule("flash:dingtalk") is { Calls: false, Styles: not null, SavedStyles: null });
        var store = new SettingsStore(Path.Combine(root, "notice-settings"), "1.2.0");
        var saved = new DeckSettings
        {
            NoticeIsland = true, LastPage = DeckPage.Notices, NoticesPausedUntil = T0,
            NoticeApps = [new() { Key = "windows:X", Name = "X", Level = NoticeLevel.Silent, Styles = new() { Flash = new() { Seconds = .5 } } }],
            NoticeStyles = new() { Flash = new() { Seconds = 7 } }
        };
        store.Save(saved);
        var json = File.ReadAllText(store.FilePath);
        var back = store.Load();
        check("Notice settings survive saving", back.NoticeIsland && back.LastPage == DeckPage.Notices && back.NoticesPausedUntil == T0
            && back.NoticeRule("windows:X") is { Level: NoticeLevel.Silent, Styles.Flash.Seconds: .5 } && back.NoticeStyles.Flash.Seconds == 7
            && !json.Contains("\"Text\":{", StringComparison.Ordinal) && JsonDocument.Parse(json).RootElement.GetProperty("LastPage").GetInt32() == 5);
    }
}
