using BrimDeck.Core;
using BrimDeck.Core.Notices;

internal static class NoticeGlowTests
{
    internal static void Run(Action<string, bool> check)
    {
        foreach (var theme in new[] { PanelThemes.Dark, PanelThemes.Light })
        {
            var palette = PanelThemes.Resolve(PanelThemes.BuiltIn(theme)!);
            var color = palette["accent"];
            var glow = color.WithAlpha(NoticeGlow.Center(color, palette));
            var backgrounds = palette.SurfaceStops.Select(stop => glow.Over(stop)).ToList();
            check($"Notice text stays readable over the {theme} theme's glow",
                palette["textSecondary"].MinimumContrast(backgrounds) >= PanelThemes.TextContrast - .001
                && palette["textTertiary"].MinimumContrast(backgrounds) >= PanelThemes.TextContrast - .001);
        }
    }
}
