using BrimDeck.Core.Notices;

// Queueing, replacing, holding and dismissing notifications on the island.
internal static class NoticeAttentionTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 22, 12, 0, 0, TimeSpan.Zero);

    internal static void Run(Action<string, bool> check)
    {
        Coordinator(check);
        Attention(check);
        ProgressOrder(check);
    }

    private static AttentionItem Item(string lane, AttentionKind kind, string key, string group = "", NoticePriority priority = NoticePriority.Normal, double seconds = 6, bool refresh = false)
        => new() { Lane = lane, Kind = kind, Key = key, Group = group, Priority = priority, Duration = TimeSpan.FromSeconds(seconds), Refresh = refresh };

    private static void Coordinator(Action<string, bool> check)
    {
        var queue = new AttentionCoordinator();
        queue.Submit(Item("main", AttentionKind.Notice, "first", "A"), T0);
        queue.Submit(Item("main", AttentionKind.Notice, "second", "A"), T0.AddMilliseconds(500));
        check("Messages from the same conversation merge while it is visible",
            queue.Current("main") is { Key: "second", Count: 2 });

        queue.Hold("main", true, T0.AddSeconds(1));
        queue.Submit(Item("main", AttentionKind.Notice, "priority", "B", NoticePriority.High), T0.AddSeconds(2));
        queue.Tick(T0.AddSeconds(8));
        check("A held notice stays visible while the next notice waits",
            queue.Current("main")?.Key == "second" && queue.Queued("main").Single().Key == "priority");
        queue.Hold("main", false, T0.AddSeconds(8));
        queue.Tick(T0.AddSeconds(12));
        check("Releasing the notice lets the waiting priority notice appear", queue.Current("main")?.Key == "priority");

        var playing = new AttentionCoordinator();
        playing.Submit(Item("main", AttentionKind.Notice, "first", "A"), T0);
        playing.Playing("main", T0.AddSeconds(4), T0);
        playing.Submit(Item("main", AttentionKind.Notice, "next", "B"), T0.AddSeconds(1));
        playing.Tick(T0.AddSeconds(2));
        check("The next conversation waits while the first notice is animating", playing.Current("main")?.Key == "first");
        playing.Tick(T0.AddSeconds(4));
        check("Finishing the animation releases the waiting notice", playing.Current("main")?.Key == "next");
        playing.Playing("main", T0.AddSeconds(8), T0.AddSeconds(4));
        playing.Submit(Item("alarm", group: "clock", urgent: true), T0.AddSeconds(5));
        check("An urgent alarm can interrupt the animation", playing.Current("main")?.Key == "alarm");
        playing.RemoveLane("main");
        check("Removing the active lane clears its alert and deadline", playing.Current("main") is null && playing.NextDeadline(T0.AddSeconds(5)) is null);

        // The same notice on several screens: one item per lane with its key. It counts once, and ends everywhere at once.
        var screens = new AttentionCoordinator();
        var both = new List<AttentionChange>();
        for (int i = 0; i < 3; i++)
            foreach (var lane in new[] { "s1", "s2" }) both.AddRange(screens.Submit(Item(lane + i, AttentionKind.Notice, "k" + i, "G" + i), T0));
        check("A notice shown on several lanes counts once toward the rate limit", both.Count == 6 && both.All(change => change.Started is { Subdued: false })
            && screens.Submit(Item("s3", AttentionKind.Notice, "k3", "G3"), T0) is [{ Started.Subdued: true }]);
        var everywhere = screens.Withdraw("k0", T0.AddSeconds(1));
        check("Withdrawn, it ends on every lane", everywhere.Count == 2 && everywhere.All(change => change.Ended?.Key == "k0") && screens.Current("s10") is null && screens.Current("s20") is null
            && screens.Current("s11")?.Key == "k1");
        screens.Dismiss("s11", T0.AddSeconds(1));
        check("Dismissed on one lane (its panel cannot show it), it stays on the other", screens.Current("s11") is null && screens.Current("s21")?.Key == "k1");
        var rings = new AttentionCoordinator();
        int rang = 0;
        for (int i = 0; i < AttentionCoordinator.UrgentLimit; i++)
            foreach (var lane in new[] { "a", "b" })
                rang += rings.Submit(new AttentionItem { Lane = lane + i, Kind = AttentionKind.Notice, Key = "alarm" + i, Group = "windows:Clock", Urgent = true, Priority = NoticePriority.High, Duration = TimeSpan.FromSeconds(8) }, T0).Count(change => change.Started is not null);
        check("An alarm ringing on several lanes counts once toward the urgent limit", rang == 2 * AttentionCoordinator.UrgentLimit);

        // A notice that stays until it is handled.
        static AttentionItem Stay(string key, string group, bool urgent = false) => new()
        {
            Lane = "p", Kind = AttentionKind.Notice, Key = key, Group = group, Level = NoticeLevel.Persistent, Urgent = urgent, Duration = TimeSpan.FromSeconds(6)
        };
        var stay = new AttentionCoordinator();
        stay.Submit(Stay("call", "A"), T0);
        check("A persistent notice does not run out with its duration", stay.Tick(T0.AddSeconds(60)).Count == 0 && stay.Current("p") is { Key: "call", Persistent: true }
            && stay.NextDeadline(T0.AddSeconds(60)) == T0 + AttentionCoordinator.PersistentLimit);
        stay.Submit(Item("p", AttentionKind.Notice, "m1", "A"), T0.AddSeconds(61));
        stay.Submit(Item("p", AttentionKind.Notice, "hp", "B", NoticePriority.High), T0.AddSeconds(61));
        stay.Submit(Stay("alarm", "C", urgent: true), T0.AddSeconds(62));
        check("Nothing takes its place or merges into it; others wait behind it, also urgent ones", stay.Current("p") is { Key: "call", Count: 1 }
            && stay.Queued("p").Select(i => i.Key).SequenceEqual(["hp", "m1", "alarm"]));
        stay.Submit(Stay("call", "A"), T0.AddSeconds(63));
        stay.Tick(T0.AddSeconds(100));
        check("A waiting ordinary notice goes stale as before; a waiting persistent one does not", stay.Queued("p").Select(i => i.Key).SequenceEqual(["hp", "alarm"]));
        var handled = stay.Withdraw("call", T0.AddSeconds(101));
        check("Withdrawn (handled, or gone from its source), it ends and the next shows", handled is [{ Ended.Key: "call" }, { Started.Key: "hp" }]);
        stay.Tick(T0.AddSeconds(107));
        check("The next persistent notice then shows", stay.Current("p")?.Key == "alarm");
        var capped = stay.Tick(T0.AddSeconds(107) + AttentionCoordinator.PersistentLimit);
        check("Left unhandled, it ends at the safety limit", capped is [{ Ended.Key: "alarm" }] && stay.Current("p") is null);
        stay.Submit(Stay("job", "J"), T0.AddSeconds(400));
        stay.Hold("p", true, T0.AddSeconds(401));
        stay.Tick(T0.AddSeconds(400) + AttentionCoordinator.PersistentLimit + TimeSpan.FromMinutes(1));
        stay.Hold("p", false, T0.AddSeconds(700));
        check("Held by the user, it does not end at the limit either", stay.Current("p")?.Key == "job");
        var plainAgain = stay.Submit(Item("p", AttentionKind.Notice, "job", "J"), T0.AddSeconds(701));
        check("Sent again as an ordinary notice, it runs out as one", plainAgain is [{ Updated: { Key: "job", Persistent: false } }] && stay.NextDeadline(T0.AddSeconds(701)) == T0.AddSeconds(707));
        stay.Submit(Stay("job", "J"), T0.AddSeconds(702));
        check("Sent again as persistent, it stays again", stay.NextDeadline(T0.AddSeconds(702)) == T0.AddSeconds(702) + AttentionCoordinator.PersistentLimit);
        stay.SetBusy("p", true, T0.AddSeconds(703));
        check("Opening the panel ends a persistent notice", stay.Current("p") is null);
        var unhurried = new AttentionCoordinator();
        for (int i = 0; i < AttentionCoordinator.RateLimit; i++) unhurried.Submit(Item("u" + i, AttentionKind.Notice, "n" + i, "G" + i), T0);
        var beyond = unhurried.Submit(new AttentionItem { Lane = "p", Kind = AttentionKind.Notice, Key = "stay", Level = NoticeLevel.Persistent, Duration = TimeSpan.FromSeconds(6) }, T0);
        check("A persistent notice is never subdued by the rate limit", beyond is [{ Started: { Persistent: true, Subdued: false } }]);

        // Several screens: opening the panel on one ends the notices on all of them, including those waiting, even where the panel
        // opened showed none (its profile shows no notices); another screen's quota alert stays.
        static AttentionItem On(string lane, string key) => new()
        {
            Lane = lane, Kind = AttentionKind.Notice, Key = key, Group = key, Level = NoticeLevel.Persistent, Duration = TimeSpan.FromSeconds(6)
        };
        var opening = new AttentionCoordinator();
        foreach (var lane in new[] { "a", "b" }) { opening.Submit(On(lane, "call"), T0); opening.Submit(On(lane, "alarm"), T0); }
        opening.Submit(On("c", "alarm"), T0);
        opening.Submit(Item("d", AttentionKind.Track, "track", seconds: 30), T0);
        var opened = opening.SetBusy("a", true, T0.AddSeconds(1));
        check("Opening the panel on one screen ends the notices on every screen and starts none of those waiting",
            new[] { "a", "b", "c" }.All(lane => opening.Current(lane) is null && opening.Queued(lane).Count == 0) && opened.All(change => change.Started is null));
        check("Another screen's track change stays", opening.Current("d")?.Key == "track");
        var other = new AttentionCoordinator();
        other.Submit(On("b", "call"), T0);
        other.SetBusy("a", true, T0.AddSeconds(1));
        check("Opening a panel that showed no notice still ends the one on another screen", other.Current("b") is null);
        var arriving = other.Submit(On("b", "late"), T0.AddSeconds(2));
        check("While a panel is open, a notice that arrives shows on no other screen", arriving.Count == 0 && other.Current("b") is null && other.Queued("b").Count == 0 && other.AnyOpen);
        other.Submit(Item("b", AttentionKind.Track, "track", seconds: 30), T0.AddSeconds(2));
        check("Another screen's track change still shows while a panel is open", other.Current("b")?.Key == "track");
        other.Dismiss("b", T0.AddSeconds(3));
        other.SetLeaving("a", true);
        other.Submit(On("b", "after"), T0.AddSeconds(4));
        check("Once the pointer has left the open panel, other screens show arriving notices again", other.Current("b")?.Key == "after" && !other.AnyOpen);

        var busy = new AttentionCoordinator();
        busy.Submit(Item("b", AttentionKind.Notice, "n0", "Z"), T0);
        busy.SetBusy("b", true, T0.AddSeconds(1));
        check("Opening the panel ends what shows and leaves nothing waiting", busy.Current("b") is null && busy.Queued("b").Count == 0);
        busy.Submit(Item("b", AttentionKind.Notice, "n", "A"), T0.AddSeconds(2));
        check("Notices are not queued while the panel is open", busy.Queued("b").Count == 0);
        var resumed = busy.SetBusy("b", false, T0.AddSeconds(3));
        check("Closing the panel shows nothing that came while it was open", resumed.Count == 0 && busy.Current("b") is null);
        busy.Submit(Item("b", AttentionKind.Track, "t", seconds: 4), T0.AddSeconds(3.5));
        busy.Submit(Item("b", AttentionKind.Notice, "n2", "B"), T0.AddSeconds(4));
        check("A notice takes over a track change, which is not shown again", busy.Current("b")?.Key == "n2" && busy.Queued("b").Count == 0);
        busy.Withdraw("n2", T0.AddSeconds(5));
        check("A withdrawn item ends", busy.Current("b") is null);

        // N50-4: a notice that arrives once the pointer has left the open panel shows from the island after it has closed.
        var leaving = new AttentionCoordinator();
        leaving.SetLeaving("l", true);
        leaving.SetBusy("l", true, T0);
        leaving.Submit(Item("l", AttentionKind.Notice, "open", "A"), T0.AddSeconds(1));
        check("Leaving a closed panel changes nothing; an open one keeps its notices to its page", leaving.Queued("l").Count == 0);
        leaving.SetLeaving("l", true);
        leaving.Submit(Item("l", AttentionKind.Notice, "left", "B"), T0.AddSeconds(2));
        check("A notice that arrives once the pointer has left the open panel waits for it to close", leaving.Queued("l").Single().Key == "left");
        var closed = leaving.SetBusy("l", false, T0.AddSeconds(2.3));
        check("Once the panel has closed, that notice shows from the island", closed.Single().Started?.Key == "left");
        leaving.SetBusy("l", true, T0.AddSeconds(20));
        leaving.SetLeaving("l", true);
        leaving.Submit(Item("l", AttentionKind.Notice, "back", "C"), T0.AddSeconds(21));
        leaving.SetLeaving("l", false);
        check("Coming back to the panel, the waiting notices are on its page and no longer wait", leaving.Queued("l").Count == 0);
        leaving.SetLeaving("l", true);
        leaving.SetBusy("l", false, T0.AddSeconds(22));
        leaving.SetBusy("l", true, T0.AddSeconds(23));
        leaving.Submit(Item("l", AttentionKind.Notice, "late", "D"), T0.AddSeconds(24));
        check("A panel opened anew keeps its notices to its page until the pointer leaves it again", leaving.Queued("l").Count == 0);

        var quiet = new AttentionCoordinator();
        quiet.Submit(Item("m", AttentionKind.Notice, "a", "A"), T0);
        quiet.Submit(Item("m", AttentionKind.Notice, "b", "B"), T0);
        var silenced = quiet.SetSuppressed(true, T0.AddSeconds(1), out _);
        quiet.Submit(Item("m", AttentionKind.Notice, "c", "C"), T0.AddSeconds(2));
        quiet.SetSuppressed(false, T0.AddSeconds(3), out int arrived);
        check("Suppression ends what shows and counts waiting and arriving notices for one summary", silenced.Single().Ended?.Key == "a" && arrived == 2 && quiet.Current("m") is null && quiet.Queued("m").Count == 0);

        // Switching notices off or clearing the list cancels what shows and everything waiting; nothing waiting starts.
        var cancel = new AttentionCoordinator();
        cancel.Submit(Item("c", AttentionKind.Notice, "n1", "a"), T0);
        cancel.Submit(Item("c", AttentionKind.Notice, "n2", "b", NoticePriority.High), T0.AddSeconds(1));
        cancel.Submit(Item("c", AttentionKind.Notice, "n3", "c"), T0.AddSeconds(2));
        var cancelled = cancel.Remove(item => item.IsNotice, T0.AddSeconds(3));
        check("Removing notices cancels the shown one and all waiting ones at once", cancelled.All(c => c.Started?.IsNotice != true)
            && cancel.Queued("c").Count == 0 && cancel.Current("c") is null);
        // The last check refuses items that may no longer show; the next allowed one starts instead.
        var gated = new AttentionCoordinator();
        var deleted = new HashSet<string> { "g2" };
        gated.CanShow = item => !deleted.Contains(item.Key);
        gated.Submit(Item("g", AttentionKind.Notice, "g1", "a", seconds: 2), T0);
        gated.Submit(Item("g", AttentionKind.Notice, "g2", "b", seconds: 2), T0.AddSeconds(1));
        gated.Submit(Item("g", AttentionKind.Notice, "g3", "c", seconds: 2), T0.AddSeconds(1.5));
        gated.Tick(T0.AddSeconds(2.5));
        check("An item refused by the last check is skipped", gated.Current("g")?.Key == "g3" && gated.Queued("g").Count == 0);
        // Queues are bounded for every priority, and high priority notices stop waiting after a while.
        var flood = new AttentionCoordinator();
        flood.Submit(Item("f", AttentionKind.Notice, "first", "x", NoticePriority.High, seconds: 3600), T0);
        for (int i = 0; i < 2000; i++) flood.Submit(Item("f", AttentionKind.Notice, "h" + i, "g" + i, NoticePriority.High), T0.AddMilliseconds(i));
        check("The waiting queue never grows past its limit", flood.Queued("f").Count == AttentionCoordinator.QueueLimit);
        flood.Dismiss("f", T0.AddHours(8));
        check("High priority notices that waited for hours are no longer shown", flood.Current("f") is null && flood.Queued("f").Count == 0);

    }

    private static AttentionItem Item(string key, string group = "g", bool refresh = false, bool urgent = false, double seconds = 6) => new()
    {
        Lane = "main", Kind = AttentionKind.Notice, Key = key, Group = group, Refresh = refresh, Urgent = urgent,
        Priority = urgent ? NoticePriority.High : NoticePriority.Normal, Duration = TimeSpan.FromSeconds(seconds)
    };

    private static void Attention(Action<string, bool> check)
    {
        // Review 2: a task's progress keeps the island at most twice the notice's duration.
        var coordinator = new AttentionCoordinator();
        coordinator.Submit(Item("task"), T0);
        var t = T0;
        // As NoticeCenter.RefreshShown: progress is passed on only while the notice shows.
        for (int i = 0; i < 100; i++) { t = t.AddSeconds(1); if (coordinator.Current("main") is not null) coordinator.Submit(Item("task", refresh: true), t); coordinator.Tick(t); }
        check("Notices ops: progress does not keep the island for as long as the task runs", coordinator.Current("main") is null);
        var held = new AttentionCoordinator();
        held.Submit(Item("task"), T0);
        held.Submit(Item("task", refresh: true), T0.AddSeconds(5));
        held.Tick(T0.AddSeconds(6));
        check("Notices ops: progress near the end still keeps it a little longer", held.Current("main")?.Key == "task");

        // Review 3: a timer that comes due while its own "started" notice shows rings anew, urgent and for its whole duration.
        var timer = new AttentionCoordinator();
        timer.Submit(Item("timer", seconds: 6), T0);
        var rang = timer.Submit(Item("timer", urgent: true, seconds: 8), T0.AddSeconds(5));
        check("Notices ops: a timer due while its start notice shows starts again as urgent", timer.Current("main") is { Urgent: true } ringing
            && rang.Any(c => c.Started is { Urgent: true }) && rang.Any(c => c.Ended is { Urgent: false }));
        timer.Tick(T0.AddSeconds(12));
        check("Notices ops: the ringing timer stays its whole duration", timer.Current("main")?.Key == "timer");
        var hovered = new AttentionCoordinator();
        hovered.Submit(Item("timer"), T0);
        hovered.Hold("main", true, T0.AddSeconds(1));
        hovered.Submit(Item("timer", urgent: true), T0.AddSeconds(2));
        check("Notices ops: a card the user holds changes in place when its timer rings", hovered.Current("main") is { Key: "timer", Urgent: false });
        var spent = new AttentionCoordinator();
        for (int i = 0; i < AttentionCoordinator.UrgentLimit; i++) { spent.Submit(Item("a" + i, urgent: true), T0.AddSeconds(i * 10)); spent.Dismiss("main", T0.AddSeconds(i * 10 + 1)); }
        spent.Submit(Item("timer"), T0.AddSeconds(40));
        spent.Submit(Item("timer", urgent: true), T0.AddSeconds(41));
        check("Notices ops: a timer past its urgent limit keeps its card instead of leaving the island empty", spent.Current("main")?.Key == "timer");
        var queued = new AttentionCoordinator();
        queued.Submit(Item("other", group: "o"), T0);
        queued.Submit(Item("timer", seconds: 6), T0);
        queued.Submit(Item("timer", urgent: true), T0.AddSeconds(1));
        check("Notices ops: a waiting start notice gives way to its ringing", queued.Queued("main").All(q => q.Key != "timer" || q.Urgent));
        var burst = new AttentionCoordinator();
        burst.Submit(Item("a", group: "cli"), T0);
        burst.Submit(Item("b", group: "cli", urgent: true), T0.AddMilliseconds(100));
        check("Notices ops: an alarm is not merged into a burst of ordinary notices", burst.Current("main")?.Key == "b" && burst.Current("main")!.Count == 1);
    }

    private static void ProgressOrder(Action<string, bool> check)
    {
        // Review 4: progress alone does not move a notice to the top of the recent list.
        var hub = new NoticeHub();
        NoticeInput Task(string key, double progress) => new()
        {
            Origin = NoticeOrigin.Cli, AppKey = "cli:build", AppName = "build", InstanceKey = "cli:" + key, ReplaceKey = key, Title = key, Progress = progress
        };
        hub.Receive(Task("a", .1), T0);
        hub.Receive(Task("b", .1), T0.AddSeconds(1));
        var step = hub.Receive(Task("a", .5), T0.AddSeconds(2));
        check("Notices ops: a progress step keeps the list's order", step.Receipt == NoticeReceipt.Updated && hub.Notices[0].Title == "b" && hub.Notices[1].Title == "a"
            && hub.Notices[1].ReceivedAt == T0 && hub.Notices[1].UpdatedAt == T0.AddSeconds(2));
        hub.Receive(Task("a", 1), T0.AddSeconds(3));
        check("Notices ops: a finished task moves to the top", hub.Notices[0].Title == "a" && hub.Notices[0].ReceivedAt == T0.AddSeconds(3));

        // Review 9: pruning keeps the index right without rebuilding it.
        var full = new NoticeHub { MaxCount = 3 };
        var ids = new List<string>();
        for (int i = 0; i < 6; i++)
            ids.Add(full.Receive(new NoticeInput { Origin = NoticeOrigin.Cli, AppKey = "cli:x", AppName = "x", InstanceKey = "cli:n" + i, Title = "n" + i }, T0.AddSeconds(i)).Notice!.Id);
        check("Notices ops: notices dropped over the limit leave the index, kept ones stay", full.Notices.Count == 3
            && ids.Take(3).All(id => full.Find(id) is null) && ids.Skip(3).All(id => full.Find(id) is not null));
        full.Prune(T0.AddDays(2));
        check("Notices ops: notices past the retention leave the index", full.Notices.Count == 0 && ids.All(id => full.Find(id) is null));
    }

}
