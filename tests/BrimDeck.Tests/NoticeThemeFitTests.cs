using BrimDeck.Core;

internal static class NoticeThemeFitTests
{
    internal static void Run(Action<string, bool> check)
    {
        // A tertiary text that misses 4.5:1 on the fill is moved, just far enough (the page's buttons and strip sit on the fill).
        var faint = new PanelThemeFile { Colors = new() { ["surface"] = "#000000", ["fill"] = "#40FFFFFF", ["textTertiary"] = "#8A8A8A" } };
        var moved = PanelThemes.Build("faint", faint);
        var faintFill = moved["fill"].Over(moved.Surface);
        check("A tertiary text too faint for the fill is brought to 4.5:1 on it, and the change is listed",
            ThemeColor.Contrast(ThemeColor.Parse("#8A8A8A"), faintFill) < PanelThemes.TextContrast && moved.Adjustments.Any(a => a.Key == "textTertiary")
            && ThemeColor.Contrast(moved["textTertiary"].Over(faintFill), faintFill) >= PanelThemes.TextContrast - .005);

        // A custom theme that sets neither state color (it starts from the dark theme's) on a light surface still gets readable ones.
        var light = PanelThemes.Build("custom-light", new PanelThemeFile { Colors = new() { ["surface"] = "#FFFFFF", ["popup"] = "#FFFFFF", ["textPrimary"] = "#101010" } });
        check("A custom theme without the state colors gets readable ones on its own surface",
            light["success"].MinimumContrast(light.SurfaceStops) >= PanelThemes.TextContrast - .005 && light["caution"].MinimumContrast(light.SurfaceStops) >= PanelThemes.TextContrast - .005
            && light.Adjustments.Any(a => a.Key == "success") && light.Adjustments.Any(a => a.Key == "caution"));

        // High contrast sets both from the system's colors.
        var contrast = PanelThemes.HighContrast(ThemeColor.Parse("#000000"), ThemeColor.Parse("#FFFFFF"), ThemeColor.Parse("#3FF23F"), ThemeColor.Parse("#1AEBFF"), ThemeColor.Parse("#000000"));
        check("High contrast draws the page's states in the window text", contrast["success"] == ThemeColor.Parse("#FFFFFF") && contrast["caution"] == ThemeColor.Parse("#FFFFFF"));
    }
}
