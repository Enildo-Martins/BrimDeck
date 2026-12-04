using BrimDeck.Core;

// The collapsed row's spacing (CompactSpacing): one gap between the parts, spare width to the title, then those gaps, then both
// ends; the carousels' windows of whole items and how the rings and the readings share their room; and the narrowest surface,
// which holds what the row must show.
internal static class CompactSpacingTests
{
    internal static void Run(Action<string, bool> check)
    {
        Arrange(check);
        Windows(check);
        Share(check);
        Required(check);
    }

    private static bool Even(CompactSpacing.Placement place, double width, double dpi)
    {
        int n = place.Left.Length;
        bool whole = place.Left.Concat(place.Room).Append(place.Gap).All(v => Math.Abs(v * dpi - Math.Round(v * dpi)) < 1e-6);
        bool even = Enumerable.Range(0, Math.Max(0, n - 1)).All(i => Math.Abs(place.Left[i + 1] - place.Left[i] - place.Room[i] - place.Gap) < 1e-6);
        bool inside = n == 0 || place.Left[0] >= -1e-9 && place.Left[^1] + place.Room[^1] <= width + 1e-6;
        return whole && even && inside;
    }

    private static void Arrange(Action<string, bool> check)
    {
        // Cover, title, three rings (their own spacing inside), equalizer and clock.
        CompactSpacing.Part[] parts = [new(20), new(0), new(52), new(18), new(40)];
        var place = CompactSpacing.Arrange(parts, 1, 100, 18, 400, 8, 1, 1);
        check("Compact spacing: every gap between two parts is the same", Even(place, 400, 1));
        var tight = CompactSpacing.Arrange(parts, 1, 100, 18, 150, 8, 1, 1);
        check("Compact spacing: a row too short for its gaps narrows them alike and keeps the shortest title", Even(tight, 150, 1) && tight.Room[1] >= 18 && tight.Gap < 8);
        // A lyric that follows its line: the surface is as wide as the line's room, and the line gets all of it before the gaps widen.
        CompactSpacing.Part[] lyricRow = [new(20), new(0), new(18)];
        var line = CompactSpacing.Arrange(lyricRow, 1, 300, 18, 354, 8, 1, 1, 300);
        var fixedFirst = CompactSpacing.Arrange(lyricRow, 1, 300, 18, 354, 8, 1, 1);
        check("Compact spacing: a lyric given its line's room takes it before the gaps widen", line.Room[1] == 300 && line.Gap == 8 && Even(line, 354, 1)
            && fixedFirst.Room[1] == 284 && fixedFirst.Gap == 16);
    }

    private static void Windows(Action<string, bool> check)
    {
        double[] widths = [30, 40, 20, 50];
        check("Compact carousel: the window holds whole items from the first, and the strip moves to the item from which the rest fits",
            CompactSpacing.Window(widths, 8, 100) == (2, 78, 1, 86) && CompactSpacing.Window(widths, 8, 164) == (4, 164, 3, 0)
            && CompactSpacing.Window(widths, 8, 29) == (0, 0, 0, 0) && CompactSpacing.Window([], 8, 100) == (0, 0, 0, 0) && CompactSpacing.Window(widths, 8, double.NaN) == (0, 0, 0, 0));
    }

    private static void Share(Action<string, bool> check)
    {
        double[] rings = [12, 12, 12, 12], readings = [42, 50, 42, 45, 45, 70];
        var some = CompactSpacing.Share(rings, 8, readings, 6, 200);
        check("Compact share: short of room the rings do not take all theirs before the readings widen; both scroll the rest",
            some.First.Count == 3 && some.First.Travel > 0 && some.Second.Count == 3 && some.Second.Travel > 0 && some.First.Window + some.Second.Window <= 200);
        var all = CompactSpacing.Share(rings, 8, readings, 6, 72 + 324);
        check("Compact share: with room for everything nothing scrolls", all.First == (4, 72, 3, 0) && all.Second == (6, 324, 5, 0));
    }

    private static void Required(Action<string, bool> check)
    {
        // The content area the window measures from the shape (MainWindow.CompactContentWidth) holds what the content asked for, so an
        // auto-length column on a side edge does not glide by the difference.
        bool holds = true;
        foreach (double scale in new[] { 1, 1.5 })
            foreach (double height in new[] { 24d, 27, 28, 32, 45 })
            {
                var shape = CollapsedGeometry.Resolve(new DeckSettings { NotchHeight = height, NotchAutoWidth = true }, CompactStyle.Notch,
                    new DipRect(0, 0, 1152, 2048), new DipRect(0, 0, 1152, 2048), 1, 300, 0, scale, 60);
                holds &= Math.Min(shape.ContentWidth, shape.Surface.Width - 2 * (shape.Shoulder + shape.BottomRadius)) >= 300 - 1e-9;
            }
        check("Compact required: an auto-width notch's content area holds the content at every scale and height", holds);
    }
}
