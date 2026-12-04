using BrimDeck.Core;

internal static class ThemeMotionTests
{
    internal static void Run(Action<string, bool> check)
    {
        static PanelPalette Palette(string id) => PanelThemes.Resolve(PanelThemes.BuiltIn(id)!);
        static PanelPalette Custom(string json) => PanelThemes.Build("custom", PanelThemes.Parse(json));
        // A theme of its own that turns the mark on (no built-in theme does): what the tests below inherit from. The night look is
        // laid over the day look, so a night look's motion inherits field by field from the day's as a theme does from its base.
        const string Day = "\"motion\": { \"hover\": \"underline\", \"hoverStrength\": 0.24, \"pace\": 0.75, \"color\": \"accent\", \"secondary\": \"#8B949E\" }";
        var own = Custom("{ " + Day + " }").Motion;
        static string WithNight(string motion) => "{ \"id\": \"t\", " + Day + ", \"night\": { \"motion\": " + motion + " } }";
        static ThemeMotion Night(string motion) => PanelThemes.Build("t", PanelThemes.Parse(WithNight(motion)), night: true).Motion;

        // ----- Built-in themes -----
        check("No built-in theme draws a hover mark, in any look: the mark is off unless a theme turns it on",
            PanelThemes.BuiltIns.All(theme => Enum.GetValues<DaylightLook>().All(look => PanelThemes.Resolve(theme, look).Motion == ThemeMotion.Default))
            && !ThemeMotion.Default.AnyInteraction);
        check("A theme that turns the mark on gets what it wrote", own is { Hover: HoverFx.Underline, HoverStrength: .24, Pace: .75, Color: "accent", Secondary: "#8B949E", AnyInteraction: true });
        // ----- The section: inheritance, limits, bad input -----
        check("A theme without a motion section has the default, whatever its colors", Custom("""{ "base": "dark", "colors": { "accent": "#FF0000" } }""").Motion == ThemeMotion.Default);
        var child = Night("""{ "hover": "reveal" }""");
        check("A field a look leaves out comes from the look beneath it", child is { Hover: HoverFx.Reveal, Pace: .75, Secondary: "#8B949E" } && child.HoverStrength == own.HoverStrength
            && Custom("""{ "base": "github-dark", "motion": { "hover": "reveal" } }""").Motion is { Hover: HoverFx.Reveal } fromBase && fromBase.Pace == ThemeMotion.Default.Pace);
        check("A style of a later version (a name this one does not know) draws nothing rather than guessing", Custom("""{ "motion": { "hover": "brackets", "hoverStrength": 0.2 } }""").Motion.Hover == HoverFx.None);
        check("Unknown members of the section are ignored (later versions add press and focus)",
            Custom("""{ "motion": { "hover": "reveal", "press": "sink", "focus": "ring", "particles": "dust", "trail": 0.3 } }""").Motion.Hover == HoverFx.Reveal);
        check("A section that is null is no section", Night("null") == own && Custom("""{ "base": "github-dark", "motion": null }""").Motion == ThemeMotion.Default);
        var nightSource = PanelThemes.Parse("""{ "base": "github-dark", "night": { "motion": { "hover": "reveal", "hoverStrength": 0.2 } } }""");
        var nightCopy = PanelThemes.Parse(PanelThemes.FillTemplate("copy", Palette("github-dark"), "github-dark", nightSource));
        check("Copying a theme keeps the night look's motion", nightCopy.Night?.Motion is { Hover: "reveal", HoverStrength: .2 }
            && PanelThemes.Build("c", nightCopy, night: true).Motion.Hover == HoverFx.Reveal);
        // A custom theme's copy is based on dark, so its day motion must be written out, not inherited.
        var daySource = PanelThemes.Parse("""{ "id": "own", "motion": { "hover": "lift", "hoverStrength": 0.2, "pace": 1.3, "color": "#336699", "secondary": "rim" } }""");
        var dayStart = PanelThemes.Build("own", daySource);
        var copyFolder = Directory.CreateTempSubdirectory("brimdeck-motion-copy").FullName;
        try
        {
            var ownInfo = new PanelThemeInfo("own", PanelThemeKind.Custom, daySource, Path.Combine(copyFolder, "own.json"), null);
            var draft = new PanelThemeDraft("own"); draft.SetColor(daySource, "accent", ThemeColor.Parse("#FF8800"));
            var saved = PanelThemes.Parse(File.ReadAllText(PanelThemes.SaveDraftAsNew(copyFolder, ownInfo, draft)));
            check("Saving a custom theme's draft as a new theme keeps the day look's motion", PanelThemes.Build("saved", saved).Motion == dayStart.Motion);
        }
        finally { Directory.Delete(copyFolder, true); }
        string Problem(string json)
        {
            var folder = Directory.CreateTempSubdirectory("brimdeck-motion").FullName;
            try { File.WriteAllText(Path.Combine(folder, "t.json"), json); return PanelThemes.LoadFolder(folder).Single().Error ?? ""; }
            finally { Directory.Delete(folder, true); }
        }
        // A bad motion value is a warning on the settings page, never a file error: that field falls back (to the base's, or to the
        // day look's for the night look), and everything else in the file, the other look's motion included, is used.
        static IReadOnlyList<string> Warnings(string json) => PanelThemes.Warnings(PanelThemes.Parse(json));
        check("An unknown motion.hover name is a warning, not a file error, in the day and the night look",
            Problem("""{ "id": "t", "motion": { "hover": "confetti" } }""") == "" && Warnings("""{ "id": "t", "motion": { "hover": "confetti" } }""").Single().Contains("confetti")
            && Problem("""{ "id": "t", "night": { "motion": { "hover": "2" } } }""") == "" && Warnings("""{ "id": "t", "night": { "motion": { "hover": "2" } } }""").Single().Contains('2'));
        check("A motion section that is not an object is a warning and no section",
            Night("\"fast\"") == own && Warnings("""{ "motion": [1] }""").Count == 1 && Problem("""{ "id": "t", "motion": 3 }""") == "");
        const string NightWrong = """{ "id": "t", "motion": { "hover": "lift", "hoverStrength": 0.2 }, "night": { "motion": { "hover": "confetti", "hoverStrength": "strong", "pace": 1.4 } } }""";
        var nightWrong = PanelThemes.Parse(NightWrong);
        check("Only the night look's motion wrong: the day look's motion loads, and the night keeps the day's for the bad fields",
            Problem(NightWrong) == "" && PanelThemes.Build("t", nightWrong).Motion is { Hover: HoverFx.Lift, HoverStrength: .2, Pace: 1 }
            && PanelThemes.Build("t", nightWrong, night: true).Motion is { Hover: HoverFx.Lift, HoverStrength: .2, Pace: 1.4 }
            && PanelThemes.Warnings(nightWrong).Count == 2);

        // ----- Colors -----
        var dark = Palette("dark");
        check("A color key resolves to the palette's color; an unknown name falls back to the accent; a hex color is used",
            ThemeMotion.ResolveColor(dark, "accent") == ThemeMotion.ResolveColor(dark, "ACCENT") && ThemeMotion.ResolveColor(dark, "no-such-key") == ThemeMotion.ResolveColor(dark, "accent")
            && ThemeMotion.ResolveColor(dark, "#FFFFFF").R == 255);
        check("A dim color is moved just far enough to read on the surface", ThemeMotion.ResolveColor(dark, "#101010").MinimumContrast([dark.Surface]) >= PanelThemes.GraphicContrast);

        // ----- When anything may draw -----
        var reveal = ThemeMotion.Default with { Hover = HoverFx.Reveal };
        check("The mark draws only when animations are allowed and the theme has one",
            MotionGate.Interaction(true, reveal) && !MotionGate.Interaction(false, reveal) && !MotionGate.Interaction(true, ThemeMotion.Default)
            && !MotionGate.Interaction(true, reveal with { HoverStrength = 0 }));
    }
}
