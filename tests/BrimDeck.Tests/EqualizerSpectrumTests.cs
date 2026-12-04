using BrimDeck.Core;
using static EqualizerAudio;

// Exercise the displayed levels from stereo audio through the same capture entry points as the player.
internal static class EqualizerSpectrumTests
{
    public static void Run(Action<string, bool> check)
    {
        const int bars = 8;
        double[] Tone(double hz) => Play(new EqualizerSignal(Rate), t => Sine(t, hz, .5), 1, bars, EqualizerMode.Spectrum)[^1].Levels;
        var bass = Tone(90);
        var treble = Tone(7000);
        check("A bass tone and a treble tone light opposite sides of the spectrum",
            bass.Max() > 0 && treble.Max() > 0 && Array.IndexOf(bass, bass.Max()) < bars / 2
            && Array.IndexOf(treble, treble.Max()) >= bars / 2);

        var signal = new EqualizerSignal(Rate);
        var tone = Play(signal, t => Sine(t, 440, .5), 1, 5, EqualizerMode.Spectrum);
        var resized = new double[12];
        signal.Fill(resized, tone[^1].Time, EqualizerMode.Spectrum);
        check("Changing the number of bars during playback keeps the signal visible", resized.Max() > 0);

        var quiet = Play(signal, _ => 0, 1.5, resized.Length, EqualizerMode.Spectrum, tone[^1].Time);
        var afterSilence = new double[5];
        signal.Fill(afterSilence, quiet[^1].Time, EqualizerMode.Spectrum);
        check("Resizing in silence does not restore the last sound", afterSilence.All(level => level == 0));

        var stalled = new EqualizerSignal(Rate);
        var last = Play(stalled, t => Sine(t, 440, .5), 1, bars, EqualizerMode.Spectrum)[^1];
        stalled.Fill(last.Levels, last.Time + 1, EqualizerMode.Spectrum);
        check("A stalled capture stops showing its last spectrum", last.Levels.All(level => level == 0));
    }
}
