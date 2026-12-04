using BrimDeck.Core;
using BrimDeck.Core.Notices;

// The notices page's source filter and search: which family a notice is of, which choices the filter offers, what a search finds
// and how a found row reads, the list with both, the filters giving way to a notice the panel opens for, and the header's fit.
internal static class NoticeFilterTests
{
    public static void Run(Action<string, bool> check)
    {
        Families(check);
        Matching(check);
        Hits(check);
        Listing(check);
        Fit(check);
        Marks(check);
    }

    private static Notice Windows(string appId, string app, string title = "", string body = "") => new()
    {
        Origin = NoticeOrigin.Windows, AppId = appId, AppKey = NoticeKeys.Windows(appId), AppName = app, Title = title, Body = body, ReceivedAt = DateTimeOffset.Now
    };

    private static void Families(Action<string, bool> check)
    {
        var done = new Notice { Origin = NoticeOrigin.Cli, AppKey = "cli:Claude Code", AppName = "Claude Code", ReplaceKey = "agent-done:claude:s1", Title = "Done" };
        var ask = new Notice { Origin = NoticeOrigin.Cli, AppKey = "cli:Codex", AppName = "Codex", ReplaceKey = "agent:codex:s2", Title = "Run" };
        var wsl = new Notice { Origin = NoticeOrigin.Wsl, AppKey = "wsl:Ubuntu:Claude Code", AppName = "Claude Code", ReplaceKey = "agent:claude:s3" };
        check("filter: an agent hook's finished turn, approval and WSL question are agents' notices",
            NoticeFamilies.Of(done) == NoticeFamily.Agents && NoticeFamilies.Of(ask) == NoticeFamily.Agents && NoticeFamilies.Of(wsl) == NoticeFamily.Agents);
        check("filter: a Windows notification of a tool's own desktop app (by its exact id, any case) is an agent's",
            NoticeFamilies.Of(Windows("ByteDance.Trae", "TRAE")) == NoticeFamily.Agents && NoticeFamilies.Of(Windows("anysphere.cursor", "Cursor")) == NoticeFamily.Agents);
        check("filter: a name alone does not make an agent's notice",
            NoticeFamilies.Of(Windows("Some.Other.App", "Claude Code")) == NoticeFamily.Apps && NoticeFamilies.Of(new Notice { Origin = NoticeOrigin.Cli, AppName = "Codex", ReplaceKey = "build:1" }) == NoticeFamily.Apps);
        check("filter: a Windows id of a tool counts only for Windows notifications",
            NoticeFamilies.Of(new Notice { Origin = NoticeOrigin.Cli, AppId = "ByteDance.Trae", AppName = "x" }) == NoticeFamily.Apps);
        var mailbox = new Notice { Origin = NoticeOrigin.Internal, AppKey = new BrimDeck.Core.Mail.MailAccount().AppKey, AppName = "QQ 邮箱" };
        var webMail = Windows("Chrome", "Gmail · Chrome"); webMail.Timing = new NoticeTiming { Kind = NoticeTimeKind.Mail };
        var reminder = Windows("Microsoft.OutlookForWindows_8wekyb3d8bbwe!Microsoft.OutlookforWindows", "Outlook"); reminder.Timing = new NoticeTiming { Kind = NoticeTimeKind.Event };
        check("filter: a mailbox's notice and a notification sorted as mail are mail", NoticeFamilies.Of(mailbox) == NoticeFamily.Mail && NoticeFamilies.Of(webMail) == NoticeFamily.Mail);
        check("filter: an event's reminder from a mail program stays an application's", NoticeFamilies.Of(reminder) == NoticeFamily.Apps);
        check("filter: \"全部\" holds every family", NoticeFamilies.In(done, NoticeFamily.All) && NoticeFamilies.In(mailbox, NoticeFamily.All) && !NoticeFamilies.In(mailbox, NoticeFamily.Apps));

        var app = Windows("QQ", "QQ", "群", "消息");
        check("filter: only applications' notices, no hooks, no mailbox: no filter", NoticeFamilies.Shown([app], false, false).Count == 0);
        check("filter: hooks installed offer Agents without mail",
            NoticeFamilies.Shown([app], true, false).SequenceEqual([NoticeFamily.All, NoticeFamily.Apps, NoticeFamily.Agents]));
        check("filter: a kept agent notice offers Agents without hooks", NoticeFamilies.Shown([app, done], false, false).Contains(NoticeFamily.Agents));
        check("filter: a mailbox offers Mail; a kept mail notice too",
            NoticeFamilies.Shown([app], false, true).SequenceEqual([NoticeFamily.All, NoticeFamily.Apps, NoticeFamily.Mail]) && NoticeFamilies.Shown([webMail], false, false).Contains(NoticeFamily.Mail));
        check("filter: all four in order", NoticeFamilies.Shown([app, mailbox, ask], false, false).SequenceEqual([NoticeFamily.All, NoticeFamily.Apps, NoticeFamily.Agents, NoticeFamily.Mail]));
        check("filter: a chosen family that is no longer offered falls back to all",
            NoticeFamilies.Settle(NoticeFamily.Mail, [NoticeFamily.All, NoticeFamily.Apps, NoticeFamily.Agents]) == NoticeFamily.All
            && NoticeFamilies.Settle(NoticeFamily.Agents, [NoticeFamily.All, NoticeFamily.Apps, NoticeFamily.Agents]) == NoticeFamily.Agents
            && NoticeFamilies.Settle(NoticeFamily.Apps, []) == NoticeFamily.All);
    }

    private static void Matching(Action<string, bool> check)
    {
        check("search: terms split on white space, repeated ones once", NoticeSearch.Terms("  trae  Build\ttrae ").SequenceEqual(["trae", "Build"]) && NoticeSearch.Terms("   ").Count == 0);
        var notice = Windows("ByteDance.Trae", "TRAE", "任务完成 · 运行命令", "两步都完成了：命令 echo hello");
        notice.Context = "D:\\Projects\\BrimDeck";
        check("All search terms must match, ignoring case across title, body, source and context",
            NoticeSearch.Matches(notice, ["运行命令", "ECHO", "trae", "brimdeck"], false)
            && !NoticeSearch.Matches(notice, ["trae", "invoice"], false));
        var code = Windows("Microsoft.YourPhone", "手机连接", "短信", "您的验证码是 482193，5 分钟内有效");
        check("search: a hidden code is not found, a shown one is", !NoticeSearch.Matches(code, ["482193"], true) && !NoticeSearch.Matches(code, ["4821"], true) && NoticeSearch.Matches(code, ["482193"], false));
        var (_, hiddenBody, _, _) = NoticeSearch.Words(code, true);
        check("search: the hidden code's words are those the row shows", !hiddenBody.Contains("482193") && hiddenBody.Contains('•'));
    }

    private static void Hits(Action<string, bool> check)
    {
        bool Wide(string _) => true;
        Func<string, bool> Chars(int count) => text => text.Length <= count;
        IReadOnlyList<string> trae = ["trae"];

        var titled = NoticeSearch.Hit("Trae 国际版使用体验", "“开发调优”中有新话题", "论坛", "", trae, Wide);
        check("hit: a title match is marked in the title and the preview is the body's first line",
            titled.Title == "Trae 国际版使用体验" && titled.TitleMarks.SequenceEqual([new TextMark(0, 4)]) && titled.Preview == "“开发调优”中有新话题" && titled.PreviewMarks.Count == 0);


        string longBody = "你好，感谢注册我们的服务，请先完成邮箱验证再继续使用。欢迎使用 TRAE，你的账号已经开通，可以开始了";
        var deep = NoticeSearch.Hit("字节跳动", longBody, "Mail", "", trae, Chars(20));
        check("hit: a match beyond what the line shows starts the preview a little before it, after …",
            deep.Preview.StartsWith(NoticeSearch.Ellipsis) && deep.PreviewMarks.Count == 1
            && deep.Preview.Substring(deep.PreviewMarks[0].Start, 4) == "TRAE");

        var app = NoticeSearch.Hit("任务完成 · 运行命令并提问", "两步都完成了：命令 echo hello", "TRAE", "", trae, Wide);
        check("hit: a match only in the application's name puts the name in front, marked",
            app.Preview == "TRAE · 两步都完成了：命令 echo hello" && app.PreviewMarks.SequenceEqual([new TextMark(0, 4)]));
        var context = NoticeSearch.Hit("已完成", "测试通过", "Claude Code", "D:\\Projects\\BrimDeck", ["brimdeck"], Wide);
        check("hit: a match only in the context line puts the context in front", context.Preview.StartsWith("D:\\Projects\\BrimDeck · ") && context.PreviewMarks.Count == 1);
        var untitled = NoticeSearch.Hit("", "", "Backup Tool", "", ["backup"], Wide);
        check("hit: a notice without title or body shows the application's name, marked once in each",
            untitled.Title == "Backup Tool" && untitled.TitleMarks.Count == 1 && untitled.Preview == "Backup Tool" && untitled.PreviewMarks.Count == 1);
        var cut = NoticeSearch.Hit("x", new string('字', 400) + " trae", "App", "", trae, Wide, max: 160);
        check("hit: the preview keeps to its most characters", cut.Preview.Length <= 160);
        check("hit: overlapping and repeated matches are joined and all marked",
            NoticeSearch.Marks("Trae trae TRAE", ["tra", "rae"]).SequenceEqual([new TextMark(0, 4), new TextMark(5, 4), new TextMark(10, 4)]));
    }

    private static void Listing(Action<string, bool> check)
    {
        var today = DateTime.Today;
        Notice At(string id, DateTime local, string app, string title, string? replace = null) => new() { Id = id, ReceivedAt = new DateTimeOffset(local), AppName = app, Title = title, ReplaceKey = replace, Origin = NoticeOrigin.Cli };
        var agentToday = At("agent", today.AddHours(10), "Claude Code", "已完成", "agent-done:claude:s1");
        var appToday = At("app", today.AddHours(11), "QQ", "产品群");
        var agentOld = At("agent-old", today.AddDays(-2).AddHours(9), "Codex", "release 构建", "agent-done:codex:s2");
        Notice[] notices = [appToday, agentToday, agentOld];
        var none = new HashSet<string>();
        List<string> Ids(NoticeListFilter filter) => notices.Where(n => NoticePageFocus.Listed(n, filter, none)).Select(n => n.Id).ToList();

        check("list: a family lists its notices of every day", Ids(new(false, NoticeFamily.Agents)).SequenceEqual(["agent", "agent-old"]));
        check("list: a search looks through the earlier notices too", Ids(new(false, Query: "release")).SequenceEqual(["agent-old"]));
        check("list: a search keeps to the family", Ids(new(false, NoticeFamily.Apps, "release")).Count == 0);
        check("list: a search keeps to the unread ones", Ids(new(true, Query: "已完成")).Count == 0
            && notices.Where(n => NoticePageFocus.Listed(n, new(true, Query: "已完成"), new HashSet<string> { "agent" })).Select(n => n.Id).SequenceEqual(["agent"]));
        check("list: the unread filter and the family combine", notices.Count(n => NoticePageFocus.Listed(n, new(true, NoticeFamily.Apps), new HashSet<string> { "agent" })) == 0);

        // The notice the panel opens for: the filters that would hide it give way.
        int Row(Notice notice) => Array.IndexOf(notices, notice);
        var opened = NoticePageFocus.Settle(notices, "app", "app", new(false, NoticeFamily.Agents, "release"), none, Row);
        check("give way: the family goes back to all and the search closes for the notice opened for",
            opened.Picked == "app" && opened.Filter.Family == NoticeFamily.All && opened.Filter.Query == "");
        var kept = NoticePageFocus.Settle(notices, "agent", "agent", new(false, NoticeFamily.Agents, "已完成"), none, Row);
        check("give way: filters that show the notice opened for stay", kept.Filter.Family == NoticeFamily.Agents && kept.Filter.Query == "已完成");
        var hidden = NoticePageFocus.Settle(notices, "app", null, new(false, NoticeFamily.Agents), none, Row);
        check("give way: a picked notice the family hides gives way to the newest, the family stays", hidden.Picked is null && hidden.Filter.Family == NoticeFamily.Agents);
    }

    private static void Fit(Action<string, bool> check)
    {
        double[] labels = [23, 23, 32, 23];
        check("A wide toolbar shows the source names",
            NoticeToolbarFit.Fit(760, 28, 718, labels).Form == NoticeFilterForm.Text);
        check("A crowded toolbar leaves room for the clock",
            NoticeToolbarFit.Fit(440, 80, 398, labels).Form == NoticeFilterForm.None);
    }

    // What a search found is marked with the accent behind the primary text, which keeps 4.5:1 on every row fill of every built-in theme.
    private static void Marks(Action<string, bool> check)
    {
        var looks = PanelThemes.BuiltIns.SelectMany(theme => theme.File.Night is null ? new[] { (theme, false) } : [(theme, false), (theme, true)]);
        var failures = new List<string>();
        foreach (var (theme, night) in looks)
        {
            var palette = PanelThemes.Resolve(theme, night);
            var fill = NoticeSearch.MarkFill(palette);
            var grounds = palette.SurfaceStops.Concat(new[] { "hover", "fillSelected", "pressed" }.Select(key => palette[key].Over(palette.Surface)));
            double lowest = grounds.Min(ground => ThemeColor.Contrast(palette["textPrimary"], fill.Over(ground)));
            if (lowest < PanelThemes.TextContrast - .01) failures.Add($"{theme.Id}{(night ? " (night)" : "")}: {lowest:0.00}");
            if (fill.A <= NoticeSearch.MarkFloor) failures.Add($"{theme.Id}{(night ? " (night)" : "")}: mark at its floor");
        }
        check("marks: the found text's fill keeps the primary text readable on every row fill, and shows, in every built-in theme"
            + (failures.Count > 0 ? ": " + string.Join("; ", failures) : ""), failures.Count == 0);
    }
}
