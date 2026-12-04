using BrimDeck.Core;

internal static class ExpandSnapTests
{
    public static void Run(Action<string, bool> check)
    {
        // The real 175% layout jittered when opening off center. WPF rounds the island's
        // margin, width and centered child independently on the way to the new position.
        const double scale = 1.75, fromWidth = 238.4, page = 777.7;
        double from = 500 - fromWidth / 2, to = 500 - 41.2 - page / 2;
        double? previous = null;
        int direction = 0, reversals = 0;
        for (int frame = 0; frame <= 60; frame++)
        {
            double progress = Curves.Bounce(frame / 60d);
            double left = SurfaceSnap.Left(from, to, fromWidth, page, progress, scale, page);
            double width = SurfaceSnap.Width(fromWidth, page, progress, scale, page);
            double position = Math.Round(left * scale) + Math.Round((Math.Round(width * scale) - Math.Round(page * scale)) / 2);
            if (previous is double last && position != last)
            {
                int next = Math.Sign(position - last);
                if (direction != 0 && next != direction) reversals++;
                direction = next;
            }
            previous = position;
        }
        check("An off-center opening on a fractional display does not shake the page back and forth", reversals <= 1);
        // A change in lyric width used to leave the collapsed row half a pixel off center.
        const double oldPixels = 303, newPixels = 312, rowPixels = newPixels - 58;
        bool centered = true;
        for (int frame = 5; frame <= 18; frame++)
        {
            double progress = Curves.Bezier(.45, 0, .25, 1, frame / 18d);
            double width = SurfaceSnap.Width(oldPixels / scale, newPixels / scale, progress, scale, rowPixels / scale);
            double pixels = Math.Round(width * scale);
            centered &= Math.Round((pixels - rowPixels) / 2) * 2 + rowPixels == pixels;
        }
        check("A lyric line stays centered while the capsule resizes", centered);
        check("Unusable scale leaves the starting geometry intact",
            SurfaceSnap.Width(100, 200, .5, 0, 200) == 100 && SurfaceSnap.Left(10, 20, 100, 200, .5, double.NaN, 200) == 10);
    }
}
