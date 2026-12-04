using BrimDeck.Core;

// What the GPU block says to a screen reader (MonitorSpeech.GpuBlock, which BlockGauge.Spoken returns): a usage while the adapter has
// a reading, and what the tooltip says, never a usage of zero, while it has none.
internal static class MonitorSpeechTests
{
    internal static void Run(Action<string, bool> check)
    {
        var usage = MonitorSpeech.GpuBlock(.12, .18, "unavailable", "switch");
        check("GPU accessibility reports both usage and memory", usage.Contains("12%") && usage.Contains("18%"));
        check("GPU accessibility distinguishes zero usage from a missing reading",
            MonitorSpeech.GpuBlock(0, null, "unavailable", "switch").Contains("0%"));
        var missing = MonitorSpeech.GpuBlock(null, .5, "counter unavailable", "switch");
        check("A missing GPU reading announces the reason without stale percentages",
            missing.Contains("counter unavailable") && !missing.Contains('%'));
    }
}
