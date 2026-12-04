using BrimDeck.Core;

internal static class PointerMotionTests
{
    public static void Run(Action<string, bool> check)
    {
        check("A touch press shows feedback without leaving a mouse hover",
            !PressFeedback.Hovers(true, true) && PressFeedback.FillShown(0, true) == 1 && PressFeedback.Hovers(true, false));
        check("Application and Windows animation settings are respected, including high contrast",
            MotionConditions.Allowed(true, true, false) && !MotionConditions.Allowed(false, true, false)
            && !MotionConditions.Allowed(true, false, false) && !MotionConditions.Allowed(true, true, true));
        check("Text scrolling follows application and system animation settings",
            MotionConditions.Scrolls(true, true) && !MotionConditions.Scrolls(false, true) && !MotionConditions.Scrolls(true, false));
        const long now = 1_000_000;
        check("Only a recent click on the same button animates a changed glyph",
            GlyphGrowth.Grows(now - 1, now) && !GlyphGrowth.Grows(null, now) && !GlyphGrowth.Grows(now + 5, now));
        check("A missing width cannot start a stretch", StretchGlide.From(double.NaN, 40) is null);
    }
}
