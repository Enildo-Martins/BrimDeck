using BrimDeck.Core;
using BrimDeck.Core.Notices;

internal static class NoticeGlyphTests
{
    internal static void Run(Action<string, bool> check)
    {
        check("Notice glyphs all have a screen reader name", NoticeGlyphs.All.All(glyph => NoticeGlyphs.Name(glyph) is { Length: > 0 } name && name != glyph.ToString() || glyph == NoticeGlyph.Linux));

        check("Unknown notice kinds have no glyph", NoticeGlyphs.Kind("frobnicate") is null && NoticeGlyphs.Kind("") is null && NoticeGlyphs.Kind(null) is null);
        check("A named kind wins over the category", NoticeGlyphs.Status(NoticeCategory.Message, "alarm") == NoticeGlyph.Alarm
            && NoticeGlyphs.Status(NoticeCategory.Error, "unknown-kind") == NoticeGlyph.Error);

        // Sources: only notices not from the Windows application itself get a source badge.
        check("Notice sources map to badges", NoticeGlyphs.Source(NoticeOrigin.Wsl, NoticeKeys.Wsl("Ubuntu", "notify-send")) == NoticeGlyph.Linux
            && NoticeGlyphs.Source(NoticeOrigin.Cli, NoticeKeys.Cli(null, "build")) == NoticeGlyph.Terminal
            && NoticeGlyphs.Source(NoticeOrigin.Windows, NoticeKeys.Windows("Microsoft.YourPhone_8wekyb3d8bbwe!App")) == NoticeGlyph.Phone
            && NoticeGlyphs.Source(NoticeOrigin.Windows, NoticeKeys.Windows("Chrome._crx_abcdefghijklmnop")) == NoticeGlyph.Browser
            && NoticeGlyphs.Source(NoticeOrigin.Windows, NoticeKeys.Windows("Microsoft.WindowsTerminal_8wekyb3d8bbwe!App")) is null
            && NoticeGlyphs.Source(NoticeOrigin.Test, "test") is null);

        // Only a chat application's notices with the same title make one conversation on the notice page; mail and the rest stand alone.
        Notice Made(string key, string name, string title) => new() { AppKey = key, AppName = name, Origin = NoticeOrigin.Windows, Title = title };
        bool Together(Notice a, Notice b) => NoticeConversations.Key(a) == NoticeConversations.Key(b);
        string qq = NoticeKeys.Windows("QQ"), wechat = WeChatRows.AppKey, outlook = NoticeKeys.Windows("Microsoft.Office.OUTLOOK.EXE.15");
        string mailAccount = NoticeKeys.Internal("mail:" + Guid.NewGuid().ToString("N"));
        check("A chat application's notices with the same title make one conversation",
            Together(Made(qq, "QQ", "小组"), Made(qq, "QQ", "小组")) && Together(Made(wechat, "微信", "小周"), Made(wechat, "微信", "小周"))
            && !Together(Made(qq, "QQ", "小组"), Made(qq, "QQ", "小周")) && !Together(Made(qq, "QQ", ""), Made(qq, "QQ", "")));
        check("Mail and other applications' notices with the same title stay apart",
            !Together(Made(outlook, "Outlook", "Luohuidong"), Made(outlook, "Outlook", "Luohuidong"))
            && !Together(Made(mailAccount, "someone@qq.com", "Luohuidong"), Made(mailAccount, "someone@qq.com", "Luohuidong"))
            && !Together(Made(NoticeKeys.Windows("Claude"), "Claude", "BrimDeck"), Made(NoticeKeys.Windows("Claude"), "Claude", "BrimDeck")));

        // Colors on every built-in theme and on a custom theme with a light gradient and weak state colors.
        var custom = PanelThemes.Build("glyph-test", PanelThemes.Parse("""
            {"base":"light","colors":{"surface":"#F4F1EA","danger":"#FFB3B3","accent":"#C8E6FF","fill":"#0F000000"},
             "apps":{"warning":"#FFE680"},"effects":{"surfaceGradient":["#FFFFFF","#E9F2FF"]}}
            """));
        var palettes = PanelThemes.BuiltIns.Select(PanelThemes.Resolve).Append(custom).ToList();
        var weak = new List<string>();
        foreach (var palette in palettes)
        {
            var colors = NoticeGlyphColors.FromPalette(palette);
            foreach (var tone in Enum.GetValues<NoticeGlyphTone>())
            {
                var color = colors.Tone(tone);
                if (!color.IsOpaque || color.MinimumContrast(colors.Backdrops) < NoticeGlyphColors.Minimum - .01) weak.Add(palette.Id + ":" + tone);
                // A badge's mark is drawn in the surface color on the state color.
                if (ThemeColor.Contrast(colors.BadgeInk, color) < NoticeGlyphColors.Minimum - .01) weak.Add(palette.Id + ":ink-" + tone);
            }
            foreach (var preset in AppPresets.Palette.Append("#FFFFFF").Append("#000000").Append("#FFE000"))
                if (colors.OnPlate(ThemeColor.Parse(preset)).MinimumContrast(colors.Backdrops) < NoticeGlyphColors.Minimum - .01) weak.Add(palette.Id + ":app" + preset);
        }
        check("Notice glyph colors keep 3:1 on every theme's surface and plate (" + string.Join(", ", weak.Take(6)) + ")", weak.Count == 0);

        // High contrast: system colors only, and a scheme whose highlight does not stand out falls back to the text color.
        (string Window, string Text, string Control, string Highlight, string HighlightText)[] schemes =
        [
            ("#000000", "#FFFFFF", "#000000", "#1AEBFF", "#000000"), ("#FFFFFF", "#000000", "#FFFFFF", "#37006E", "#FFFFFF"),
            ("#000000", "#FFFFFF", "#000000", "#101010", "#FFFFFF"),
        ];
        bool systemOnly = true, systemReads = true;
        foreach (var s in schemes)
        {
            var colors = NoticeGlyphColors.FromSystem(ThemeColor.Parse(s.Window), ThemeColor.Parse(s.Text), ThemeColor.Parse(s.Control), ThemeColor.Parse(s.Highlight), ThemeColor.Parse(s.HighlightText));
            var allowed = new[] { s.Window, s.Text, s.Control, s.Highlight, s.HighlightText }.Select(ThemeColor.Parse).ToHashSet();
            foreach (var tone in Enum.GetValues<NoticeGlyphTone>())
            {
                var color = colors.Tone(tone);
                systemOnly &= allowed.Contains(color) && allowed.Contains(colors.BadgeInk);
                systemReads &= color.MinimumContrast(colors.Backdrops) >= NoticeGlyphColors.Minimum && ThemeColor.Contrast(colors.BadgeInk, color) >= NoticeGlyphColors.Minimum;
            }
            systemOnly &= allowed.Contains(colors.OnPlate(ThemeColor.Parse("#FF8800"))) && colors.HighContrast;
        }
        check("High contrast notice glyphs use system colors only", systemOnly);
        check("High contrast notice glyphs keep 3:1, also when the highlight is too dark", systemReads);
    }
}
