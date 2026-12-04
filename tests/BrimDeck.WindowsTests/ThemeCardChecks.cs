using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck;
using BrimDeck.Core;

// The panel theme cards, built by the production CompactStylePreview.Theme from real built-in themes: beside the capsule a card shows
// a corner of the open panel, in the theme's own surface, text and accent colors. Nothing is shown on screen.
internal static class ThemeCardChecks
{
    private static IEnumerable<DependencyObject> Walk(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var inner in Walk(child)) yield return inner;
    }

    private static Color ColorOf(PanelPalette palette, string key) => ((SolidColorBrush)UI.Brush(palette[key].ToString())).Color;

    // The bars drawn on the open panel's corner: small rounded fills of one theme color each.
    private static List<Color> Bars(FrameworkElement card)
        => [.. Walk(card).OfType<Border>().Where(b => b is not IslandBorder && b.Height is > 0 and <= 8 && b.Background is SolidColorBrush)
            .Select(b => ((SolidColorBrush)b.Background).Color)];

    public static void Run(Action<string, bool> check)
    {
        var palette = PanelThemes.Resolve(PanelThemes.BuiltIn("github-light")!);
        var card = CompactStylePreview.Theme(palette);
        var bars = Bars(card);
        check("The theme preview shows the panel's text and accent colors",
            new[] { "textPrimary", "textSecondary", "accent" }.All(key => bars.Contains(ColorOf(palette, key))));
        // The capsule can have the right color even when the panel behind it does not.
        var corners = Walk(card).OfType<IslandBorder>().Where(b => b.Child is Grid g && g.Children.OfType<Border>().Any());
        check("The open panel in the preview has its theme's surface color",
            corners.SingleOrDefault()?.Background is SolidColorBrush surface && surface.Color == ColorOf(palette, "surface"));
        // Themes that differ show different corners, which is what tells apart capsules that look alike.
        var dark = PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!);
        var dracula = PanelThemes.Resolve(PanelThemes.BuiltIn("dracula")!);
        check("two themes' cards differ in the corner's accent", !Bars(CompactStylePreview.Theme(dark)).SequenceEqual(Bars(CompactStylePreview.Theme(dracula))));
    }
}
