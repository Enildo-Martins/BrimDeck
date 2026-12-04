using BrimDeck.Core;

internal static class MusicTitleMarqueeTests
{
    public static void Run(Action<string, bool> check)
    {
        const double room = 258, scale = 1.5;
        check("Only visible overflow starts the music title scrolling",
            MusicTitleFit.Overflow(room + 1e-4, room, scale) == 0 && MusicTitleFit.Overflow(room + 1 / scale, room, scale) > 0);
        check("Missing title measurements never start a scroll", MusicTitleFit.Overflow(double.NaN, room, scale) == 0);

        double equalizer = MusicTitleFit.EqualizerWidth(MusicMetrics.At(1).Equalizer, 20);
        double inset = MusicTitleFit.CenteredInset(equalizer);
        check("The title is centered beside the equalizer even when it has no available width",
            inset * 2 + MusicTitleFit.CenteredRoom(320, equalizer) == 320 && MusicTitleFit.CenteredRoom(40, 117) == 0);
        check("A screen reader receives the full title and artist", MusicTitleFit.ReadAs("夜曲", " · IGN China").EndsWith("夜曲 · IGN China"));
    }
}
