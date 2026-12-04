using BrimDeck.Core;

internal static class PanelHeaderTests
{
    internal static void Run(Action<string, bool> check)
    {
        var first = PanelHeader.ForPanel(200);
        var music = PanelHeader.Music(MusicMetrics.At(1));
        var shared = music.WithControlsOf(first);
        check("Changing pages keeps toolbar controls in place while preserving the music body's bounds",
            shared.Height == first.Height && shared.SwitchTop == first.SwitchTop && shared.Side == first.Side
            && shared.SettingsHeight == first.SettingsHeight && shared.Row == music.Row && shared.ContentSide == music.ContentSide);
        check("An invalid toolbar measurement has no height", PanelHeader.For(double.NaN, double.PositiveInfinity).Height == 0);
    }
}
