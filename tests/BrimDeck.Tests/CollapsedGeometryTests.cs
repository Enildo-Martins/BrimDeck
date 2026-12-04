using BrimDeck.Core;

internal static class CollapsedGeometryTests
{
    internal static void Run(string root, Action<string, bool> check)
    {
        static bool Near(double a, double b) => Math.Abs(a - b) < 1e-9;
        var monitor = new DipRect(0, 0, 1920, 1080);
        var work = new DipRect(0, 0, 1920, 1032);
        var defaults = new DeckSettings();

        var notch = CollapsedGeometry.Resolve(defaults, CompactStyle.Notch, monitor, work);
        var capsule = CollapsedGeometry.Resolve(defaults, CompactStyle.Capsule, monitor, work);
        var line = CollapsedGeometry.Resolve(defaults, CompactStyle.Line, monitor, work);
        var moved = new DeckSettings { NotchOffsetX = 3000, CapsuleOffsetX = -3000, LineOffsetX = 100, NotchWidth = 300 };
        var movedNotch = CollapsedGeometry.Resolve(moved, CompactStyle.Notch, monitor, work);
        var movedCapsule = CollapsedGeometry.Resolve(moved, CompactStyle.Capsule, monitor, work);
        var movedLine = CollapsedGeometry.Resolve(moved, CompactStyle.Line, monitor, work);
        check("Offsets stop at the monitor edge and the saved values stay as they were",
            Near(movedNotch.Surface.X, 1620) && Near(movedCapsule.Surface.X, 0) && Near(movedLine.Surface.X, 1032)
            && moved.NotchOffsetX == 3000 && moved.CapsuleOffsetX == -3000);
        check("The notch stays at the top of the monitor even over a top taskbar",
            CollapsedGeometry.Resolve(moved, CompactStyle.Notch, monitor, new DipRect(0, 48, 1920, 1032)).Surface.Y == 0);
        var leftBar = new DipRect(60, 40, 1860, 1040);
        var capsuleInWork = CollapsedGeometry.Resolve(new DeckSettings { CapsuleOffsetX = -3000 }, CompactStyle.Capsule, monitor, leftBar);
        var lineInWork = CollapsedGeometry.Resolve(defaults, CompactStyle.Line, monitor, leftBar);
        var capsuleOverTop = CollapsedGeometry.Resolve(new DeckSettings { CapsuleTop = -3000 }, CompactStyle.Capsule, monitor, leftBar);
        check("The line stays within the work area; the capsule may go over a side or a top taskbar up to the monitor's edges",
            Near(capsuleInWork.Surface.X, 0) && Near(capsuleInWork.Surface.Y, 45) && Near(capsuleOverTop.Surface.Y, 0)
            && Near(lineInWork.Surface.Y, 44) && Near(lineInWork.Surface.X, 60 + (1860 - 56) / 2.0)
            && CollapsedGeometry.OffsetXRange(CompactStyle.Capsule, 196, monitor, leftBar) == (-(60 + (1860 - 196) / 2.0), 1920 - 196 - (60 + (1860 - 196) / 2.0))
            && CollapsedGeometry.CapsuleTopRange(32, monitor, leftBar) == (-40, 1080 - 40 - 32));

        var low = CollapsedGeometry.Resolve(new DeckSettings { CapsuleTop = 200, CapsuleHeight = 64 }, CompactStyle.Capsule, new DipRect(0, 0, 800, 240), new DipRect(0, 0, 800, 220));
        check("A capsule too low for the monitor stops at its bottom, over the taskbar", Near(low.Surface.Y, 240 - 64) && Near(low.Surface.Bottom, 240));
        var topBar = new DipRect(0, 48, 1920, 1032);
        var near = CollapsedGeometry.Resolve(new DeckSettings { CapsuleTop = 10 }, CompactStyle.Capsule, monitor, topBar);
        var lowered = CollapsedGeometry.Resolve(new DeckSettings { CapsuleTop = 40 }, CompactStyle.Capsule, monitor, work);
        var nearBottom = CollapsedGeometry.Resolve(new DeckSettings { CapsuleTop = 4000 }, CompactStyle.Capsule, monitor, work);
        check("The open panel hangs from the screen edge unless the capsule is lowered beyond the bridge",
            CollapsedGeometry.PanelTop(notch, work, 200) == 0 && CollapsedGeometry.PanelTop(line, work, 200) == 0 && CollapsedGeometry.PanelTop(capsule, work, 200) == 0
            && CollapsedGeometry.PanelTop(near, topBar, 200) == 48 && CollapsedGeometry.PanelTop(lowered, work, 200) == 34);
        var overTopBar = CollapsedGeometry.Resolve(new DeckSettings { CapsuleTop = -40 }, CompactStyle.Capsule, monitor, topBar);
        var highOverTopBar = CollapsedGeometry.Resolve(new DeckSettings { CapsuleTop = -45 }, CompactStyle.Capsule, monitor, topBar);
        check("A capsule over a top taskbar hangs its panel from the screen's top and bridges to it when near it",
            overTopBar.Surface.Y == 8 && CollapsedGeometry.Panel(overTopBar, topBar, 200) == new PanelPlacement(0, 0)
            && CollapsedHover.HasBridge(CompactStyle.Capsule, overTopBar.Surface, topBar.Y) && CollapsedHover.Zone(CompactStyle.Capsule, overTopBar.Surface, topBar.Y).Y == 0
            && highOverTopBar.Surface.Y == 3 && CollapsedHover.Zone(CompactStyle.Capsule, highOverTopBar.Surface, topBar.Y).Y == 0
            && !CollapsedHover.HasBridge(CompactStyle.Capsule, CollapsedGeometry.Resolve(new DeckSettings { CapsuleTop = -20 }, CompactStyle.Capsule, monitor, topBar).Surface, topBar.Y));
        var topBarNear = CollapsedGeometry.Resolve(new DeckSettings { CapsuleTop = 5 }, CompactStyle.Capsule, monitor, topBar);
        var topBarLowered = CollapsedGeometry.Resolve(new DeckSettings { CapsuleTop = 52 }, CompactStyle.Capsule, monitor, topBar);
        check("Top taskbar: a capsule at y 53 opens at the work-area top (48); one at y 100 floats 6 DIPs above it (94)",
            topBarNear.Surface.Y == 53 && CollapsedGeometry.PanelTop(topBarNear, topBar, 200) == 48
            && topBarLowered.Surface.Y == 100 && CollapsedGeometry.PanelTop(topBarLowered, topBar, 200) == 94);
        // The user's case: capsule 32 high at 384 on a 1392 DIP work area, a 220 DIP page: 226 tall from 378 to 604.
        var userWork = new DipRect(0, 0, 2560, 1392);
        var user = CollapsedGeometry.Resolve(new DeckSettings { CapsuleTop = 384 }, CompactStyle.Capsule, new DipRect(0, 0, 2560, 1440), userWork);
        check("A floating panel grows upward by 6: its bottom edge stays where the page alone would end below the capsule's top",
            CollapsedGeometry.Panel(user, userWork, 220, 1392) == new PanelPlacement(378, 6) && 378 + 6 + 220 == 604 && 604 == user.Surface.Y + 220
            && CollapsedGeometry.Panel(user, userWork, 200, 1392).Top == 378);
        // No taskbar at the bottom: the work area reaches the monitor's bottom, and the window keeps 12 DIPs below the panel.
        var fullHeight = new DipRect(0, 0, 1920, 1080);
        var bottomed = CollapsedGeometry.Resolve(new DeckSettings { CapsuleTop = 4000 }, CompactStyle.Capsule, monitor, fullHeight);
        check("A bottom limit moves the panel up instead of shortening it",
            CollapsedGeometry.PanelTop(bottomed, fullHeight, 400) == 674 && CollapsedGeometry.PanelTop(bottomed, fullHeight, 400, 1080 - 12) == 662
            && CollapsedGeometry.PanelTop(bottomed, fullHeight, 400, 1080 - 12) + 6 + 400 <= 1068 && CollapsedGeometry.PanelTop(nearBottom, work, 200, 1080 - 12) == 826
            && CollapsedGeometry.PanelTop(bottomed, fullHeight, 2000, 1068) == 0 && CollapsedGeometry.PanelTop(bottomed, fullHeight, 400, double.NaN) == 674);
        check("A floating panel too tall to fit below the work area's top with the extra space hangs from that top instead",
            CollapsedGeometry.Panel(bottomed, fullHeight, 1063, 1068) == new PanelPlacement(0, 0) && CollapsedGeometry.Panel(bottomed, fullHeight, 1055) == new PanelPlacement(19, 6)
            && CollapsedGeometry.Panel(bottomed, fullHeight, 1075) == new PanelPlacement(0, 0));
        // The window passes the work area's bottom as the limit (MainWindow.PanelBottom), with no room kept below it, so with no
        // taskbar at the bottom a capsule pulled all the way down is still covered; with a bottom taskbar the panel ends at it,
        // and a capsule pulled down over the taskbar stays below the panel.
        var bottomTaskbar = CollapsedGeometry.Resolve(new DeckSettings { CapsuleTop = 4000 }, CompactStyle.Capsule, monitor, work);
        var aboveTaskbar = CollapsedGeometry.Resolve(new DeckSettings { CapsuleTop = 1000 }, CompactStyle.Capsule, monitor, work);
        check("Without a bottom taskbar a capsule pulled to the bottom is covered by its panel; with one the panel ends at the taskbar",
            CollapsedGeometry.Panel(bottomed, fullHeight, 220, fullHeight.Bottom) == new PanelPlacement(854, 6) && 854 + 6 + 220 == bottomed.Surface.Bottom
            && bottomed.Surface.Bottom == 1080
            && CollapsedGeometry.Panel(aboveTaskbar, work, 220, work.Bottom) == new PanelPlacement(806, 6) && 806 + 6 + 220 == aboveTaskbar.Surface.Bottom
            && aboveTaskbar.Surface.Bottom == 1032
            && CollapsedGeometry.Panel(bottomTaskbar, work, 220, work.Bottom) == new PanelPlacement(806, 6) && bottomTaskbar.Surface.Y == 1048);
        var narrowTall = CollapsedGeometry.Resolve(new DeckSettings { NotchWidth = 180, NotchHeight = 64 }, CompactStyle.Notch, monitor, work);
        check("Content width is never negative", Near(narrowTall.ContentWidth, 60)
            && CollapsedGeometry.Resolve(new DeckSettings { NotchWidth = 180, NotchHeight = 64 }, CompactStyle.Notch, new DipRect(0, 0, 100, 600), new DipRect(0, 0, 100, 560)).ContentWidth == 0);

        check("The notch spans the monitor and the capsule the work area at their largest widths",
            CollapsedGeometry.Resolve(new DeckSettings { NotchWidth = 1920 }, CompactStyle.Notch, monitor, work).Surface == new DipRect(0, 0, 1920, 32)
            && CollapsedGeometry.Resolve(new DeckSettings { CapsuleWidth = 8000 }, CompactStyle.Capsule, monitor, leftBar) is { Surface: var wide } && Near(wide.X, leftBar.X) && Near(wide.Width, leftBar.Width));

        bool degenerate = true;
        foreach (var style in Enum.GetValues<CompactStyle>())
        {
            try
            {
                foreach (var (m, w) in new[] { (new DipRect(0, 0, 0, 0), new DipRect(0, 0, 0, 0)), (new DipRect(0, 0, double.NaN, -5), new DipRect(double.NaN, 0, 10, 10)),
                    (new DipRect(0, 0, 100, 20), new DipRect(500, 500, 10, 10)) })
                {
                    var shape = CollapsedGeometry.Resolve(defaults, style, m, w);
                    var r = shape.Surface;
                    double[] values = [r.X, r.Y, r.Width, r.Height, shape.Scale, shape.Inset, shape.ContentWidth];
                    degenerate &= values.All(double.IsFinite) && values.All(v => v >= 0);
                }
            }
            catch (Exception) { degenerate = false; }
        }
        check("Empty or invalid monitors give an empty shape instead of an error", degenerate);

        var store = new SettingsStore(Path.Combine(root, "collapsed-legacy"), "1.0.4");
        Directory.CreateDirectory(store.DirectoryPath);
        File.WriteAllText(store.FilePath, """{"AppVersion":"1.0.4","Style":1,"Width":600}""");
        var old = store.Load();
        check("A settings file without the collapsed sizes loads the defaults",
            old.Style == CompactStyle.Capsule && old.NotchWidth == 238 && old.NotchHeight == 32 && old.NotchOffsetX == 0 && old.CapsuleWidth == 196
            && old.CapsuleHeight == 32 && old.CapsuleOffsetX == 0 && old.CapsuleTop == 5 && old.LineLength == 56 && old.LineThickness == 4
            && old.LineTop == 4 && old.LineOffsetX == 0);
        old.CapsuleWidth = 420; old.LineThickness = 5.5; old.NotchOffsetX = -120;
        store.Save(old);
        var again = store.Load();
        check("Collapsed sizes survive saving and loading", again.CapsuleWidth == 420 && again.LineThickness == 5.5 && again.NotchOffsetX == -120
            && File.ReadAllText(store.FilePath).Contains("\"CapsuleTop\": 5"));
    }
}