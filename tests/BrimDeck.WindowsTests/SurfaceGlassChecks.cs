using System.Windows;
using System.Windows.Media;
using BrimDeck;
using BrimDeck.Core;

// Menus and tooltips are as see-through as the panel's surface (DeckSettings.SurfaceTransparency): the look's published popup and
// tooltip brushes carry the surface's opacity, and a new amount alone publishes them again. A look of its own publishes into a
// dictionary of the check's; nothing is shown.
internal static class SurfaceGlassChecks
{
    public static void Run(Action<string, bool> check)
    {
        var resources = new ResourceDictionary();
        var look = new PanelLook(resources);
        var settings = new DeckSettings { PanelTheme = PanelThemes.Dark, SurfaceTransparency = 40 };
        look.Use(settings);
        byte popup = look.ColorOf("popup").A, tooltip = look.ColorOf("tooltip").A;
        Color Published(string key) => ((SolidColorBrush)resources[key]).Color;
        check("surface glass: a see-through surface gives the menus' brush its opacity",
            Published("PanelPopup").A == (byte)Math.Round(popup * (1 - 40 / 100d)) && Published("PanelToolTip").A == (byte)Math.Round(tooltip * (1 - 40 / 100d)));
        check("surface glass: the menus keep the theme's color", Published("PanelPopup").R == look.ColorOf("popup").R && Published("PanelPopup").B == look.ColorOf("popup").B);
        check("surface glass: Glass gives a popup's code-built fill the same opacity", look.Glass("popup") == Hex(Published("PanelPopup")));

        settings.SurfaceTransparency = 70;
        look.Use(settings);
        check("surface glass: a new amount alone publishes the menus' brush again", Published("PanelPopup").A == (byte)Math.Round(popup * (1 - 70 / 100d)));

        settings.SurfaceTransparency = 0;
        look.Use(settings);
        check("surface glass: an opaque surface gives opaque menus and tooltips", Published("PanelPopup").A == popup && Published("PanelToolTip").A == tooltip
            && look.Glass("popup") == look.Hex("popup"));
    }

    private static string Hex(Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
}
