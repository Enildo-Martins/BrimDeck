using System.Diagnostics;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;
using BrimDeck.Protocol.DBus;

// The review of the WSL link and brim-notify (review-wsl-cli, W1 to W14).
internal static class NoticeWslOpsTests
{
    public static async Task Run(Action<string, bool> check)
    {
        OutputVariables(check);
        await NoSecondSend(check);
        await SocketFileWatch(check);
        AgentIntake(check);
        await LongMessages(check);
        StopNotFound(check);
        RelativeIcons(check);
        ExpireTimeout(check);
        Backoff(check);
        await NoticeDBusTests.Run(check);
        await NotifyRunTests.Run(check);
        IdleProcesses(check);
        IdleTiming(check);
        BusDiscovery(check);
        NotServing(check);
        BodyMarkup(check);
        StackTags(check);
        Transient(check);
        IconLinks(check);
        ExpiredForBrimDeck(check);
        await StatusNotConfirmed(check);
    }

    // W1: WSL_UTF8 is never passed on to wsl.exe, whose "--list" would then not be UTF-16.
    private static void OutputVariables(Action<string, bool> check)
    {
        var environment = new Dictionary<string, string?> { ["WSL_UTF8"] = "1", ["wsl_utf8"] = "1", ["PATH"] = @"C:\Windows", ["WSLENV"] = "X" };
        WslLink.ClearOutputVariables(environment);
        check("WSL_UTF8 is removed whatever its case", !environment.Keys.Any(key => key.Equals("WSL_UTF8", StringComparison.OrdinalIgnoreCase)));
        check("Other variables stay", environment.ContainsKey("PATH") && environment.ContainsKey("WSLENV"));
        var start = new ProcessStartInfo("wsl.exe");
        start.Environment["WSL_UTF8"] = "1";
        WslLink.ClearOutputVariables(start.Environment);
        check("A process's own environment loses it too", !start.Environment.ContainsKey("WSL_UTF8") && start.Environment.Count > 0);
    }

    // W3: a message that reached the other side is never sent again another way; brim-notify waits longer than the agent.
    private static async Task NoSecondSend(Action<string, bool> check)
    {
        var message = new NoticeMessage { Title = "Build", EventId = "e1" };
        var refused = await NoticeFrames.ExchangeAsync(new Duplex([], failWrite: true), message, TimeSpan.FromSeconds(2));
        check("A message that could not be written may go another way", refused is (null, false));
        var watch = Stopwatch.StartNew();
        var silent = await NoticeFrames.ExchangeAsync(new Duplex([], blockRead: true), message, TimeSpan.FromMilliseconds(200));
        check("One written but not answered in time counts as written", silent is (null, true) && watch.Elapsed < TimeSpan.FromSeconds(5));
        using var reply = new MemoryStream();
        await NoticeFrames.WriteAsync(reply, NoticeProtocol.Reply(NoticeResults.Accepted, null, "e1"));
        var answered = await NoticeFrames.ExchangeAsync(new Duplex(reply.ToArray()), message, TimeSpan.FromSeconds(2));
        check("An answered one gives its reply", answered is ({ Result: NoticeResults.Accepted, EventId: "e1" }, true));
        check("brim-notify waits longer than the agent waits for BrimDeck", WslLink.CliReplyWait > WslLink.AgentReplyWait + TimeSpan.FromSeconds(2));
        check("A late answer is reported as unreachable, not as refused", NotifyCli.Report(NoticeProtocol.Reply(NoticeResults.Rejected, "no-reply"), "x") == NotifyCli.Unreachable);
        await ReaderSurvives(check);
    }

    // N50-1: one message the reader fails on (an out-of-range time from any process in the distribution) is dropped, and the
    // agent's later messages are still read; the agent is not restarted over it.
    private static async Task ReaderSurvives(Action<string, bool> check)
    {
        using var frames = new MemoryStream();
        await NoticeFrames.WriteAsync(frames, new NoticeMessage { Title = "first", Kind = "event", At = "0001-01-01 00:00" });
        await NoticeFrames.WriteAsync(frames, new NoticeMessage { Title = "second" });
        frames.Position = 0;
        var handled = new List<string?>();
        var failures = new List<Exception>();
        await NoticeFrames.ReadEachAsync(frames, message =>
        {
            handled.Add(message.Title);
            if (message.Title == "first") throw new ArgumentOutOfRangeException(nameof(message));
        }, failures.Add).WaitAsync(TimeSpan.FromSeconds(5));
        check("A message the reader fails on is dropped and the next one read", handled.SequenceEqual(["first", "second"]) && failures.Count == 1);
        check("An out-of-range time no longer throws in validation", NoticeProtocol.Validate(new NoticeMessage { Kind = "event", At = "0001-01-01 00:00" }) == "bad-time");
    }

    // W4: the CLI socket notices its file is gone instead of listening on, unreachable, for good.
    private static async Task SocketFileWatch(Action<string, bool> check)
    {
        static async Task<object> Never(CancellationToken token) { await Task.Delay(Timeout.Infinite, token); return new object(); }
        var gone = await WslLink.AcceptWhileThereAsync(Never, () => false, TimeSpan.FromMilliseconds(30), CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));
        check("A socket whose file went stops waiting for connections", gone is null);
        int looks = 0;
        var connection = new TaskCompletionSource<object>();
        var waiting = WslLink.AcceptWhileThereAsync(_ => connection.Task, () => { if (++looks == 3) connection.TrySetResult("client"); return true; }, TimeSpan.FromMilliseconds(20), CancellationToken.None);
        check("While the file is there it keeps waiting, and returns the connection", await waiting.WaitAsync(TimeSpan.FromSeconds(5)) is "client" && looks >= 3);
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        bool cancelled = false;
        try { await WslLink.AcceptWhileThereAsync(Never, () => true, TimeSpan.FromMilliseconds(20), stop.Token).WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (OperationCanceledException) { cancelled = true; }
        check("Stopping the agent ends the wait", cancelled);
        check("The file is looked for every half minute, not in a busy loop", WslLink.SocketCheck >= TimeSpan.FromSeconds(10));
    }

    // W5: a distribution's flood is counted on the bridge's thread, before the UI thread.
    private static void AgentIntake(Action<string, bool> check)
    {
        var gate = new IntakeGate(2, TimeSpan.FromSeconds(10));
        NoticeMessage Cli(string id) => new() { Type = NoticeTypes.Notify, Origin = "cli", EventId = id, Title = "x" };
        check("Notices within the limit go on", NoticeIntake.AdmitFromAgent(gate, Cli("a"), 0, out var none) && none is null && NoticeIntake.AdmitFromAgent(gate, Cli("b"), 1, out _));
        check("One over it stops, and a waiting brim-notify hears why",
            !NoticeIntake.AdmitFromAgent(gate, Cli("c"), 2, out var refusal) && refusal is { Type: NoticeTypes.Reply, Result: NoticeResults.Rejected, Detail: "rate-limited", EventId: "c" });
        check("A desktop notification over it stops without a reply",
            !NoticeIntake.AdmitFromAgent(gate, new NoticeMessage { Type = NoticeTypes.Notify, Origin = "dbus", Title = "x" }, 3, out var silent) && silent is null);
        check("Closes and status reports are not counted",
            NoticeIntake.AdmitFromAgent(gate, new NoticeMessage { Type = NoticeTypes.Close, NativeId = "1" }, 4, out _) && NoticeIntake.AdmitFromAgent(gate, new NoticeMessage { Type = NoticeTypes.Status }, 5, out _));
        check("The window passes", NoticeIntake.AdmitFromAgent(gate, Cli("d"), 10_000, out _));
    }

    // W7: a long body is cut before it is sent; a message that still does not fit is a usage error, not "not running".
    private static async Task LongMessages(Action<string, bool> check)
    {
        var sent = new List<NoticeMessage>();
        var sender = new NotifySender("1", message => { sent.Add(message); return Task.FromResult<NoticeMessage?>(NoticeProtocol.Reply(NoticeResults.Accepted)); }, _ => (null, 1, false), "unreachable", "x");
        int code = await NotifyCli.RunAsync(NotifyCommandLine.Parse(["Build log", new string('日', 80_000)]), sender);
        check("A body over the limit is cut as BrimDeck cuts it, and sent", code == 0 && sent is [{ Body.Length: NoticeProtocol.MaxBody, Title: "Build log" }] && NoticeProtocol.Fits(sent[0]));
        sent.Clear();
        var huge = new NotifyCommand(NotifyCommandKind.Send, new NoticeMessage { Origin = "cli", Title = "x", Kind = NoticeTimes.Countdown, At = new string('9', 70_000) });
        check("One that still does not fit is not sent, and is a usage error", await NotifyCli.RunAsync(huge, sender) == NotifyCli.Usage && sent.Count == 0);
        check("That reply is told apart from an unreachable BrimDeck", NotifyCli.Report(NoticeProtocol.Reply(NoticeResults.Rejected, NotifyCli.TooLarge), "x") == NotifyCli.Usage);
        var clipped = new NoticeMessage { Title = new string('t', 1000), Body = "a\u202Eb" };
        NoticeProtocol.ClipTexts(clipped);
        check("Cutting before sending is what BrimDeck does", clipped.Title!.Length == NoticeProtocol.MaxTitle && clipped.Body == "ab");
    }

    // W8: a stop that finds nothing says so and fails; other filtered notices still succeed.
    private static void StopNotFound(Action<string, bool> check)
    {
        var stop = NotifyCommandLine.Parse(["stop", "tea"]).Message;
        check("A stop for an unknown key is refused", NotifyCli.Report(NoticeProtocol.Reply(NoticeResults.Filtered, "no-timer"), "x", stop) == NotifyCli.Refused);
        check("A notice kept quiet by the rules still succeeds", NotifyCli.Report(NoticeProtocol.Reply(NoticeResults.Filtered, "muted"), "x") == 0);
    }

    // W9: a relative -i is made full from the current folder instead of being dropped by BrimDeck.
    private static void RelativeIcons(Action<string, bool> check)
    {
        string Linux(string path) => "/home/me/" + path.TrimStart('.', '/');
        string? InWsl(string icon, bool exists = false) => NotifyCommandLine.ResolveIcon(icon, false, Linux, _ => exists);
        check("WSL: ./logo.png and art/logo.png are made full", InWsl("./logo.png") == "/home/me/logo.png" && InWsl("art/logo.png") == "/home/me/art/logo.png");
        check("WSL: an absolute path stays", InWsl("/usr/share/pixmaps/a.png") == "/usr/share/pixmaps/a.png");
        check("WSL: a bare name is a file only when it is in the current folder",
            InWsl("logo.png", exists: true) == "/home/me/logo.png" && InWsl("dialog-information") == "dialog-information" && InWsl("org.gnome.Foo") == "org.gnome.Foo");
        string? OnWindows(string icon) => NotifyCommandLine.ResolveIcon(icon, true, path => Path.GetFullPath(path, @"C:\work"), _ => false);
        check("Windows: relative paths are made full", OnWindows("logo.png") == @"C:\work\logo.png" && OnWindows(@".\art\logo.png") == @"C:\work\art\logo.png");
        check("Windows: a full path stays", OnWindows(@"D:\icons\a.ico") == @"D:\icons\a.ico");
        check("Links and empty values are left alone", OnWindows("https://x/a.png") == "https://x/a.png" && InWsl("file:///tmp/a.png") == "file:///tmp/a.png"
            && NotifyCommandLine.ResolveIcon(null, true, Path.GetFullPath, File.Exists) is null);
        check("The result is what BrimDeck accepts", NoticeIntake.IconRef(OnWindows("logo.png"), NoticeOrigin.Cli, null) is not null
            && NoticeIntake.IconRef(InWsl("./logo.png"), NoticeOrigin.Cli, "Ubuntu") is not null);
    }

    // W12: an application's expire_timeout closes the notice for it as expired, so "notify-send --wait -t" returns.
    private static void ExpireTimeout(Action<string, bool> check)
    {
        var server = new NotificationServer("1");
        var t0 = new DateTimeOffset(2026, 10, 24, 12, 0, 0, TimeSpan.Zero);
        uint Id(ServiceOutput output) => (uint)output.Bus[0].Body[0];
        uint timed = Id(server.Handle(Notify(5000), t0));
        uint never = Id(server.Handle(Notify(0), t0));
        uint byServer = Id(server.Handle(Notify(-1), t0));
        check("Only a positive timeout expires", server.NextExpiry == t0.AddSeconds(5));
        check("Nothing expires early", server.Expire(t0.AddSeconds(4.9)).Bus.Count == 0);
        var closed = server.Expire(t0.AddSeconds(5));
        check("It closes as expired when due", closed.Bus is [{ Member: "NotificationClosed", Body: [uint id, FreedesktopNotifications.Expired] }] && id == timed);
        check("Once", server.Expire(t0.AddSeconds(60)).Bus.Count == 0 && server.NextExpiry is null && server.Dismissed(timed).Count == 0);
        check("The others stay open", server.Dismissed(never).Count == 1 && server.Dismissed(byServer).Count == 1);

        uint replaced = Id(server.Handle(Notify(3000), t0));
        server.Handle(Notify(0, replaced), t0.AddSeconds(1));
        check("A replacement without a timeout keeps it open", server.NextExpiry is null && server.Dismissed(replaced).Count == 1);
        uint closedEarly = Id(server.Handle(Notify(3000), t0));
        server.Handle(Close(closedEarly), t0);
        check("A notice the application closed no longer expires", server.NextExpiry is null && server.Expire(t0.AddSeconds(10)).Bus.Count == 0);
    }

    // W14: the pause between starts grows and starts over only after an agent kept running a while.
    private static void Backoff(Action<string, bool> check)
    {
        var backoff = new RetryBackoff();
        var waits = Enumerable.Range(0, 7).Select(_ => backoff.Next().TotalSeconds).ToList();
        check("The pause grows to two minutes", waits.SequenceEqual([5d, 10, 20, 40, 80, 120, 120]));
        backoff.Ran(TimeSpan.FromSeconds(3));
        check("An agent that reported and ended at once does not start the pauses over", backoff.Next() == RetryBackoff.Longest);
        backoff.Ran(RetryBackoff.Stable);
        check("One that kept running does", backoff.Next() == RetryBackoff.Initial);
    }

    private static DBusMessage Notify(int timeout, uint replaces = 0) => new()
    {
        Type = DBusMessageType.MethodCall, Serial = 4, Sender = ":1.7", Destination = FreedesktopNotifications.Name, Path = FreedesktopNotifications.Path,
        Interface = FreedesktopNotifications.Interface, Member = "Notify", Signature = FreedesktopNotifications.NotifySignature,
        Body = ["app", replaces, "", "Title", "Body", new List<object>(), new Dictionary<object, object>(), timeout]
    };

    private static DBusMessage Close(uint id) => new()
    {
        Type = DBusMessageType.MethodCall, Serial = 5, Sender = ":1.7", Destination = FreedesktopNotifications.Name, Path = FreedesktopNotifications.Path,
        Interface = FreedesktopNotifications.Interface, Member = "CloseNotification", Signature = "u", Body = [id]
    };

    // Writes go nowhere (or fail); reads come from readable, or wait until cancelled.
    private sealed class Duplex(byte[] readable, bool failWrite = false, bool blockRead = false) : Stream
    {
        private readonly MemoryStream _in = new(readable);
        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override Task FlushAsync(CancellationToken token) => Task.CompletedTask;
        public override int Read(byte[] buffer, int offset, int count) => _in.Read(buffer, offset, count);
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            if (blockRead) await Task.Delay(Timeout.Infinite, token);
            return _in.Read(buffer.Span);
        }
        public override void Write(byte[] buffer, int offset, int count) { if (failWrite) throw new IOException("broken pipe"); }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
            => failWrite ? ValueTask.FromException(new IOException("broken pipe")) : ValueTask.CompletedTask;
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private static readonly DateTimeOffset T0 = new(2026, 10, 24, 12, 0, 0, TimeSpan.Zero);

    // W2: the user's own processes keep the agent; plumbing, WSL's init and relays, and the agent's own children do not.
    private static void IdleProcesses(Action<string, bool> check)
    {
        const uint User = 1000;
        const int Self = 500;
        List<LinuxProcess> plumbing =
        [
            new(1, 0, 0, "systemd"), new(2, 1, 0, "init-systemd(Ub"), new(9, 2, 0, "init"), new(40, 2, 0, "SessionLeader"), new(41, 40, 0, "Relay(500)"),
            new(100, 1, User, "systemd"), new(101, 100, User, "(sd-pam)"), new(102, 100, User, "dbus-daemon"), new(103, 100, User, "dbus-broker-lau"),
            new(104, 103, User, "dbus-broker"), new(Self, 41, User, "brimdeck-agent"), new(501, Self, User, "stat"), new(502, 501, User, "sh"),
            // Another user's and root's programs are theirs.
            new(600, 1, 0, "cron"), new(601, 1, 1001, "bash")
        ];
        check("W2: plumbing, relays and the agent's own children are idle", !WslIdle.Busy(plumbing, Self, User));
        check("W2: a terminal of the user's is use", WslIdle.Busy([.. plumbing, new(700, 41, User, "bash")], Self, User));
        check("W2: a background job left running is use too", WslIdle.Busy([.. plumbing, new(701, 1, User, "python3")], Self, User));
        check("W2: brim-notify running is use", WslIdle.Busy([.. plumbing, new(702, 700, User, "brimdeck-agent")], Self, User));
        check("W2: a parent loop does not hang the check", WslIdle.Busy([new(5, 6, User, "a"), new(6, 5, User, "b")], Self, User));

        var parsed = WslIdle.Parse(42, "Name:\tdbus-daemon\nUmask:\t0022\nState:\tS (sleeping)\nPid:\t42\nPPid:\t7\nUid:\t1000\t1001\t1000\t1000\n");
        check("W2: /proc status gives name, parent and the real user id", parsed == new LinuxProcess(42, 7, 1000, "dbus-daemon"));
        check("W2: a status without them is skipped", WslIdle.Parse(43, "Name:\tx\n") is null);
    }

    // W2: the agent ends only after the whole limit of idle checks; the bridge waits for the distribution to stop first.
    private static void IdleTiming(Action<string, bool> check)
    {
        var clock = new IdleClock(TimeSpan.FromMinutes(5));
        check("W2: not at the first idle check", !clock.Due(false, T0));
        check("W2: not before the limit", !clock.Due(false, T0.AddMinutes(4)));
        check("W2: use starts the count over", !clock.Due(true, T0.AddMinutes(4.5)) && !clock.Due(false, T0.AddMinutes(5)) && !clock.Due(false, T0.AddMinutes(9.9)));
        check("W2: once idle for the whole limit", clock.Due(false, T0.AddMinutes(10)));
        check("W2: a limit of zero never ends it", !new IdleClock(TimeSpan.Zero).Due(false, T0) && !new IdleClock(TimeSpan.Zero).Due(false, T0.AddDays(1)));
        check("W2: the idle code is none of the agent's others", !new[] { 0, NotifyCli.Usage, NotifyCli.Refused, NotifyCli.Unreachable, 127 }.Contains(WslLink.IdleExitCode));
        check("W2: no new start while the distribution stays up", !WslLink.StartAfterIdle(true, TimeSpan.FromMinutes(1)) && !WslLink.StartAfterIdle(true, WslLink.IdleRestart - TimeSpan.FromSeconds(1)));
        check("W2: nor while it is stopped", !WslLink.StartAfterIdle(false, TimeSpan.FromHours(2)));
        check("W2: at most once per IdleRestart, which is far longer than the agent's own limit", WslLink.StartAfterIdle(true, WslLink.IdleRestart) && WslLink.IdleRestart >= 4 * WslLink.IdleLimit);
    }

    // W6: the session bus is looked for where libdbus and GIO look, in their order.
    private static void BusDiscovery(Action<string, bool> check)
    {
        const uint User = 1000;
        BusLookup Look(Dictionary<string, string> variables, Dictionary<string, uint> sockets, Dictionary<string, string>? files = null) => new(
            name => variables.GetValueOrDefault(name), sockets.ContainsKey, path => sockets.TryGetValue(path, out var owner) ? owner : uint.MaxValue,
            folder => (files ?? []).Keys.Where(path => path.StartsWith(folder, StringComparison.Ordinal)), path => (files ?? []).GetValueOrDefault(path), "abc123");

        check("W6: DBUS_SESSION_BUS_ADDRESS comes first",
            DBusConnection.SessionAddress(User, Look(new() { ["DBUS_SESSION_BUS_ADDRESS"] = "unix:path=/x", ["XDG_RUNTIME_DIR"] = "/run/user/1000" }, new() { ["/run/user/1000/bus"] = User })) == "unix:path=/x");
        check("W6: then $XDG_RUNTIME_DIR/bus",
            DBusConnection.SessionAddress(User, Look(new() { ["XDG_RUNTIME_DIR"] = "/run/user/1000/" }, new() { ["/run/user/1000/bus"] = User })) == "unix:path=/run/user/1000/bus");
        check("W6: WSLg's runtime folder without a bus falls back to /run/user",
            DBusConnection.SessionAddress(User, Look(new() { ["XDG_RUNTIME_DIR"] = "/mnt/wslg/runtime-dir" }, new() { ["/run/user/1000/bus"] = User })) == "unix:path=/run/user/1000/bus");
        check("W6: a bus socket of another user is not taken",
            DBusConnection.SessionAddress(User, Look(new() { ["XDG_RUNTIME_DIR"] = "/tmp/evil" }, new() { ["/tmp/evil/bus"] = 1001 })) is null);
        check("W6: an unknown user id finds no socket",
            DBusConnection.SessionAddress(uint.MaxValue, Look(new() { ["XDG_RUNTIME_DIR"] = "/run/user/x" }, new() { ["/run/user/x/bus"] = uint.MaxValue })) is null);

        var autolaunch = new Dictionary<string, string>
        {
            ["/home/u/.dbus/session-bus/other-0"] = "DBUS_SESSION_BUS_ADDRESS=unix:abstract=/tmp/other\n",
            ["/home/u/.dbus/session-bus/abc123-0"] = "# This file allows processes on the machine\nDBUS_SESSION_BUS_ADDRESS='unix:abstract=/tmp/dbus-Q,guid=1'\nDBUS_SESSION_BUS_PID=88\n",
            ["/home/u/.dbus/session-bus/abc123-1"] = "DBUS_SESSION_BUS_ADDRESS=unix:abstract=/tmp/display1\n"
        };
        check("W6: last, this machine's autolaunch file for the display, unquoted",
            DBusConnection.SessionAddress(User, Look(new() { ["HOME"] = "/home/u", ["DISPLAY"] = ":0.0" }, [], autolaunch)) == "unix:abstract=/tmp/dbus-Q,guid=1");
        check("W6: another display's file is not taken",
            DBusConnection.SessionAddress(User, Look(new() { ["HOME"] = "/home/u", ["DISPLAY"] = ":2" }, [], autolaunch)) is null);
        check("W6: without DISPLAY there is no autolaunch bus", DBusConnection.SessionAddress(User, Look(new() { ["HOME"] = "/home/u" }, [], autolaunch)) is null);
        check("W6: display numbers", DBusConnection.DisplayNumber(":0") == "0" && DBusConnection.DisplayNumber("host:10.0") == "10" && DBusConnection.DisplayNumber("x") is null && DBusConnection.DisplayNumber(":") is null);
        check("W6: the agent looks again within seconds, not half a minute", WslLink.BusCheck <= TimeSpan.FromSeconds(5));
    }

    // W10: not the service, the agent still answers a call at once.
    private static void NotServing(Action<string, bool> check)
    {
        var call = ActionNotify([]);
        var output = NotificationServer.NotServing(call);
        check("W10: a call is answered with an error", output.Bus is [{ Type: DBusMessageType.Error, ErrorName: NotificationServer.UnknownMethod } error] && error.ReplySerial == call.Serial && output.ToBrimDeck.Count == 0);
        call.Flags |= DBusMessage.NoReplyExpected;
        check("W10: nothing for a call that expects no reply", NotificationServer.NotServing(call).Bus.Count == 0);
    }

    // W11: "body-markup" is said; only the body is read as markup.
    private static void BodyMarkup(Action<string, bool> check)
    {
        check("W11: body-markup is a capability", FreedesktopNotifications.Capabilities.Contains("body-markup"));
        var notice = FreedesktopNotifications.ToNotice(Body("Vec<u8> & co", "if a&lt;b and c&gt;d <b>bold</b>"), 1);
        check("W11: the summary is kept as it is", notice.Title == "Vec<u8> & co");
        check("W11: the body's escapes are decoded and its tags go", notice.Body == "if a<b and c>d bold");
    }

    // I1: an OSD's tag replaces the notice it sent before, within the same application only.
    private static void StackTags(Action<string, bool> check)
    {
        foreach (var hint in FreedesktopNotifications.StackHints)
            check("I1: " + hint + " gives the replace key", FreedesktopNotifications.ToNotice(Body("Volume", "", new() { [hint] = new DBusVariant("s", "volume") }), 1).ReplaceId == "stack:volume");
        check("I1: no tag, no key", FreedesktopNotifications.ToNotice(Body("x", ""), 1).ReplaceId is null);

        var hub = new NoticeHub();
        NoticeInput Input(uint id, string app, int level)
        {
            var message = FreedesktopNotifications.ToNotice(["", 0u, "", "Volume " + level, "", new List<object>(), new Dictionary<object, object> { ["synchronous"] = new DBusVariant("s", "volume") }, -1], id);
            message.AppName = app; message.Session = "server-1";
            return NoticeIntake.FromAgent(message, "Ubuntu", agentIsServer: true, T0);
        }
        var first = hub.Receive(Input(1, "osd", 10), T0);
        var second = hub.Receive(Input(2, "osd", 20), T0.AddSeconds(1));
        check("I1: the second step updates the first notice", first.Receipt == NoticeReceipt.Accepted && second.Receipt == NoticeReceipt.Updated && hub.Notices.Count == 1 && hub.Notices[0].Title == "Volume 20");
        check("I1: another application's same tag is its own notice", hub.Receive(Input(3, "other", 30), T0.AddSeconds(2)).Receipt == NoticeReceipt.Accepted && hub.Notices.Count == 2);
    }

    // I1: a transient notice shows and is listed, but is never written to the saved notices.
    private static void Transient(Action<string, bool> check)
    {
        check("I1: transient as a boolean", FreedesktopNotifications.ToNotice(Body("x", "", new() { ["transient"] = new DBusVariant("b", true) }), 1).Transient == true);
        check("I1: transient as a number", FreedesktopNotifications.ToNotice(Body("x", "", new() { ["transient"] = new DBusVariant("y", (byte)1) }), 1).Transient == true);
        check("I1: transient false is not transient", FreedesktopNotifications.ToNotice(Body("x", "", new() { ["transient"] = new DBusVariant("b", false) }), 1).Transient is null);

        var message = FreedesktopNotifications.ToNotice(Body("Copied", "", new() { ["transient"] = new DBusVariant("b", true) }), 7);
        message.Session = "s";
        var hub = new NoticeHub();
        var outcome = hub.Receive(NoticeIntake.FromAgent(message, "Ubuntu", agentIsServer: true, T0), T0);
        hub.Receive(NoticeIntake.FromAgent(new NoticeMessage { Origin = "dbus", Session = "s", NativeId = "8", Title = "Kept", AppName = "app" }, "Ubuntu", true, T0), T0);
        check("I1: a transient notice is received and shown", outcome.Receipt == NoticeReceipt.Accepted && outcome.Notice is { Transient: true } && hub.Notices.Count == 2);

        var folder = Path.Combine(Path.GetTempPath(), "brimdeck-wsl2-" + Guid.NewGuid().ToString("N"));
        try
        {
            var history = new NoticeHistory(folder, new NoticeHistory.PlainProtector());
            history.Save(hub.Notices, []);
            check("I1: only the other notice is saved", history.Load(out var saved, out _) == NoticeHistoryState.Loaded && saved is [{ Title: "Kept", Transient: false }]);
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }

    // I1: icons that are links within the icon folders are sent as the files they lead to; nothing else changes.
    private static void IconLinks(Action<string, bool> check)
    {
        var links = new Dictionary<string, string>
        {
            ["/usr/share/icons/hicolor/48x48/apps/apport.png"] = "../mimetypes/apport-real.png",
            ["/usr/share/icons/hicolor/48x48/mimetypes/apport-real.png"] = "/usr/share/pixmaps/apport.png",
            ["/usr/share/icons/hicolor/48x48/apps/escape.png"] = "../../../../../../home/u/secret.png",
            ["/usr/share/icons/hicolor/48x48/apps/away.png"] = "/home/u/x.png",
            ["/usr/share/icons/hicolor/48x48/apps/loop.png"] = "loop.png",
            ["/home/u/link.png"] = "/usr/share/pixmaps/apport.png",
            ["/usr/share/icons/hicolor/48x48/apps/broken.png"] = "gone.png"
        };
        var files = new HashSet<string> { "/usr/share/pixmaps/apport.png", "/home/u/secret.png", "/home/u/x.png", "/usr/share/icons/hicolor/64x64/apps/away.png", "/usr/share/icons/hicolor/48x48/apps/plain.png" };
        string? Resolve(string? icon) => LinuxIcons.Resolve(icon, links.GetValueOrDefault, files.Contains);

        check("I1: a chain of links within the trees resolves", Resolve("apport") == "/usr/share/pixmaps/apport.png");
        check("I1: an absolute path that is such a link too", Resolve("/usr/share/icons/hicolor/48x48/apps/apport.png") == "/usr/share/pixmaps/apport.png");
        check("I1: a plain file keeps its name", Resolve("plain") == "plain");
        check("I1: a link leaving the trees is passed over, as BrimDeck passes it over", Resolve("away") == "away" && Resolve("escape") == "escape");
        check("I1: a link from outside the trees is not followed", Resolve("/home/u/link.png") == "/home/u/link.png");
        check("I1: a loop or a dangling link changes nothing", Resolve("loop") == "loop" && Resolve("broken") == "broken");
        check("I1: names BrimDeck refuses and addresses are left alone", Resolve("../apport") == "../apport" && Resolve("a/b") == "a/b" && Resolve("file:///x.png") == "file:///x.png" && Resolve(null) is null);
        check("I1: the follow stops climbing above /", LinuxIcons.Normalize("/a/../../b") is null && LinuxIcons.Normalize("/usr//share/./icons/x/../y.png") == "/usr/share/icons/y.png");
        check("I1: BrimDeck still looks in the same places", LinuxIcons.Candidates("apport").First() == "/usr/share/icons/hicolor/48x48/apps/apport.png" && LinuxIcons.Candidates("apport").Last() == "/usr/share/pixmaps/apport.png");
    }

    // review-batch1 item 2: an expired notice is closed for BrimDeck too, so that its buttons go.
    private static void ExpiredForBrimDeck(Action<string, bool> check)
    {
        var server = new NotificationServer("1", session: "server-x");
        var reply = server.Handle(new DBusMessage
        {
            Type = DBusMessageType.MethodCall, Serial = 4, Sender = ":1.7", Destination = FreedesktopNotifications.Name, Path = FreedesktopNotifications.Path,
            Interface = FreedesktopNotifications.Interface, Member = "Notify", Signature = FreedesktopNotifications.NotifySignature,
            Body = ["app", 0u, "", "T", "B", new List<object> { "open", "Open" }, new Dictionary<object, object>(), 3000]
        }, T0);
        uint id = (uint)reply.Bus[0].Body[0];
        var expired = server.Expire(T0.AddSeconds(3));
        check("Item 2: the application hears it expired", expired.Bus is [{ Member: "NotificationClosed" }]);
        check("Item 2: BrimDeck hears it closed, as expired, for this run's notice", expired.ToBrimDeck is [{ Type: NoticeTypes.Close, Origin: "dbus", Session: "server-x", Reason: 1 } close] && close.NativeId == id.ToString());
        check("Item 2: an action after that reaches nothing", server.ActionInvoked(id, "open").Count == 0);
    }

    // review-batch1 item 6: a status written but not answered is not reported as receiving.
    private static async Task StatusNotConfirmed(Action<string, bool> check)
    {
        NotifySender Sender(NoticeMessage? reply) => new("1", _ => Task.FromResult(reply), _ => (null, 127, false), "unreachable", "not receiving");
        var status = NotifyCommandLine.Parse(["status"]);
        var output = Console.Out;
        Console.SetOut(TextWriter.Null);
        try
        {
            check("Item 6: no reply is not confirmed", await NotifyCli.RunAsync(status, Sender(NoticeProtocol.Reply(NoticeResults.Rejected, "no-reply"))) == NotifyCli.Unreachable);
            check("Item 6: nothing reached is unreachable as before", await NotifyCli.RunAsync(status, Sender(null)) == NotifyCli.Unreachable);
            check("Item 6: an accepted status is receiving", await NotifyCli.RunAsync(status, Sender(NoticeProtocol.Reply(NoticeResults.Accepted, "agent server"))) == 0);
        }
        finally { Console.SetOut(output); }
    }

    private static object[] Body(string summary, string body, Dictionary<object, object>? hints = null)
        => ["app", 0u, "", summary, body, new List<object>(), hints ?? new Dictionary<object, object>(), -1];

    private static DBusMessage ActionNotify(object[] actions) => new()
    {
        Type = DBusMessageType.MethodCall, Serial = 9, Sender = ":1.7", Destination = ":1.3", Path = FreedesktopNotifications.Path,
        Interface = FreedesktopNotifications.Interface, Member = "Notify", Signature = FreedesktopNotifications.NotifySignature,
        Body = ["app", 0u, "", "T", "B", actions.ToList(), new Dictionary<object, object>(), -1]
    };
}
