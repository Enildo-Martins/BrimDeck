using System.Diagnostics;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

// Verification codes in notices (N5): what is recognised and what is not (Chinese and English), where the code stands, the mask,
// a text built to make the patterns slow, the setting and what the history keeps.
internal static class NoticeCodeTests
{
    public static void Run(string root, Action<string, bool> check)
    {
        string language = Loc.Language;
        Loc.Use(Loc.Chinese);
        try
        {
            Detect(check);
            Spans(check);
            Words(check);
            Adversarial(check);
            Setting(root, check);
        }
        finally { Loc.Use(language); }
    }

    private static void Detect(Action<string, bool> check)
    {
        (string? Title, string? Body, string? Expected)[] examples =
        [
            ("95588", "【工商银行】验证码：482910", "482910"),
            ("", "123456 is your Facebook code", "123456"),
            ("", "请验证您的新邮箱\n\n720394\n", "720394"),
            ("", "Your Lyft code: 503 918\n\n@ride.example.com #503918", "503918"),
            ("验证码 K7Q2-9XMP", "", "K7Q2-9XMP"),
            ("", "G-583920 is your Google verification code.", "583920"),
            ("", "Your access code is 5 0 2 9 1 8.", "502918"),
            ("", "認証コードは 592013 です。", "592013"),
            ("", "您的账号 ID：10293847 已完成实名认证。", null),
            ("", "Your verification code is 4821.50", null),
            ("", "Your verification code is 2027", null),
            ("", "Error code: 403921. Please try again later.", null),
            ("", "Verification code: QXTRPA\nSecurity code: JZKWRT", null),
            (null, null, null),
        ];
        foreach (var (title, body, expected) in examples)
            check($"Verification code to copy from {title} {body}", VerificationCode.Find(title, body)?.CopyText == expected);
    }

    private static void Spans(Action<string, bool> check)
    {
        string body = "您的验证码是：834921，请勿泄露";
        var hit = VerificationCode.Find("", body)!;
        check("The span is where the code stands in the body", !hit.InTitle && body.Substring(hit.Start, hit.Length) == "834921");
        check("Masking puts dots of the same length in its place", VerificationCode.Mask(body, hit.Start, hit.Length) == "您的验证码是：••••••，请勿泄露");
        var title = VerificationCode.Find("验证码 K7Q2-9XMP", "")!;
        check("A code in the title says so", title.InTitle && "验证码 K7Q2-9XMP".Substring(title.Start, title.Length) == "K7Q2-9XMP");
        string wide = "验证码：８３４９２１";
        var full = VerificationCode.Find("", wide)!;
        check("Full-width digits are masked where they were written", full.Code == "834921" && VerificationCode.Mask(wide, full.Start, full.Length) == "验证码：••••••");
        string zero = "验证码：83​4921";
        var hidden = VerificationCode.Find("", zero)!;
        check("A zero-width character inside a code is masked with it", VerificationCode.Mask(zero, hidden.Start, hidden.Length) == "验证码：•••••••");
        check("A span outside the text changes nothing", VerificationCode.Mask("abc", 2, 5) == "abc" && VerificationCode.Mask("abc", -1, 1) == "abc" && VerificationCode.Mask("abc", 1, 0) == "abc");
    }

    private static Notice Note(string title, string body) => new() { AppKey = "windows:Chat", AppName = "Chat", Title = title, Body = body };

    private static void Words(Action<string, bool> check)
    {
        var notice = Note("验证码 482913", "您的验证码是：482913，请勿泄露。");
        var on = NoticeCodes.Words(notice, true);
        check("With codes on, a code is hidden in the title and wherever else the body repeats it", on.Title == "验证码 ••••••" && on.Body == "您的验证码是：••••••，请勿泄露。" && on.Hit?.Code == "482913");
        var off = NoticeCodes.Words(notice, false);
        check("With codes off, the words are as they came", off.Title == notice.Title && off.Body == notice.Body && !off.HasCode);
        check("A screen reader hears that a code is hidden, never the dots or the digits",
            !on.SpokenBody.Contains('•') && !on.SpokenBody.Contains("482913") && on.SpokenBody.Contains("验证码已隐藏") && !on.SpokenTitle.Contains("482913"));
        var two = NoticeCodes.Words(Note("", "验证码 111111。备用验证码 222222"), true);
        check("A second code is hidden too", two.Body == "验证码 ••••••。备用验证码 ••••••");
        var plain = Note("你好", "今晚吃什么");
        check("Words without a code are returned as they are", NoticeCodes.Words(plain, true) is { HasCode: false } w && w.Title == "你好" && w.Body == "今晚吃什么");
        notice.Body = "没有了";
        check("A changed notice is read again", NoticeCodes.Words(notice, true) is { } changed && changed.Body == "没有了" && changed.Title == "验证码 ••••••");
        var live = Note("", "验证码 654321");
        var saved = NoticeCodes.ForHistory(live, true);
        check("The history keeps the words with the code hidden; the notice in memory keeps the code",
            saved.Body == "验证码 ••••••" && live.Body == "验证码 654321" && !ReferenceEquals(saved, live) && saved.Id == live.Id);
        check("With codes off, the history keeps the notice itself", ReferenceEquals(NoticeCodes.ForHistory(live, false), live) && ReferenceEquals(NoticeCodes.ForHistory(plain, true), plain));
        check("A notice read back from the history has no code left to copy", NoticeCodes.Words(saved, true) is { HasCode: false });

        var window = Note("银行", "您的验证码是：482913");
        check("The island line hides the code in the title and the summary",
            NoticeText.Presented(window, CodeMask.Dots).Summary == "您的验证码是：••••••"
            && NoticeText.Presented(window).Summary == "您的验证码是：482913"
            && NoticeText.Presented(Note("验证码 482913", ""), CodeMask.Dots).Title == "验证码 ••••••");
        check("The spoken line has no dots", !NoticeText.Presented(window, CodeMask.Spoken).Summary.Contains('•') && !NoticeText.Presented(window, CodeMask.Spoken).Summary.Contains("482913"));
    }

    private static void Adversarial(Action<string, bool> check)
    {
        string unit = "验证码 1 ";
        var texts = new List<(string Name, string Title, string Body)>
        {
            ("digits", "", new string('9', 1_000_000)),
            ("keyword and spaces", "", string.Concat(Enumerable.Repeat(unit, 400_000))),
            ("letters", "", "code " + new string('A', 1_000_000)),
            ("hyphens", "", string.Concat(Enumerable.Repeat("a-", 500_000))),
            ("groups", "验证码", string.Concat(Enumerable.Repeat("123 456 ", 500_000))),
            ("newlines", "", string.Concat(Enumerable.Repeat("1\n", 500_000))),
            ("full body of codes", "", string.Concat(Enumerable.Repeat("A1B2C3 ", 570)) + "verification code"),
            ("one long line", "otp", string.Concat(Enumerable.Repeat("1234 ", 800)) + "code: 123456"),
            ("long title", new string('验', 1_000_000), "")
        };
        var slow = new List<string>();
        foreach (var (name, title, body) in texts)
        {
            var clock = Stopwatch.StartNew();
            VerificationCode.Find(title, body);
            NoticeCodes.Words(title, body);
            clock.Stop();
            // Cut to 4000 characters before it is read, each takes a few milliseconds; the bound is far above that, so that a slow
            // machine does not fail it, and far below what a pattern that backtracks would take.
            if (clock.ElapsedMilliseconds > 2000) slow.Add(name + " " + clock.ElapsedMilliseconds + " ms");
        }
        check("Texts built to make the patterns slow are read within the bound" + (slow.Count > 0 ? ": " + string.Join(", ", slow) : ""), slow.Count == 0);
        string far = new string(' ', VerificationCode.MaxBody) + "验证码 834921";
        check("Words past what a notice may hold are not read", VerificationCode.Find("", far) is null);
    }

    private static void Setting(string root, Action<string, bool> check)
    {
        check("Recognising codes is on by default, hiding them off", new DeckSettings().NoticeCodeCopy && !new DeckSettings().NoticeCodes && !new DeckSettings().CodesHidden);
        check("Codes are hidden only while they are recognised too",
            new DeckSettings { NoticeCodes = true }.CodesHidden && !new DeckSettings { NoticeCodes = true, NoticeCodeCopy = false }.CodesHidden);
        var store = new SettingsStore(Path.Combine(root, "notice-code-settings"), "1.2.0");
        check("An older settings file reads with codes recognised and not hidden", store.Load() is { NoticeCodeCopy: true, NoticeCodes: false });
        var notice = new Notice { Title = "GitHub", Body = "你的验证码是 482913，10 分钟内有效。" };
        check("The code to copy is found while the words are shown as they are", NoticeCodes.Code(notice, true)?.CopyText == "482913" && NoticeCodes.Words(notice, false).Body == notice.Body);
        check("Recognising switched off offers no code", NoticeCodes.Code(notice, false) is null);
        store.Save(new DeckSettings { NoticeIsland = true, NoticeCodeCopy = false });
        check("Recognising switched off stays off", !store.Load().NoticeCodeCopy);
        store.Save(new DeckSettings { NoticeIsland = true, NoticeCodes = true });
        var back = store.Load();
        check("The setting survives saving and loading and copying", back.NoticeCodes && back.Copy().NoticeCodes && System.Text.Json.JsonDocument.Parse(File.ReadAllText(store.FilePath)).RootElement.GetProperty("NoticeCodes").GetBoolean());
        store.Save(new DeckSettings { NoticeIsland = true, NoticeCodes = false });
        check("Switched off again, it stays off", !store.Load().NoticeCodes);
    }
}
