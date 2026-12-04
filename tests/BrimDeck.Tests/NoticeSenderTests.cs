using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

// Notification identities, replacement rights and fairness across senders.
internal static class NoticeSenderTests
{
    internal static void Run(Action<string, bool> check)
    {
        string language = Loc.Language;
        Loc.Use(Loc.Chinese);
        try
        {
            Instances(check);
            LateAndMissed(check);
            WakeReminders(check);
            PipeAndAgent(check);
            DistributionReplacement(check);
            PendingLimit(check);
            UrgentPerSource(check);
            Summary(check);
        }
        finally { Loc.Use(language); }
    }

    private static readonly DateTimeOffset T0 = new(2026, 10, 24, 6, 0, 0, TimeSpan.Zero);

    private static NoticeInput Cli(string name, string? eventId, string title = "t", NoticeTiming? timing = null) => NoticeIntake.FromPipe(
        new NoticeMessage { AppName = name, EventId = eventId, Title = title }, T0) with { Timing = timing };

    private static NoticeInput Wsl(string app, string native, string title = "t") => new()
    {
        Origin = NoticeOrigin.Wsl, AppKey = "wsl:Ubuntu:" + app, AppName = app, Distro = "Ubuntu", InstanceKey = "wsl:Ubuntu:server:" + native, Title = title
    };

    private static NoticeInput Watch(string name, string key, NoticeMessage? message = null) => NoticeIntake.FromPipe(
        message ?? new NoticeMessage { AppName = name, ReplaceId = key, Title = key }, T0) with
    { Timing = new NoticeTiming { Kind = NoticeTimeKind.Stopwatch, StartsAt = T0, Native = true } };

    private static void Instances(Action<string, bool> check)
    {
        var hub = new NoticeHub();
        var a = hub.Receive(Cli("A", "job1", "构建完成"), T0).Notice!;
        var b = hub.Receive(Cli("B", "job1", "部署失败"), T0.AddSeconds(1));
        check("The same --id from another -s is another notice", b is { Receipt: NoticeReceipt.Accepted } && a.Title == "构建完成" && a.AppKey == "cli:A" && hub.Notices.Count == 2);
        var blank1 = NoticeIntake.FromPipe(new NoticeMessage { AppName = "A", EventId = "" });
        var blank2 = NoticeIntake.FromPipe(new NoticeMessage { AppName = "A", EventId = " " });
        check("A blank --id is no id: each notice is its own", blank1.InstanceKey != blank2.InstanceKey && blank1.EventId is null && blank2.EventId is null);
        hub.Receive(blank1, T0.AddSeconds(2)); hub.Receive(blank2, T0.AddSeconds(3));
        check("Notices with blank ids do not replace each other", hub.Notices.Count == 4);

        var wsl = new NoticeHub();
        var thunderbird = wsl.Receive(Wsl("Thunderbird", "1", "昨天的邮件"), T0).Notice!;
        var slack = wsl.Receive(Wsl("Slack", "1", "新消息"), T0.AddMinutes(1));
        check("The same notification number from another application is another notice", slack.Receipt == NoticeReceipt.Accepted
            && thunderbird.Title == "昨天的邮件" && slack.Notice!.AppKey == "wsl:Ubuntu:Slack");
        var update = wsl.Receive(Wsl("Slack", "1", "改了"), T0.AddMinutes(2));
        check("A notification still present is updated by its number", update.Receipt == NoticeReceipt.Updated && update.Notice == slack.Notice);
        var restarted = new NoticeHub();
        restarted.Load(wsl.Notices.Select(n => n.Copy()), [], T0.AddMinutes(3));
        var again = restarted.Receive(Wsl("Thunderbird", "1", "今天的邮件"), T0.AddMinutes(4));
        check("After a restart the same number names a new notification", again.Receipt == NoticeReceipt.Accepted && restarted.Notices.Count(n => n.AppName == "Thunderbird") == 2);

        var pipe = NoticeIntake.FromPipe(new NoticeMessage { Title = "x", Distro = @"..\server" });
        check("A pipe sender's distribution label must be a WSL name", pipe.Distro is null && pipe.AppKey == "cli:brim-notify");
    }

    private static void LateAndMissed(Action<string, bool> check)
    {
        var hub = new NoticeHub();
        var china = TimeZoneInfo.CreateCustomTimeZone("Test/China2", TimeSpan.FromHours(8), "Test", "Test");
        var past = NoticeIntake.FromPipe(new NoticeMessage { Kind = "event", Title = "站会", At = "2026-10-24 09:00" }, T0.AddHours(6), china);
        var outcome = hub.Receive(past, T0.AddHours(6));
        check("An event entered long after its start is an ordinary notice", outcome.Notice!.Priority == NoticePriority.Normal
            && !NoticeClock.Alerting(outcome.Notice.Timing, T0.AddHours(6)) && NoticeClock.Alerting(outcome.Notice.Timing, outcome.Notice.Timing!.StartsAt!.Value.AddMinutes(5)));

        var missed = hub.Receive(new NoticeInput { Origin = NoticeOrigin.Windows, AppKey = "windows:Teams", AppName = "Teams", InstanceKey = "w9", Title = "离线消息", Missed = true }, T0);
        check("A notification that arrived during sleep is recorded unviewed, not shown", missed is { Receipt: NoticeReceipt.Accepted, Present: false, Reason: "late" }
            && !missed.Notice!.Viewed);
    }

    private static void WakeReminders(Action<string, bool> check)
    {
        var now = T0.AddHours(3);
        NoticeInput Reminder(string id, DateTimeOffset created, NoticeTiming? timing) => new()
        {
            Origin = NoticeOrigin.Windows, AppKey = "windows:Outlook", AppName = "Outlook", InstanceKey = id, Title = "会议", CreatedAt = created, Missed = true, Timing = timing
        };
        var hub = new NoticeHub();
        var fresh = hub.Receive(Reminder("r1", now.AddMinutes(-1), new NoticeTiming { Kind = NoticeTimeKind.Event, StartsAt = now.AddMinutes(14) }), now);
        var starting = hub.Receive(Reminder("r2", now.AddMinutes(-15), new NoticeTiming { Kind = NoticeTimeKind.Event, StartsAt = now }), now);
        var alarm = hub.Receive(Reminder("r3", now.AddMinutes(-2), new NoticeTiming { Kind = NoticeTimeKind.Alarm }), now);
        check("A reminder read on waking that is due now still alerts", fresh.Present && starting.Present && alarm.Present && fresh.Reason is null);
        var old = hub.Receive(Reminder("r4", now.AddHours(-2), new NoticeTiming { Kind = NoticeTimeKind.Event, StartsAt = now.AddHours(-1) }), now);
        var oldAlarm = hub.Receive(Reminder("r5", now.AddMinutes(-40), new NoticeTiming { Kind = NoticeTimeKind.Alarm }), now);
        var message = hub.Receive(Reminder("r6", now.AddMinutes(-1), null), now);
        check("Old reminders and other notices from the sleep are only recorded", old is { Present: false, Reason: "late" } && oldAlarm is { Present: false, Reason: "late" }
            && message is { Present: false, Reason: "late" });
    }

    private static void PipeAndAgent(Action<string, bool> check)
    {
        var hub = new NoticeHub();
        var piped = hub.Receive(Watch("b", "t1", new NoticeMessage { AppName = "b", Distro = "Ubuntu", ReplaceId = "t1" }), T0).Notice!;
        var agentStop = NoticeIntake.FromAgent(new NoticeMessage { Origin = "cli", AppName = "b", ReplaceId = "t1", Stop = true }, "Ubuntu", false, T0);
        check("A pipe sender naming a distribution keeps its rules but marks its keys", piped.AppKey == "cli:Ubuntu:b" && NoticeIntake.ViaPipe(piped.InstanceKey)
            && !NoticeIntake.ViaPipe(agentStop.InstanceKey));
        // r3 M2: the other way round now: WSL's brim-notify started it over the pipe while the agent was down.
        check("The agent's stop reaches a timer the pipe started under its distribution (r3 M2)", hub.Receive(agentStop, T0.AddSeconds(1)).Receipt == NoticeReceipt.Updated && piped.Timing!.Stopped);
        var real = hub.Receive(NoticeIntake.FromAgent(new NoticeMessage { Origin = "cli", AppName = "b", ReplaceId = "t2", Kind = "stopwatch" }, "Ubuntu", false, T0) with
        { Timing = new NoticeTiming { Kind = NoticeTimeKind.Stopwatch, StartsAt = T0, Native = true } }, T0.AddSeconds(2)).Notice!;
        var spoof = hub.Receive(NoticeIntake.FromPipe(new NoticeMessage { AppName = "b", Distro = "Ubuntu", ReplaceId = "t2", Title = "伪造" }, T0), T0.AddSeconds(3));
        var spoofStop = hub.Receive(NoticeIntake.FromPipe(new NoticeMessage { AppName = "b", Distro = "Ubuntu", ReplaceId = "t2", Stop = true }, T0), T0.AddSeconds(4));
        check("And a pipe sender cannot replace or stop the distribution's own", spoof.Receipt == NoticeReceipt.Accepted && spoof.Notice != real && real.Title != "伪造"
            && spoofStop.Notice == spoof.Notice && !spoof.Notice!.SourcePresent && real.SourcePresent && !real.Timing!.Stopped);
        var byAgent = hub.Receive(NoticeIntake.FromAgent(new NoticeMessage { Origin = "cli", AppName = "b", EventId = "job", Title = "a" }, "Ubuntu", false, T0), T0.AddSeconds(5));
        var byPipe = hub.Receive(NoticeIntake.FromPipe(new NoticeMessage { AppName = "b", Distro = "Ubuntu", EventId = "job", Title = "p" }, T0), T0.AddSeconds(6));
        check("An --id over the pipe does not mark the distribution's message a retry", byAgent.Receipt == NoticeReceipt.Accepted && byPipe.Receipt == NoticeReceipt.Accepted);
        var windows = NoticeIntake.FromPipe(new NoticeMessage { AppName = "b", EventId = "job" });
        check("A Windows sender without a distribution keeps the plain key", !NoticeIntake.ViaPipe(windows.InstanceKey) && windows.InstanceKey == "cli::b:job");

        // A notice saved before the key took the sender's name (cli:{distro}:{id}).
        var restarted = new NoticeHub();
        restarted.Load([new Notice { Origin = NoticeOrigin.Cli, AppKey = "cli:Ubuntu:b", AppName = "b", Distro = "Ubuntu", InstanceKey = "cli:Ubuntu:build", EventId = "build", Title = "构建中", ReceivedAt = T0, UpdatedAt = T0 }], [], T0.AddMinutes(1));
        var again = restarted.Receive(NoticeIntake.FromAgent(new NoticeMessage { Origin = "cli", AppName = "b", EventId = "build", Title = "构建中" }, "Ubuntu", false, T0), T0.AddMinutes(2));
        check("The same --id after the upgrade is still recognized, not a second notice", again.Receipt == NoticeReceipt.Duplicate && restarted.Notices.Count == 1);
    }

    private static void DistributionReplacement(Action<string, bool> check)
    {
        var hub = new NoticeHub();
        // The agent was down: WSL's brim-notify sent over the pipe. Back up, the agent's -r updates that notice.
        var piped = hub.Receive(NoticeIntake.FromPipe(new NoticeMessage { AppName = "b", Distro = "Ubuntu", ReplaceId = "build", Title = "构建中" }, T0), T0).Notice!;
        var update = hub.Receive(NoticeIntake.FromAgent(new NoticeMessage { Origin = "cli", AppName = "b", ReplaceId = "build", Title = "构建完成" }, "Ubuntu", false, T0), T0.AddSeconds(1));
        check("The agent's -r reaches what the pipe delivered under its distribution", update.Receipt == NoticeReceipt.Updated && update.Notice == piped
            && piped.Title == "构建完成" && hub.Notices.Count == 1);
        var otherDistro = hub.Receive(NoticeIntake.FromAgent(new NoticeMessage { Origin = "cli", AppName = "b", ReplaceId = "build", Title = "x" }, "Debian", false, T0), T0.AddSeconds(2));
        check("But not what came under another distribution's name", otherDistro.Receipt == NoticeReceipt.Accepted && hub.Notices.Count == 2);

        // Both links have one: each reaches its own first.
        var both = new NoticeHub();
        var fromPipe = both.Receive(NoticeIntake.FromPipe(new NoticeMessage { AppName = "b", Distro = "Ubuntu", ReplaceId = "k", Title = "p" }, T0), T0).Notice!;
        var fromAgent = both.Receive(NoticeIntake.FromAgent(new NoticeMessage { Origin = "cli", AppName = "b", ReplaceId = "k", Title = "a" }, "Ubuntu", false, T0), T0.AddSeconds(1));
        // fromAgent took over the pipe's (no agent one existed yet), which is the agent's from then on; a pipe message after it
        // makes a new one, and the agent's next -r reaches its own, not that.
        var pipeAgain = both.Receive(NoticeIntake.FromPipe(new NoticeMessage { AppName = "b", Distro = "Ubuntu", ReplaceId = "k", Title = "p2" }, T0), T0.AddSeconds(2));
        string afterPipe = fromPipe.Title;
        var agentAgain = both.Receive(NoticeIntake.FromAgent(new NoticeMessage { Origin = "cli", AppName = "b", ReplaceId = "k", Title = "a2" }, "Ubuntu", false, T0), T0.AddSeconds(3));
        check("r3 M2: S3 still holds: a pipe sender never reaches what the agent delivered", fromAgent.Notice == fromPipe && pipeAgain.Receipt == NoticeReceipt.Accepted
            && pipeAgain.Notice != fromPipe && afterPipe == "a" && agentAgain.Notice == fromPipe && fromPipe.Title == "a2" && pipeAgain.Notice!.Title == "p2");
    }

    private static NoticeInput RunningWatch(string app, string key, DateTimeOffset? created = null) => new()
    {
        Origin = NoticeOrigin.Cli, AppKey = "cli::" + app, AppName = app, InstanceKey = "cli::" + app + ":" + key, ReplaceKey = key, Title = key, CreatedAt = created,
        Timing = new NoticeTiming { Kind = NoticeTimeKind.Stopwatch, StartsAt = T0, Native = true }
    };

    private static void PendingLimit(Action<string, bool> check)
    {
        var hub = new NoticeHub();
        // Set long ago in another application, before a script starts timers in a loop; the script's first one claims to be
        // from the future.
        var alarm = hub.Receive(RunningWatch("clock", "tea"), T0).Notice!;
        var first = hub.Receive(RunningWatch("loop", "w0", created: T0.AddYears(5)), T0.AddSeconds(1)).Notice!;
        Notice? last = null;
        NoticeOutcome? outcome = null;
        for (int i = 1; i <= NoticeHub.MaxPending + 3; i++)
        {
            outcome = hub.Receive(RunningWatch("loop", "w" + i, created: T0.AddYears(-1)), T0.AddSeconds(1 + i));
            last = outcome.Notice;
        }
        check("The flooding application loses its own, the one received longest ago first, whatever it says it was created",
            hub.Find(alarm.Id) is not null && hub.Find(first.Id) is null && hub.Notices.Count(n => n.Timing is not null) == NoticeHub.MaxPending);
        check("The notice just received and accepted stays", outcome!.Receipt == NoticeReceipt.Accepted && hub.Find(last!.Id) is not null);
        var other = hub.Receive(RunningWatch("other", "x"), T0.AddMinutes(10));
        check("A newcomer from another application is kept, the flood gives way", other.Receipt == NoticeReceipt.Accepted && hub.Find(other.Notice!.Id) is not null
            && hub.Find(alarm.Id) is not null);

        // Only pending notices and a small count limit: the plain notice just received is not pruned away.
        var small = new NoticeHub { MaxCount = 3 };
        for (int i = 0; i < 5; i++) small.Receive(RunningWatch("loop", "s" + i), T0.AddSeconds(i));
        var plain = small.Receive(new NoticeInput { Origin = NoticeOrigin.Windows, AppKey = "windows:Mail", AppName = "Mail", InstanceKey = "m1", Title = "邮件" }, T0.AddMinutes(1));
        check("A notice accepted beyond the count limit is still there", plain.Receipt == NoticeReceipt.Accepted && small.Find(plain.Notice!.Id) is not null);
    }

    private static void UrgentPerSource(Action<string, bool> check)
    {
        AttentionItem Alarm(string lane, string key, string group) => new()
        {
            Lane = lane, Kind = AttentionKind.Notice, Key = key, Group = group, Priority = NoticePriority.High, Urgent = true, Duration = TimeSpan.FromSeconds(1)
        };
        var c = new AttentionCoordinator();
        var now = T0;
        int shown = 0;
        for (int i = 0; i < 8; i++)
        {
            foreach (var change in c.Submit(Alarm("main", "t" + i, "cli:Ubuntu:job" + i), now)) if (change.Started is not null) shown++;
            now += TimeSpan.FromSeconds(2);
            foreach (var change in c.Tick(now)) if (change.Started is not null) shown++;
        }
        check("A script's timers, under any names, ring at most UrgentLimit times a minute", shown == AttentionCoordinator.UrgentLimit);
        check("An alarm of Windows' Clock rings at once all the same", c.Submit(Alarm("second", "clock", "windows:Microsoft.WindowsAlarms"), now) is [{ Started.Key: "clock" }]);
    }

    private static void Summary(Action<string, bool> check)
    {
        var c = new AttentionCoordinator();
        c.SetSuppressed(true, T0, out _);
        var item = new AttentionItem { Lane = "main", Kind = AttentionKind.Notice, Key = "build", Duration = TimeSpan.FromSeconds(5) };
        c.Submit(item, T0); c.Submit(item, T0.AddSeconds(30));
        c.Submit(new AttentionItem { Lane = "main", Kind = AttentionKind.Notice, Key = "other", Duration = TimeSpan.FromSeconds(5) }, T0.AddSeconds(40));
        c.SetSuppressed(false, T0.AddMinutes(1), out int arrived);
        check("A notice updated while quiet counts once in the summary", arrived == 2);
    }
}
