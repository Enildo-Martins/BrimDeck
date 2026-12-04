using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

// Session state, resolved approvals, persisted turns and the collapsed session list.
internal static partial class AgentHookTests
{
    private static void Sessions(Action<string, bool> check)
    {
        var folder = Path.Combine(Path.GetTempPath(), "BrimDeck-AgentSeen-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(folder);
            var current = store.Load();
            var profile = Profiles.Duplicate(current, current.CurrentProfile, "Other display");
            current.Profiles.Add(profile);
            var cached = Profiles.For(current, profile.Id);
            bool first = AgentHarnesses.MarkSeen("claude", current, [cached]);
            bool repeated = AgentHarnesses.MarkSeen("claude", current, [cached]);
            bool unknown = AgentHarnesses.MarkSeen("custom-agent", current, [cached]);
            store.Save(Profiles.Store(current, profile.Id, cached));
            check("Only the first report marks a catalog tool connected, including cached profiles and the next launch",
                first && !repeated && !unknown && current.AgentHarnessesSeen.SequenceEqual(["claude"])
                && cached.AgentHarnessesSeen.SequenceEqual(["claude"]) && store.Load().AgentHarnessesSeen.SequenceEqual(["claude"]));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

        var sessions = new AgentSessions();
        check("Sessions: a report adds a session and the same one again changes nothing", sessions.Apply(Report("working", title: "fix"), T0) && !sessions.Apply(Report("working"), T0.AddSeconds(5))
            && sessions.All.Single() is { State: AgentState.Working, Prompt: "fix", Project: "app", StartedAt: var started } && started == T0);
        sessions.Apply(Report("done", body: "Fixed."), T0.AddMinutes(1));
        sessions.Apply(Report("approval", session: "s2"), T0.AddMinutes(1));
        sessions.Apply(Report("idle", session: "s3"), T0.AddMinutes(1));
        check("Sessions: waiting for the user comes first, idle ones are not shown on the collapsed row",
            sessions.Active(T0.AddMinutes(2)).Select(s => s.Id).SequenceEqual(["s2", "s1"]) && sessions.All.Count == 3);
        check("Sessions: answered on the island, a waiting session works again", sessions.Answered("claude", "s2", T0.AddMinutes(2)) && sessions.All[0] is { Id: "s2", State: AgentState.Working }
            && !sessions.Answered("claude", "s1", T0.AddMinutes(2)));
        check("Sessions: a new prompt starts the words over", sessions.Apply(Report("working", title: "next"), T0.AddMinutes(3)) && sessions.All.First(s => s.Id == "s1") is { Prompt: "next", Message: "" });
        sessions.Apply(Report("done", body: "Ok."), T0.AddMinutes(4));
        check("Sessions: a finished turn turns idle after a while, a silent working one too, and one silent for longer than kept goes",
            sessions.Age(T0.AddMinutes(4) + AgentSessions.DoneFor, Keep) && sessions.All.First(s => s.Id == "s1").State == AgentState.Idle
            && sessions.Age(T0.AddMinutes(3) + AgentSessions.WorkingSilence, Keep) && sessions.All.First(s => s.Id == "s2") is { State: AgentState.Idle } quiet && quiet.Turns[^1].End == AgentTurnEnd.Unknown
            && sessions.Age(T0.AddMinutes(3) + Keep + TimeSpan.FromMinutes(2), Keep) && sessions.All.Count == 0);
        sessions.Apply(Report("working"), T0);
        check("Sessions: a session that ends goes at once", sessions.Apply(Report("ended"), T0.AddSeconds(1)) && sessions.All.Count == 0);
        for (int i = 0; i < AgentSessions.Limit + 5; i++) sessions.Apply(Report("working", session: "x" + i), T0.AddSeconds(i));
        check("Sessions: at most a limit is kept, the oldest go", sessions.All.Count == AgentSessions.Limit && sessions.All.All(s => s.Id != "x0"));

        var waits = new AgentSessions();
        waits.Apply(Report("working", title: "go"), T0);
        waits.Apply(Marked(Report("approval"), "aaaa"), T0.AddSeconds(1));
        check("Sessions: the result of another call leaves the wait, the result of its own ends it",
            !waits.Apply(Marked(Report("working"), "bbbb"), T0.AddSeconds(2)) && waits.All.Single() is { State: AgentState.Approval, Call: "aaaa" } still && still.UpdatedAt == T0.AddSeconds(2)
            && waits.Apply(Marked(Report("working"), "aaaa"), T0.AddSeconds(3)) && waits.All.Single() is { State: AgentState.Working, Call: null });
        waits.Apply(Marked(Report("approval"), "aaaa"), T0.AddSeconds(4));
        bool unmarked = waits.Apply(Report("working"), T0.AddSeconds(5)) && waits.All.Single().State == AgentState.Working;
        waits.Apply(Marked(Report("question"), "aaaa"), T0.AddSeconds(6));
        bool prompted = waits.Apply(Marked(Report("working", title: "next"), "bbbb"), T0.AddSeconds(7)) && waits.All.Single() is { State: AgentState.Working, Prompt: "next" };
        waits.Apply(Report("approval"), T0.AddSeconds(8));
        check("Sessions: a report without a mark, a new prompt, and any result when the wait has no mark end the wait",
            unmarked && prompted && waits.Apply(Marked(Report("working"), "cccc"), T0.AddSeconds(9)) && waits.All.Single().State == AgentState.Working);
        var starts = new AgentSessions();
        starts.Apply(Report("working", title: "go"), T0);
        bool working = !starts.Apply(Report("started"), T0.AddSeconds(1)) && starts.All.Single() is { State: AgentState.Working, Prompt: "go" } kept && kept.UpdatedAt == T0.AddSeconds(1);
        starts.Apply(Report("done", body: "Ok."), T0.AddMinutes(1));
        check("Sessions: a known session that says it started goes on as it was, at work or finished",
            working && !starts.Apply(Report("started"), T0.AddMinutes(2)) && starts.All.Single() is { State: AgentState.Done } shown && shown.UpdatedAt == T0.AddMinutes(1)
            && starts.Apply(Report("started", session: "new"), T0.AddMinutes(2)) && starts.All.Count == 2);
        var rests = new AgentSessions();
        rests.Apply(Report("working", title: "go"), T0);
        rests.Apply(Report("done", body: "Ok."), T0.AddMinutes(1));
        check("Sessions: idle said right after a finished turn leaves it showing for its time",
            !rests.Apply(Report("idle"), T0.AddMinutes(1).AddSeconds(1)) && rests.All.Single() is { State: AgentState.Done } done && done.UpdatedAt == T0.AddMinutes(1)
            && rests.Active(T0.AddMinutes(5)).Count == 1);
        var named = Report("working", title: "again"); named.Transcript = @"C:\t\s.jsonl";
        rests.Apply(named, T0.AddMinutes(2));
        rests.Apply(Report("working"), T0.AddMinutes(2).AddSeconds(5));
        check("Sessions: a session keeps the transcript its hook named", rests.Find("claude", "s1")?.Transcript == @"C:\t\s.jsonl" && rests.Find("claude", "nope") is null);
        check("Sessions: a turn the user stopped is idle; a session that is not at work is left as it is",
            rests.Interrupted("claude", "s1", T0.AddMinutes(3)) && rests.All.Single().State == AgentState.Idle
            && !rests.Interrupted("claude", "s1", T0.AddMinutes(3)) && !rests.Interrupted("claude", "nope", T0));
        Turns(check);
        Stacks(check);
    }

    private static readonly TimeSpan Keep = TimeSpan.FromHours(24);

    private static void Turns(Action<string, bool> check)
    {
        var sessions = new AgentSessions();
        sessions.Apply(Report("working", title: "first"), T0);
        sessions.Apply(Report("approval"), T0.AddMinutes(1));
        sessions.Answered("claude", "s1", T0.AddMinutes(2));
        sessions.Apply(Report("working"), T0.AddMinutes(2));
        sessions.Apply(Report("done", body: "Did it."), T0.AddMinutes(5));
        var one = sessions.All.Single();
        check("Turns: a prompt starts a turn that runs through its waits and ends with what was said",
            one.Turns.Count == 1 && one.Turns[0] is { Prompt: "first", End: AgentTurnEnd.Done, Reply: "Did it." } t && t.StartedAt == T0 && t.EndedAt == T0.AddMinutes(5)
            && one.FirstPrompt == "first" && one.Shown == "first");
        check("Turns: a finished turn stays finished on the page after it went idle",
            sessions.Age(T0.AddMinutes(5) + AgentSessions.DoneFor, Keep) && sessions.All.Single() is { State: AgentState.Idle, PageState: AgentState.Done });
        sessions.Apply(Report("working", title: "second"), T0.AddMinutes(20));
        sessions.Interrupted("claude", "s1", T0.AddMinutes(22));
        var two = sessions.All.Single();
        check("Turns: the user's stop ends a turn as stopped; the first prompt keeps naming the session",
            two.Turns.Count == 2 && two.Turns[1] is { Prompt: "second", End: AgentTurnEnd.Stopped } && two.PageState == AgentState.Idle && two.Shown == "first");
        sessions.Apply(Report("working", title: "third"), T0.AddMinutes(30));
        sessions.Apply(Report("working", title: "fourth"), T0.AddMinutes(31));
        check("Turns: a new prompt while one runs ends the running one", sessions.All.Single().Turns is { Count: 4 } four && four[2].End == AgentTurnEnd.Done && four[3].End == AgentTurnEnd.Running);
        check("Turns: the tool's name for the session names it", sessions.Titled("claude", "s1", " Fix the layout ") && sessions.All.Single().Shown == "Fix the layout"
            && !sessions.Titled("claude", "s1", "Fix the layout") && !sessions.Titled("claude", "s1", " ") && !sessions.Titled("claude", "nope", "x"));
        for (int i = 0; i < AgentSessions.TurnLimit + 3; i++) sessions.Apply(Report("working", title: "p" + i), T0.AddHours(1).AddMinutes(i));
        check("Turns: at most a limit is kept, the oldest go", sessions.All.Single().Turns is { Count: AgentSessions.TurnLimit } kept && kept[^1].Prompt == "p" + (AgentSessions.TurnLimit + 2));
        var late = new AgentSessions();
        late.Apply(Report("done", body: "Ok."), T0);
        check("Turns: a turn seen only as it finishes is kept whole", late.All.Single().Turns is [{ End: AgentTurnEnd.Done, Reply: "Ok." }]);
        check("Turns: a forgotten session goes until it reports again", late.Forget("claude", "s1") && late.All.Count == 0 && !late.Forget("claude", "s1"));

        var unseen = new AgentSessions();
        unseen.Apply(Report("working"), T0);
        check("Turns: a turn begun before BrimDeck saw it takes its prompt from the transcript, once",
            unseen.All.Single().Turns is [{ Prompt: "" }] && unseen.Prompted("claude", "s1", " Fix it ") && unseen.All.Single() is { Prompt: "Fix it", FirstPrompt: "Fix it" } p
            && p.Turns[0].Prompt == "Fix it" && !unseen.Prompted("claude", "s1", "Other") && !unseen.Prompted("claude", "s1", null)
            && AgentTitles.LastPrompt(["{\"type\":\"last-prompt\",\"lastPrompt\":\"A\"}", "{\"type\":\"user\",\"lastPrompt\":\"X\"}", "{\"type\":\"last-prompt\",\"lastPrompt\":\"B\"}"]) == "B"
            && AgentTitles.LastPrompt(["{\"type\":\"user\"}"]) is null);

        // Kept with the notices: written and read back whole, and brought back after a restart.
        var keptSessions = new AgentSessions();
        keptSessions.Apply(Report("working", title: "first"), T0);
        keptSessions.Apply(Report("done", body: "Did it."), T0.AddMinutes(5));
        keptSessions.Titled("claude", "s1", "Named");
        keptSessions.Apply(Report("working", title: "second", session: "s2"), T0.AddMinutes(6));
        keptSessions.Apply(Report("approval", session: "s2"), T0.AddMinutes(7));
        string folder = Path.Combine(Path.GetTempPath(), "brimdeck-agents-" + Guid.NewGuid().ToString("N"));
        try
        {
            var history = new NoticeHistory(folder, new NoticeHistory.PlainProtector());
            bool written = history.Save([], [], agents: keptSessions.All);
            bool read = history.Load(out _, out _, out var agents) == NoticeHistoryState.Loaded;
            var back = new AgentSessions();
            bool restored = back.Restore(agents, T0.AddMinutes(10), Keep);
            check("Kept sessions: saved with the notices and read back with their turns, name and state; one that waited works again",
                written && read && back.All.Count == 2 && back.Find("claude", "s1") is { Title: "Named", PageState: AgentState.Done, FirstPrompt: "first" } kept1
                && kept1.Turns is [{ Prompt: "first", End: AgentTurnEnd.Done, Reply: "Did it." }] && kept1.Shown == "Named"
                && back.Find("claude", "s2") is { State: AgentState.Working, Call: null } && restored);
            check("Kept sessions: ones silent for longer than kept are not brought back",
                !new AgentSessions().Restore(agents, T0.AddMinutes(10) + Keep + TimeSpan.FromHours(1), Keep));
            var live = new AgentSessions();
            live.Apply(Report("working", title: "third"), T0.AddMinutes(20));
            live.Restore(agents, T0.AddMinutes(21), Keep);
            check("Kept sessions: a session that reported meanwhile keeps its own turn, with the earlier ones before it",
                live.Find("claude", "s1") is { Title: "Named" } merged && merged.Turns.Select(t => t.Prompt).SequenceEqual(["first", "third"]) && merged.StartedAt == T0);
            var unprompted = new AgentSessions();
            unprompted.Apply(Report("working", title: "third"), T0.AddMinutes(20));
            unprompted.Restore([.. agents.Select(s => s with { FirstPrompt = null! })], T0.AddMinutes(21), Keep);
            check("Kept sessions: one kept without a first prompt leaves the live session's own",
                unprompted.Find("claude", "s1") is { FirstPrompt: "third" });
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }

        check("Titles: Claude Code's last name in its transcript",
            AgentTitles.ClaudeTitle(["{\"type\":\"user\",\"message\":{\"content\":\"custom-title\"}}", "{\"type\":\"custom-title\",\"customTitle\":\"A\",\"sessionId\":\"s\"}",
                "not json \"type\":\"custom-title\"", "{\"type\":\"custom-title\",\"customTitle\":\"B\",\"sessionId\":\"s\"}"]) == "B"
            && AgentTitles.ClaudeTitle(["{\"type\":\"user\"}"]) is null);
        check("Titles: Codex's last name for the session in its index",
            AgentTitles.CodexTitle(["{\"id\":\"a1\",\"thread_name\":\"Old\"}", "{\"id\":\"b2\",\"thread_name\":\"Other\"}", "{\"id\":\"a1\",\"thread_name\":\"New\"}"], "a1") == "New"
            && AgentTitles.CodexTitle(["{\"id\":\"a1x\",\"thread_name\":\"Near\"}"], "a1") is null);
    }

    private static AgentSession Session(string harness, string id, AgentState state, int minute)
        => new(harness, harness, id, state, "app", "", "", T0, T0.AddMinutes(minute)) { Since = T0.AddMinutes(minute) };

    private static void Stacks(Action<string, bool> check)
    {
        check("Stack: nothing to show without sessions", AgentStacks.Of([]) is null);
        var waiting = AgentStacks.Of([Session("claude", "a", AgentState.Approval, 5), Session("claude", "b", AgentState.Question, 2), Session("codex", "c", AgentState.Working, 1)])!;
        check("Stack: more than one waiting counts them; the one that has waited longest is in front",
            waiting is { Label: AgentLabel.Waiting, Count: 2 } && waiting.Front.Id == "b");
        var many = AgentStacks.Of([.. Enumerable.Range(0, 7).Select(i => Session("claude", "s" + i, AgentState.Working, i))])!;
        check("Stack: at most five icons, the count says all", many is { Label: AgentLabel.Working, Count: 7, Shown.Count: AgentStacks.MaxShown });

    }
}
