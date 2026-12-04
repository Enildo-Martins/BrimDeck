using System.Diagnostics;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

// User-visible text, Unicode control characters and protocol clipping.
internal static class NoticeTextTests
{
    internal static void Run(Action<string, bool> check)
    {
        string language = Loc.Language;
        Loc.Use(Loc.Chinese);
        try
        {
            check("Mixed text follows the direction of its first letter",
                NoticeText.RightToLeft("123 - مرحبا") && !NoticeText.RightToLeft("Hello مرحبا") && !NoticeText.RightToLeft("12345 !?"));
            Cleaning(check);
            CombiningMarks(check);
            ClipCleans(check);
        }
        finally { Loc.Use(language); }
    }

    private static void Cleaning(Action<string, bool> check)
    {
        check("The zero-width non-joiner, LRM, RLM and ALM stay", NoticeText.Clean("می\u200Cخواهم") == "می\u200Cخواهم"
            && NoticeText.Clean("a\u200Eb\u200Fc\u061Cd") == "a\u200Eb\u200Fc\u061Cd");
        check("Bidi embeddings, overrides and isolates go", NoticeText.Clean("a\u202Ab\u202Bc\u202Cd\u202De\u202Ef\u2066g\u2067h\u2068i\u2069j") == "abcdefghij");
        const string England = "\U0001F3F4\U000E0067\U000E0062\U000E0065\U000E006E\U000E0067\U000E007F";
        check("A subdivision flag keeps its tags; stray tags go", NoticeText.Clean(England) == England && NoticeText.Clean("x" + England + "\U000E0041y") == "x" + England + "y"
            && NoticeText.Clean("tag\U000E0041\U000E007F") == "tag" && NoticeProtocol.Clip(England, 100) == England);
        check("S3: Hangul fillers go, and a name of nothing but one falls back", NoticeText.Clean("a\u3164b\uFFA0c\u115Fd\u1160e") == "abcde"
            && NoticeIntake.FromPipe(new NoticeMessage { AppName = "\u3164" }).AppName == "brim-notify");
        string zalgo = "e" + new string('\u0301', 12) + "x";
        check("A letter keeps at most four combining marks", NoticeText.Clean(zalgo) == "e" + new string('\u0301', NoticeProtocol.MaxMarks) + "x"
            && NoticeProtocol.Clip(zalgo, 100) == NoticeText.Clean(zalgo));
        check("Ordinary marks, a keycap and emoji variation stay", NoticeText.Clean("Tiếng Việt ở đây") == "Tiếng Việt ở đây" && NoticeText.Clean("1\uFE0F\u20E3 ❤\uFE0F") == "1\uFE0F\u20E3 ❤\uFE0F"
            && NoticeText.Clean("नमस्ते") == "नमस्ते");
        check("A single line turns line breaks, tabs and other controls into spaces", NoticeText.Clean("a\nb\r\nc\td\u0085e\u000Bf", singleLine: true) == "a b c d e f"
            && NoticeText.Clean("a\nb") == "a\nb" && NoticeProtocol.Clip("a\nb", 10) == "a\nb");
        var titled = NoticeIntake.FromPipe(new NoticeMessage { Title = "Outlook\n已付款", AppName = "pay\nme" });
        check("Titles and names given over the wire stay on one line", NoticeHub.Words(titled).Title == "Outlook 已付款" && titled.AppName == "pay me");
        var run = new NoticeInput { Origin = NoticeOrigin.Cli, AppKey = "cli:x", AppName = "x", InstanceKey = "r", ExitCode = 0, Command = "ma\u200Bke\u202E\nall" };
        check("The run command is cleaned before it words the title", NoticeHub.Words(run).Title == "make all 已完成");
        var actions = NoticeIntake.FromAgent(new NoticeMessage { Origin = "dbus", AppName = "app", NativeId = "1", Actions = [new() { Key = "ok", Label = "O\u202Ek\nyes" }, new() { Key = "go", Label = "\u200B" }] }, "Ubuntu", agentIsServer: true);
        check("C-L11: WSL action labels are cleaned, and a label of nothing shows its key", actions.Actions.Select(a => a.Label).SequenceEqual(["Ok yes", "go"]));
    }

    private static void CombiningMarks(Action<string, bool> check)
    {
        const string Four = "́́́́";
        string stacked = "a" + string.Concat(Enumerable.Repeat(Four + "​", 5));
        check("Removed characters between combining marks do not start the count again", NoticeText.Clean(stacked) == "a" + Four
            && NoticeProtocol.Clip(stacked, 100) == "a" + Four && NoticeText.Clean("a" + Four + "ㅤ" + Four + "b" + Four) == "a" + Four + "b" + Four);
        check("Marks after a kept letter count again", NoticeText.Clean("é" + Four + "x́") == "é" + Four + "x́");

        const string Flag = "\U0001F3F4";
        string Tags(int count) => string.Concat(Enumerable.Repeat("\U000E0061", count));
        const string Scotland = "\U0001F3F4\U000E0067\U000E0062\U000E0073\U000E0063\U000E0074\U000E007F";
        check("A subdivision flag keeps its tags", NoticeText.Clean(Scotland) == Scotland);
        check("A flag keeps at most MaxFlagTags tags", NoticeText.Clean(Flag + Tags(20) + "z") == Flag + Tags(NoticeProtocol.MaxFlagTags) + "z");
        var watch = Stopwatch.StartNew();
        var many = NoticeText.Clean(Flag + Tags(1990));
        check("A long run of tags is read in one pass", many == Flag + Tags(NoticeProtocol.MaxFlagTags) && watch.ElapsedMilliseconds < 500);
    }

    private const string Coder = "\U0001F469\u200D\U0001F4BB";
    private const string Grin = "\U0001F600";

    private static void ClipCleans(Action<string, bool> check)
    {
        // The right-to-left mark stays (core2 C-L11: right-to-left text needs it); overrides and isolates go.
        check("followup: Clip drops zero-width, bidi, BOM and tag characters",
            NoticeProtocol.Clip("a\u200Bb\u2066c\u2069\uFEFFd\u202Ee\u200Ff\U000E0041g", 100) == "abcde\u200Ffg");
        check("followup: Clip turns line and paragraph separators into line breaks", NoticeProtocol.Clip("x\u2028y\u2029z", 100) == "x\ny\nz");
        check("followup: Clip keeps an emoji sequence's joiner, and still its line breaks, tabs and control rules",
            NoticeProtocol.Clip(Coder, 100) == Coder && NoticeProtocol.Clip("a\u0007b\r\nc\td", 100) == "a b\nc\td");
        check("followup: Clip counts the limit after cleaning and never splits a pair", NoticeProtocol.Clip("\u200B\u200Babc", 2) == "ab"
            && NoticeProtocol.Clip("a\U000E0041" + Grin, 2) == "a" && NoticeProtocol.Clip("a" + Grin, 3) == "a" + Grin);
        string mixed = "t\u200Bi\u2066t\u2069l\u2028e " + Coder;
        check("followup: Clip and NoticeText.Clean agree on what they drop", NoticeProtocol.Clip(mixed, 1000) == NoticeText.Clean(mixed)
            && NoticeText.Clean("x\u2029y", singleLine: true) == "x y");
        var message = new NoticeMessage { Title = "Bu\u200Bild\u202E", Body = "line\u2028next", AppName = "m\uFEFFake" };
        check("Validation cleans the texts a sender sent", NoticeProtocol.Validate(message) is null && message.Title == "Build"
            && message.Body == "line\nnext" && message.AppName == "make");
    }
}
