using BrimDeck.Core;

// What the collapsed music row costs while a song plays: the title rests after its laps, the bars draw only what moves a
// half pixel, and the audio is analysed 30 times a second.
internal static class MusicCostTests
{
    public static void Run(Action<string, bool> check)
    {
        var title = new MarqueeCycle(48, 24, 6, .05);
        double finished = MarqueeCycle.Laps * title.Period;
        check("The scrolling title stops at its starting position after the final lap",
            !title.Done(finished - .01) && title.Done(finished) && title.Shift(title.Played(finished)) == 0);

        // Analysed 30 times a second, a song still lifts the bars and silence lets them fall.
        const int rate = 44100;
        var signal = new EqualizerSignal(rate);
        var block = new float[441 * 2];
        double peak = 0, t = 0;
        for (int n = 0; n < 400; n++)
        {
            t = n / 100d;
            for (int i = 0; i < 441; i++)
            {
                double s = t + i / (double)rate, since = s % .5;
                float v = (float)(.3 * Math.Sin(2 * Math.PI * 220 * s) + .7 * Math.Exp(-since / .08) * Math.Sin(2 * Math.PI * 60 * since));
                block[i * 2] = block[i * 2 + 1] = v;
            }
            signal.Push(block, 2, t + .01);
            if (n % 3 == 0) { signal.Advance(t + .01); peak = Math.Max(peak, signal.Head); }
        }
        for (int n = 1; n <= 30; n++) signal.Advance(t + .01 + n / 30d);
        check("analysed 30 times a second, the bars still rise with the music and fall in silence", peak > .2 && signal.Head < .05);
    }
}
