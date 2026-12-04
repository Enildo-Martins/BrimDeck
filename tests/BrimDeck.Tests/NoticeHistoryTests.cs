using System.Diagnostics;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

// Retention, restoring during intake, and protecting unrelated files when history is changed.
internal static class NoticeHistoryTests
{
    internal static void Run(string root, Action<string, bool> check)
    {
        string language = Loc.Language;
        Loc.Use(Loc.Chinese);
        try
        {
            Retention(check);
            Pending(check);
            Loading(check);
            Removals(check);
            HistoryFile(root, check);
            HistoryLinks(root, check);
            Folder(root, check);
            Plan(check);
        }
        finally { Loc.Use(language); }
    }

    private static readonly DateTimeOffset T0 = new(2026, 10, 24, 6, 0, 0, TimeSpan.Zero);

    private static NoticeInput Cli(string name, string? eventId, string title = "t", NoticeTiming? timing = null) => NoticeIntake.FromPipe(
        new NoticeMessage { AppName = name, EventId = eventId, Title = title }, T0) with { Timing = timing };

    private static NoticeInput Watch(string name, string key, NoticeMessage? message = null) => NoticeIntake.FromPipe(
        message ?? new NoticeMessage { AppName = name, ReplaceId = key, Title = key }, T0) with
    { Timing = new NoticeTiming { Kind = NoticeTimeKind.Stopwatch, StartsAt = T0, Native = true } };

    private static void Retention(Action<string, bool> check)
    {
        var hub = new NoticeHub { Retention = TimeSpan.FromHours(1) };
        var watch = hub.Receive(Cli("w", "w1", timing: new NoticeTiming { Kind = NoticeTimeKind.Stopwatch, StartsAt = T0, Native = true }), T0).Notice!;
        hub.Prune(T0.AddDays(2));
        hub.StopTimer(watch.Id, T0.AddDays(2));
        hub.Prune(T0.AddDays(2).AddMinutes(1));
        check("A stopwatch stopped after days stays for the retention from when it stopped", hub.Find(watch.Id) is not null);
        hub.Prune(T0.AddDays(2) + hub.Retention + TimeSpan.FromSeconds(1));
        check("And then ages out", hub.Find(watch.Id) is null);

        var timer = hub.Receive(Cli("c", "c1", timing: new NoticeTiming { Kind = NoticeTimeKind.Countdown, StartsAt = T0, EndsAt = T0.AddHours(2), Native = true }), T0).Notice!;
        var rang = hub.FireDue(T0.AddHours(2));
        hub.Prune(T0.AddHours(2).AddMinutes(30));
        check("A two-hour timer that rang is kept (its snooze too) under a one-hour retention", rang.Contains(timer) && hub.Find(timer.Id) is not null
            && timer.ReceivedAt == T0.AddHours(2) && hub.Snooze(timer.Id, NoticeClock.Snooze, T0.AddHours(2).AddMinutes(30)));
    }

    private static void Pending(Action<string, bool> check)
    {
        var hub = new NoticeHub { MaxCount = 3 };
        var later = hub.Receive(Cli("x", "e", timing: new NoticeTiming { Kind = NoticeTimeKind.Event, StartsAt = T0.AddDays(2), RemindAt = T0.AddDays(2), Native = true }), T0).Notice!;
        for (int i = 0; i < 5; i++) hub.Receive(Cli("x", "n" + i), T0.AddMinutes(i + 1));
        check("The count limit keeps a reminder still to come", hub.Notices.Count == 3 && hub.Notices.Contains(later) && hub.Find(later.Id) == later);
        hub.ClearDone(T0.AddHours(1));
        check("The scheduled clearing keeps it too", hub.Notices.SequenceEqual([later]));

        // The notices page's clearing: a reminder to come and a notice whose sender waits for an answer stay; the rest go at once,
        // with one save.
        hub.MaxCount = 10;
        var asked = hub.Receive(Cli("agent", "a1", "批准运行命令？") with { Awaited = true }, T0.AddHours(1)).Notice!;
        var plain = hub.Receive(Cli("make", "m1", "构建完成"), T0.AddHours(1)).Notice!;
        var other = hub.Receive(Cli("make", "m2", "测试通过"), T0.AddHours(1)).Notice!;
        int saves = 0;
        hub.Persist += _ => saves++;
        var gone = hub.Notices.Where(n => !NoticeHub.KeptByClearing(n, T0.AddHours(1))).Select(n => n.Id).ToList();
        check("Clearing the page keeps a reminder to come and a notice still waited on", gone.Count == 2 && gone.Contains(plain.Id) && gone.Contains(other.Id));
        check("Deleting several notices at once deletes them with one save", hub.Delete([.. gone, "no-such-id"]) == 2 && saves == 1
            && hub.Notices.Count == 2 && hub.Find(plain.Id) is null && hub.Find(asked.Id) == asked);
        check("Deleting none saves nothing", hub.Delete(["no-such-id"]) == 0 && saves == 1);
        hub.Clear();
        check("Clearing by hand empties the list, and the index with it", hub.Notices.Count == 0 && hub.Find(later.Id) is null);
    }

    private static void Loading(Action<string, bool> check)
    {
        var hub = new NoticeHub();
        var fresh = hub.Receive(Cli("a", "1", "新的"), T0.AddMinutes(5)).Notice!;
        var savedOld = new Notice { AppKey = "cli:a", AppName = "a", Title = "旧的", ReceivedAt = T0, UpdatedAt = T0 };
        var savedCopy = fresh.Copy(); savedCopy.Title = "磁盘上的旧版本";
        hub.Load([savedOld, savedCopy], [new NoticeKnownApp { Key = "cli:old", Name = "old", LastSeen = T0 }], T0.AddMinutes(6));
        check("Notices read later join those that arrived meanwhile, which win", hub.Notices.Count == 2 && hub.Notices[0] == fresh && fresh.Title == "新的"
            && hub.Find(savedOld.Id) == savedOld && !savedOld.SourcePresent && hub.KnownApps.Any(app => app.Key == "cli:old") && hub.KnownApps.Any(app => app.Key == "cli:a"));
    }

    private static void Removals(Action<string, bool> check)
    {
        var earlier = new NoticeHub();
        var kept = earlier.Receive(new NoticeInput { Origin = NoticeOrigin.Windows, AppKey = "windows:Mail", AppName = "Mail", InstanceKey = "m1", Title = "旧邮件" }, T0).Notice!;
        var other = earlier.Receive(new NoticeInput { Origin = NoticeOrigin.Windows, AppKey = "windows:Mail", AppName = "Mail", InstanceKey = "m2", Title = "另一封" }, T0).Notice!;
        var saved = earlier.Notices.Select(n => n.Copy()).ToList();

        // The file could not be read at start-up; the same notices were in memory (moved from another folder) and one was deleted.
        var hub = new NoticeHub { TrackRemovals = true };
        hub.Load([kept.Copy()], [], T0.AddMinutes(1));
        hub.Delete(kept.Id);
        hub.Load(saved.Select(n => n.Copy()), [], T0.AddMinutes(2));
        check("A notice deleted before the file was read does not come back with it", hub.Find(kept.Id) is null && hub.Find(other.Id) is not null);

        var cleared = new NoticeHub { TrackRemovals = true };
        var arrived = cleared.Receive(new NoticeInput { Origin = NoticeOrigin.Windows, AppKey = "windows:Chat", AppName = "Chat", InstanceKey = "c1", Title = "清空前" }, T0.AddMinutes(5)).Notice!;
        cleared.Clear(T0.AddMinutes(10));
        var after = cleared.Receive(new NoticeInput { Origin = NoticeOrigin.Windows, AppKey = "windows:Chat", AppName = "Chat", InstanceKey = "c2", Title = "清空后" }, T0.AddMinutes(11)).Notice!;
        cleared.Load(saved.Select(n => n.Copy()), [], T0.AddMinutes(12));
        check("A clearing before the file was read keeps the file's notices out", cleared.Notices.SequenceEqual([after]) && cleared.Find(arrived.Id) is null);

        var timer = earlier.Receive(Watch("w", "keep"), T0).Notice!;
        var done = new NoticeHub { TrackRemovals = true };
        done.ClearDone(T0.AddHours(1));
        done.Load(earlier.Notices.Select(n => n.Copy()), [], T0.AddHours(1).AddMinutes(1));
        check("The scheduled clearing keeps a running stopwatch from the file, as it would have", done.Notices.Count == 1 && done.Notices[0].Id == timer.Id);

        var read = new NoticeHub { TrackRemovals = true };
        read.Clear(T0.AddHours(2));
        read.TrackRemovals = false;
        read.Load(saved.Select(n => n.Copy()), [], T0.AddHours(2).AddMinutes(1));
        check("Once the file has been read, earlier removals are forgotten", read.Notices.Count == 2);
    }

    private static void HistoryFile(string root, Action<string, bool> check)
    {
        var folder = Path.Combine(root, "notice-history-" + Guid.NewGuid().ToString("N"));
        var history = new NoticeHistory(folder, new NoticeHistory.PlainProtector());
        check("A new folder on a drive that exists is simply empty", history.Load(out _, out _) == NoticeHistoryState.Empty);
        Directory.CreateDirectory(folder);
        var planted = Path.Combine(folder, "notices.dat.tmp");
        File.WriteAllText(planted, "someone else's");
        var notice = new Notice { AppKey = "cli:a", Title = "x", ReceivedAt = T0, UpdatedAt = T0 };
        check("Save reports that it wrote", history.Save([notice], []));
        check("Saving neither writes through a file at the old fixed name nor leaves a temporary file", File.ReadAllText(planted) == "someone else's"
            && Directory.EnumerateFiles(folder, ".notices.*.tmp").Count() == 0);
        check("A save skipped as unwanted reports so", !history.Save([notice], [], wanted: () => false));
        using (new FileStream(history.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            check("A file in use is unavailable for now, not damaged", history.Load(out _, out _) == NoticeHistoryState.Unavailable);
        check("The file reads again once it is free", history.Load(out var back, out _) == NoticeHistoryState.Loaded && back.Single().Id == notice.Id);
        File.WriteAllText(Path.Combine(folder, ".notices.0123.tmp"), "left by a crash");
        history.Delete();
        check("Deleting also removes temporary files a crash left behind", !File.Exists(history.FilePath) && !Directory.EnumerateFiles(folder, ".notices.*.tmp").Any());

        using (var big = new FileStream(history.FilePath, FileMode.Create)) big.SetLength(NoticeHistory.MaxFileSize + 1);
        check("An oversized file is not read into memory", history.Load(out _, out _) == NoticeHistoryState.Unreadable);
        File.Delete(history.FilePath);

        var letter = "ZYXWVUTSRQPONMLKJIHGFED".FirstOrDefault(d => !Directory.Exists(d + @":\"));
        if (letter != default)
            check("A folder whose drive is missing is unavailable, so nothing is written over its file",
                new NoticeHistory(letter + @":\notices", new NoticeHistory.PlainProtector()).Load(out _, out _) == NoticeHistoryState.Unavailable && !NoticeHistory.Reachable(letter + @":\notices"));
    }

    private static void HistoryLinks(string root, Action<string, bool> check)
    {
        var folder = Path.Combine(root, "notice-history-links-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var history = new NoticeHistory(folder, new NoticeHistory.PlainProtector());
        check("No file in a folder that is there is empty", history.Load(out _, out _) == NoticeHistoryState.Empty);
        check("A folder whose share is gone is unavailable, not empty", new NoticeHistory(@"\\brimdeck-no-such-host.invalid\share\notices", new NoticeHistory.PlainProtector()).Load(out _, out _) == NoticeHistoryState.Unavailable);

        // Links need the right to make them (developer mode or an administrator); without it these checks have nothing to test.
        var elsewhere = Path.Combine(root, "audit2-elsewhere-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(elsewhere);
        var target = new NoticeHistory(elsewhere, new NoticeHistory.PlainProtector());
        target.Save([new Notice { AppKey = "cli:a", Title = "别人的", ReceivedAt = T0, UpdatedAt = T0 }], []);
        bool fileLink = Try(() => File.CreateSymbolicLink(history.FilePath, target.FilePath));
        if (fileLink)
        {
            check("A notices file that is a link is not followed", history.Load(out var none, out _) == NoticeHistoryState.Refused && none.Count == 0);
            history.Delete();
            check("Clearing removes the link, not what it leads to", !File.Exists(history.FilePath) && !NoticeHistory.Linked(history.FilePath) && File.Exists(target.FilePath));
        }
        var linkedFolder = Path.Combine(root, "audit2-linked-" + Guid.NewGuid().ToString("N"));
        if (Try(() => Directory.CreateSymbolicLink(linkedFolder, elsewhere)))
        {
            var through = new NoticeHistory(linkedFolder, new NoticeHistory.PlainProtector());
            check("A folder that became a link is neither read, written nor cleared", NoticeHistory.Linked(linkedFolder) && through.Load(out _, out _) == NoticeHistoryState.Refused
                && !through.Save([new Notice { AppKey = "cli:a", Title = "x" }], []) && Act(through.Delete) && target.Load(out var still, out _) == NoticeHistoryState.Loaded && still.Single().Title == "别人的");
            Directory.Delete(linkedFolder);
        }
        Directory.Delete(folder, true); Directory.Delete(elsewhere, true);
    }

    private static bool Try(Action action)
    {
        try { action(); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static bool Act(Action action) { action(); return true; }

    private static void Folder(string root, Action<string, bool> check)
    {
        const int GenericAll = 0x10000000, GenericWrite = 0x40000000, WriteData = 0x2, Delete = 0x10000;
        check("r3 L2: GENERIC_WRITE and GENERIC_ALL are read as the writes they grant", (NoticeHistory.SpecificRights(GenericWrite) & WriteData) != 0
            && (NoticeHistory.SpecificRights(GenericAll) & Delete) != 0 && NoticeHistory.SpecificRights(0x1200A9) == 0x1200A9);

        check("r3 M3: BrimDeck's own names in a notices folder", NoticeHistory.OwnName("notices.dat", false) && NoticeHistory.OwnName(".notices.0123abcd.tmp", false)
            && NoticeHistory.OwnName("0123456789ABCDEF01234567.png", true) && NoticeHistory.OwnName(".icon.abc.tmp", true));
        check("And nothing else", !NoticeHistory.OwnName("report.docx", false) && !NoticeHistory.OwnName("notices.dat", true)
            && !NoticeHistory.OwnName("0123456789ABCDEF0123456.png", true) && !NoticeHistory.OwnName("0123456789ABCDEF0123456Z.png", true));

        var plain = Path.Combine(root, "r3-plain-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(plain);
        check("A plain folder is no link", !NoticeHistory.Linked(plain));
        // A junction needs no special right; without cmd's mklink this check has nothing to test.
        var junction = Path.Combine(root, "r3-junction-" + Guid.NewGuid().ToString("N"));
        if (MakeJunction(junction, plain))
        {
            check("A junction is still a link", NoticeHistory.Linked(junction));
            Directory.Delete(junction);
        }
        Directory.Delete(plain, true);
    }

    private static bool MakeJunction(string link, string target)
    {
        try
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var argument in new[] { "/d", "/c", "mklink", "/J", link, target }) start.ArgumentList.Add(argument);
            using var process = Process.Start(start)!;
            process.WaitForExit(10_000);
            return process.HasExited && process.ExitCode == 0 && Directory.Exists(link);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    }

    private static void Plan(Action<string, bool> check)
    {
        string a = @"C:\A", b = @"C:\B";
        check("Keeping switched off and on again writes the list again", NoticeHistoryPlan.For(a, a, true, false, true).SequenceEqual([NoticeHistoryStep.DeleteOld])
            && NoticeHistoryPlan.For(a, a, false, true, true).SequenceEqual([NoticeHistoryStep.Save]));
        check("A read list moves: the new folder's file is added, then written, then the old one goes",
            NoticeHistoryPlan.For(a, b, true, true, true).SequenceEqual([NoticeHistoryStep.Load, NoticeHistoryStep.Save, NoticeHistoryStep.DeleteOld]));
        check("A file never read moves with the folder instead of being deleted", NoticeHistoryPlan.For(a, b, true, true, false).SequenceEqual([NoticeHistoryStep.MoveOld, NoticeHistoryStep.Load]));
        check("A file that could not be read stays where it is", NoticeHistoryPlan.For(a, b, true, true, null).SequenceEqual([NoticeHistoryStep.Load]));
        check("Changing the folder while not keeping writes nothing", !NoticeHistoryPlan.For(a, b, false, false, true).Contains(NoticeHistoryStep.Save)
            && NoticeHistoryPlan.For(null, b, false, true, false).Count == 0 && NoticeHistoryPlan.For(@"c:\a\", a, true, true, true).Count == 0);
    }
}
