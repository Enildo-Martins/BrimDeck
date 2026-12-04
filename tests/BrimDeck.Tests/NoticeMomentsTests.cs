using System.Diagnostics;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

// Dates and times read from a notice's words (NoticeMoments): every kind of writing in Chinese and English, what must not be
// read, ranges, days that cross midnight or a year, repeats and the limit, and the words shown. Fixed clocks and a made-up zone.
internal static class NoticeMomentsTests
{
    private static readonly TimeZoneInfo China = TimeZoneInfo.CreateCustomTimeZone("Test/China", TimeSpan.FromHours(8), "Test China", "Test China");
    // 2026-11-22 14:18 in UTC+8, a Sunday: the design's example.
    private static readonly DateTimeOffset Sunday = At(2026, 11, 22, 14, 18);

    private static DateTimeOffset At(int y, int mo, int d, int h, int mi) => new DateTimeOffset(y, mo, d, h, mi, 0, TimeSpan.FromHours(8));
    private static DateTime T(int mo, int d, int h = 0, int mi = 0, int y = 2026) => new(y, mo, d, h, mi, 0);

    private static IReadOnlyList<NoticeMoment> Find(string body, DateTimeOffset? at = null) => NoticeMoments.Find("", body, at ?? Sunday, China);

    // Exactly one moment with this start (and end, all-day).
    private static bool One(string body, DateTime start, DateTime? end = null, bool allDay = false, DateTimeOffset? at = null)
        => Find(body, at) is [var m] && m.Start == start && m.End == end && m.AllDay == allDay;

    private static void All(Action<string, bool> check, string name, (string Text, DateTime Start, DateTime? End)[] cases, DateTimeOffset? at = null, bool allDay = false)
    {
        var wrong = cases.Where(c => !One(c.Text, c.Start, c.End, allDay, at)).Select(c => c.Text).ToList();
        if (wrong.Count > 0) Console.WriteLine("  not read as expected: " + string.Join(" | ", wrong));
        check(name, wrong.Count == 0);
    }

    private static void None(Action<string, bool> check, string name, string[] texts, DateTimeOffset? at = null)
    {
        var wrong = texts.Where(text => Find(text, at).Count > 0).ToList();
        if (wrong.Count > 0) Console.WriteLine("  read though it must not be: " + string.Join(" | ", wrong));
        check(name, wrong.Count == 0);
    }

    public static void Run(Action<string, bool> check)
    {
        string language = Loc.Language;
        Loc.Use(Loc.Chinese);
        try
        {
            Design(check);
            DayWords(check);
            Weekdays(check);
            Dates(check);
            Times(check);
            Ranges(check);
            Undated(check);
            Midnight(check);
            Years(check);
            Rejected(check);
            Context(check);
            Repeats(check);
            Long(check);
        }
        finally { Loc.Use(language); }
    }

    private static void Design(Action<string, bool> check)
    {
        var found = NoticeMoments.Find("周会改到周四下午三点", "王敏：会议室改到 5 楼，请确认能否参加。", Sunday, China);
        check("The design's example is Thursday 15:00, from the title, without an end", found is [var m] && m.Start == T(11, 26, 15) && m.End is null && !m.AllDay
            && m.InTitle && m.Text == "周四下午三点" && m.Index == 4 && m.Length == 6);
        // The narrow board: a time in the title and a date in the body.
        var two = NoticeMoments.Find("【重要】评审改到周四 15:00", "各位好：原定 11 月 25 日的评审改期。", Sunday, China);
        check("A time in the title and a date in the body are both offered, the title's first", two is [var a, var b] && a.InTitle && a.Start == T(11, 26, 15)
            && !b.InTitle && b.AllDay && b.Start == T(11, 25) && b.Text == "11 月 25 日");
    }

    private static void DayWords(Action<string, bool> check)
    {
        check("Relative dates in Chinese and English use the day of the notice",
            One("明晚七点半", T(11, 23, 19, 30)) && One("Lunch tomorrow at 12:30 PM", T(11, 23, 12, 30)));
        None(check, "A relative day alone does not specify an event", ["明天见"]);
    }

    private static void Weekdays(Action<string, bool> check)
    {
        var wednesday = At(2026, 11, 25, 10, 0);
        check("An unqualified weekday is the nearest, while next week crosses Sunday",
            One("周四 15:00", T(11, 26, 15), at: wednesday)
            && One("next Thursday 3pm", T(12, 3, 15), at: wednesday));
        check("A weekday without a time describes a whole day", One("周四见", T(11, 26), allDay: true));
        None(check, "A weekday earlier today is past", ["周三 9:00"], wednesday);
    }

    private static void Dates(Action<string, bool> check)
    {
        All(check, "Written dates carry the specified time",
        [
            ("十一月二十六日下午三点", T(11, 26, 15), null),
            ("2026-11-26 15:00", T(11, 26, 15), null),
            ("Thursday, November 26, 2026 at 3:00 PM", T(11, 26, 15), null)
        ]);
        check("A written date alone is a whole day", One("11月26日", T(11, 26), allDay: true));
        None(check, "Ambiguous, contradictory and impossible dates are skipped", ["11/26", "11月26日 周五 15:00", "2月30日 15:00"]);
    }

    private static void Times(Action<string, bool> check)
    {
        check("An afternoon time alone uses the day the notice arrived",
            One("三点半开会", T(11, 22, 15, 30)) && One("3pm", T(11, 22, 15)));
    }

    private static void Ranges(Action<string, bool> check)
    {
        All(check, "Time ranges on one day",
        [
            ("15:00–16:00", T(11, 22, 15), T(11, 22, 16)), ("15:00-16:00", T(11, 22, 15), T(11, 22, 16)), ("周四下午三点到四点", T(11, 26, 15), T(11, 26, 16)),
            ("周四下午3-4点", T(11, 26, 15), T(11, 26, 16)), ("周四下午三到四点", T(11, 26, 15), T(11, 26, 16)), ("周四 3:00 - 4:00 PM", T(11, 26, 15), T(11, 26, 16)),
            ("Thursday 3-4pm", T(11, 26, 15), T(11, 26, 16)), ("Thursday 11am-1pm", T(11, 26, 11), T(11, 26, 13)), ("Thursday 3pm to 4:30pm", T(11, 26, 15), T(11, 26, 16, 30)),
            ("周四上午11点到1点", T(11, 26, 11), T(11, 26, 13)), ("周四 9:00~10:30", T(11, 26, 9), T(11, 26, 10, 30)), ("周四 11:00-1:00", T(11, 26, 11), T(11, 26, 13)),
            ("周四 3点至5点", T(11, 26, 15), T(11, 26, 17)), ("周四晚上10点到12点", T(11, 26, 22), T(11, 27, 0))
        ]);
        All(check, "Ranges across midnight and across days",
        [
            ("周五 22:00-02:00", T(11, 27, 22), T(11, 28, 2)), ("周五 23:00-1:00", T(11, 27, 23), T(11, 28, 1)),
            ("11月23日 20:00 – 11月25日 12:00", T(11, 23, 20), T(11, 25, 12)), ("Nov 23 8pm - Nov 25 noon", T(11, 23, 20), T(11, 25, 12))
        ]);
        All(check, "Days from one date to another are whole days",
        [
            ("11月23日至25日", T(11, 23), T(11, 25)), ("11月23日-25日", T(11, 23), T(11, 25)), ("11月28日至12月2日", T(11, 28), T(12, 2)),
            ("11月28日至2日", T(11, 28), T(12, 2)), ("Nov 23-25", T(11, 23), T(11, 25)), ("Nov 23 – Nov 25", T(11, 23), T(11, 25)), ("Nov 23-25, 2026", T(11, 23), T(11, 25))
        ], allDay: true);
        check("A range longer than a working day keeps only its start", One("周四 15:00-14:00", T(11, 26, 15)) && One("周四 7:00-23:30", T(11, 26, 7)));
        check("An end before the start or too far away keeps only the start", One("11月25日 12:00 – 11月23日 20:00", T(11, 25, 12)) && One("11月23日至2027年3月1日", T(11, 23), allDay: true));
        check("A range still running is offered; a start alone more than 10 minutes past is not", One("14:00-15:00 的会议已开始", T(11, 22, 14), T(11, 22, 15))
            && Find("14:00 的会议开始了").Count == 0 && One("14:10 开始", T(11, 22, 14, 10)));
        None(check, "A range already over is not offered", ["11:00-12:00", "11月20日至21日"]);
    }

    private static void Undated(Action<string, bool> check)
    {
        check("A time not yet reached is today's", One("15:00开会", T(11, 22, 15)));
        None(check, "A time a few hours past is past", ["10:00的会议纪要已发出", "上午9点的会已结束"]);
        var lateNight = At(2026, 11, 22, 23, 30);
        check("A time that was more than 12 hours ago is tomorrow's", One("早上8点集合", T(11, 23, 8), at: lateNight) && One("9:00-10:00 例会", T(11, 23, 9), T(11, 23, 10), at: lateNight));
        check("Past but within 12 hours is dropped, not moved", Find("12:00 的会", lateNight).Count == 0);
    }

    private static void Midnight(Action<string, bool> check)
    {
        var beforeMidnight = At(2026, 11, 22, 23, 50);
        var afterMidnight = At(2026, 11, 23, 0, 5);
        check("Just before midnight, 明天 is the next day", One("明天9点", T(11, 23, 9), at: beforeMidnight) && One("tomorrow 9am", T(11, 23, 9), at: beforeMidnight));
        check("Just before midnight, 00:30 is the coming night's", One("00:30 上线", T(11, 23, 0, 30), at: beforeMidnight));
        check("Just after midnight, 明天 is the day after", One("明天 9:00", T(11, 24, 9), at: afterMidnight) && One("今晚11点", T(11, 23, 23), at: afterMidnight)
            && One("23:30", T(11, 23, 23, 30), at: afterMidnight));
        check("Just after midnight, 周一 is today and 昨天 is past", One("周一 15:00", T(11, 23, 15), at: afterMidnight) && Find("昨天下午3点", afterMidnight).Count == 0);
        check("The zone decides the day: the same moment is Monday in UTC+8", NoticeMoments.Find("", "今天下午3点", new DateTimeOffset(2026, 11, 22, 16, 30, 0, TimeSpan.Zero), China) is [var m]
            && m.Start == T(11, 23, 15));
    }

    private static void Years(Action<string, bool> check)
    {
        var december = At(2026, 12, 28, 10, 0);
        check("A January date seen in December is next year's", One("1月5日 10:00", T(1, 5, 10, y: 2027), at: december) && One("Jan 5 10am", T(1, 5, 10, y: 2027), at: december));
        check("Day words and weekdays cross the year", One("周五上午10点", T(1, 1, 10, y: 2027), at: december) && One("下周一 9:00", T(1, 4, 9, y: 2027), at: december)
            && One("大后天 9:00", T(12, 31, 9), at: december));
        check("A range across the year", One("12月30日至1月2日", T(12, 30), T(1, 2, y: 2027), allDay: true, at: december));
        check("A December date seen in January is last year's, so past", Find("12月31日 15:00", At(2027, 1, 2, 10, 0)).Count == 0);
        check("A date just past is this year's and dropped, not pushed to next year", Find("11月20日的会议纪要").Count == 0 && Find("Nov 20 recap").Count == 0
            && Find("9月1日 10:00").Count == 0);
        check("The nearest year wins", One("3月1日", T(3, 1, y: 2027), allDay: true));
        None(check, "An earlier year written out is past; years far ahead are not offered", ["2025年11月26日 15:00", "2025-11-26", "2030年1月1日"]);
        check("A written later year is kept", One("2027年1月5日 10:00", T(1, 5, 10, y: 2027)));
    }

    private static void Rejected(Action<string, bool> check)
    {
        None(check, "Numbers in non-calendar contexts do not make events",
            ["比分 3:2", "订单 2026-11-26-0012 已发货", "您的验证码是 153000，15:30 前有效", "会员将于11月30日到期",
             "我有3点建议", "倒计时 05:00", "见 report_2026-11-26.pdf", "每周四下午三点例会", "We sat down"]);
    }

    // Taken from notices as they read: words around a moment that change what it means.
    private static void Context(Action<string, bool> check)
    {
        All(check, "A time alone takes the date written before it on its line; the time something was moved from is not offered",
        [
            ("王五：今天3点的会改到4点", T(11, 22, 16), null), ("明天的会推迟到4点", T(11, 23, 16), null), ("周四的会改到3点", T(11, 26, 15), null),
            ("周会从周四改到周五下午三点", T(11, 27, 15), null), ("The review on Nov 26 moved to Nov 27 at 3pm", T(11, 27, 15), null),
            ("11月26日的评审，15:00 开始", T(11, 26, 15), null), ("会议定在3点", T(11, 22, 15), null), ("11月20日的纪要\n3点开会", T(11, 22, 15), null)
        ]);
        None(check, "A time alone after a past date is past", ["11月20日的纪要已发，3点开会", "昨天的会 3点开始"]);
        All(check, "Meeting notices as they are written",
        [
            ("时间：周四（11/26）14:00-15:30 地点：3楼大会议室", T(11, 26, 14), T(11, 26, 15, 30)),
            ("【会议提醒】项目周会\n时间：11月26日 15:00-16:00\n地点：5楼", T(11, 26, 15), T(11, 26, 16)),
            ("邀请: 周会 @ 2026年11月26日 周四 15:00 - 16:00 (UTC+08:00) 北京", T(11, 26, 15), T(11, 26, 16)),
            ("Invitation: Weekly sync @ Thu Nov 26, 2026 3pm - 4pm (GMT+8)", T(11, 26, 15), T(11, 26, 16)),
            ("Dear all, the review is rescheduled to Thursday, Nov 26 from 3:00 PM to 4:00 PM.", T(11, 26, 15), T(11, 26, 16)),
            ("Your package arrives Monday between 2pm and 6pm", T(11, 23, 14), T(11, 23, 18)),
            ("时间：2026年11月26日（星期四）下午 3:00-4:30", T(11, 26, 15), T(11, 26, 16, 30))
        ]);
        check("A 24-hour time after 今晚 is taken as written", One("Windows 更新将在今晚 23:00 重启", T(11, 22, 23)));
        None(check, "Timestamps, lengths and times beside a number not read as a date", ["QQ音乐：正在播放 晴天 (4:29)", "电量剩余 20%，预计还能使用 3:20",
            "日程：11.26 下午 3 点 产品评审", "PR #215 merged at 2026-11-22 14:00", "发布于 2026-11-22 13:05", "14:37 已签收", "15:00 12.01 发布"]);
    }

    private static void Repeats(Action<string, bool> check)
    {
        var both = NoticeMoments.Find("周四下午三点开会", "周四 15:00 在 5 楼", Sunday, China);
        check("The same moment in the title and the body is offered once, from the title", both is [{ InTitle: true }] && both[0].Start == T(11, 26, 15));
        var differs = NoticeMoments.Find("周四下午三点开会", "周四 15:00-16:00 在 5 楼", Sunday, China);
        check("A moment with an end differs from one without", differs.Count == 2);
        var many = Find("周一 9:00，周二 10:00，周三 11:00，周四 15:00，周五 16:00，周六 17:00");
        check("At most four moments, in the order written", many.Count == NoticeMoments.MaxCount && many.Select(m => m.Start).SequenceEqual([T(11, 23, 9), T(11, 24, 10), T(11, 25, 11), T(11, 26, 15)]));
        var place = Find("王敏：评审改到 11月26日 下午3点，地点 5 楼");
        check("Where it stands in the body, as written", place is [var p] && !p.InTitle && p.Text == "11月26日 下午3点" && "王敏：评审改到 11月26日 下午3点，地点 5 楼".Substring(p.Index, p.Length) == p.Text);
        var wide = Find("会议：１１月２６日　１５：００");
        check("Full-width digits are read and the span is in the text as written", wide is [var w] && w.Start == T(11, 26, 15) && w.Text == "１１月２６日　１５：００");
        check("Nothing in nothing", NoticeMoments.Find(null, null, Sunday, China).Count == 0 && Find("").Count == 0 && Find("好的，收到").Count == 0);
    }

    private static void Long(Action<string, bool> check)
    {
        string noise = string.Concat(Enumerable.Repeat("1:1 3点 11/26 周 2026- 下午 Nov 3 ", 200));
        string body = noise[..(VerificationCode.MaxBody - 20)] + " 周五 16:00";
        NoticeMoments.Find(new string('9', 600), body, Sunday, China);
        var clock = Stopwatch.StartNew();
        IReadOnlyList<NoticeMoment> found = [];
        for (int i = 0; i < 20; i++) found = NoticeMoments.Find(new string('9', 600), body, Sunday, China);
        clock.Stop();
        Console.WriteLine($"  20 reads of a full notice: {clock.ElapsedMilliseconds} ms");
        check("A notice of the longest text is read quickly", clock.ElapsedMilliseconds < 2000 && found.Count >= 1 && found[^1].Start == T(11, 27, 16));
        check("Text past what a notice holds is not read", Find(new string('x', VerificationCode.MaxBody) + " 周四 15:00").Count == 0);
    }
}
