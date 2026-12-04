using BrimDeck.Core;

internal static class IdleCostTests
{
    public static void Run(Action<string, bool> check)
    {
        var title = new MarqueeCycle(100, 24, 6, .04);
        var rest = title.StretchAt(0);
        var glide = title.StretchAt(rest.End);
        check("Scrolling text rests without a running clock, then moves",
            !rest.Moving && glide.Moving && title.Shift(0) == 0 && title.Shift((glide.Start + glide.End) / 2) < 0);
        var carousel = new GlideCycle(40, Discrete: true);
        check("A carousel with animations disabled changes position without starting a clock",
            !carousel.StretchAt(0).Moving && !carousel.StretchAt(carousel.GlideEnd).Moving
            && carousel.Shift(0) == 0 && carousel.Shift(carousel.GlideEnd) == -carousel.Travel);

        // A timer can wake slightly ahead of the rendering clock. Let the visible move finish.
        check("A late frame finishes before the next rest",
            CycleTurn.Holds(MoveClock.Active, glide.End - .01, glide) && !CycleTurn.Holds(MoveClock.Filling, glide.End, glide));
        Readings(check);
    }

    private static void Readings(Action<string, bool> check)
    {
        // The figure kept for each whole percent is the one the format gives.
        check("Idle cost: every whole percent's figure is the formatted one", Enumerable.Range(0, 2001).Select(i => i / 2000d - .0001)
            .Append(double.NaN).Append(2).Append(-1).All(share => MonitorFormat.WholePercent(share).ToString(System.Globalization.CultureInfo.InvariantCulture) == MonitorFormat.Percent(share)));

        // Arranging into a kept list gives what the old arrangement gave, and allocates nothing.
        CompactMonitorItems[] order = [CompactMonitorItems.Download, CompactMonitorItems.Cpu, CompactMonitorItems.Columns, CompactMonitorItems.Upload, CompactMonitorItems.Memory, CompactMonitorItems.Gpu];
        var shown = CompactMonitorItems.Cpu | CompactMonitorItems.Memory | CompactMonitorItems.Download | CompactMonitorItems.Columns;
        double now = .3;
        Func<CompactMonitorItems, double> width = item => item == CompactMonitorItems.Columns ? 30 : 41, presence = item => item == CompactMonitorItems.Memory ? now : 1;
        var (old, oldTotal) = CompactMonitor.Arrange(order, shown, width, 6, presence);
        var kept = new List<(CompactMonitorItems Item, double X, double Width, double Presence)>();
        double total = CompactMonitor.Arrange(order, shown, width, 6, presence, kept);
        check("Idle cost: the kept arrangement is the old one", total == oldTotal && kept.SequenceEqual(old));
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) { total = CompactMonitor.Arrange(order, shown, width, 6, presence, kept); total += CompactMonitor.Width(shown, width, 6); }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        check($"Idle cost: arranging and measuring the readings allocates nothing ({allocated} B for 1000)", allocated == 0);

        // The busiest core sets the columns' level as Max did, a share that is not a number passed over.
        static MonitorSnapshot Cores(params double[] usage) => MonitorSnapshot.Empty(usage.Length, "") with
        {
            Cpu = new CpuSample([.. usage.Select((u, i) => new CoreSample(i, 0, CoreTier.Unknown, i + 1, u, Reading<double>.Unavailable(""), null))], Reading<double>.Unavailable(""))
        };
        check("Idle cost: the columns take the busiest core's level", ReadingLevels.Of(CompactMonitorItems.Columns, Cores(.1, .97, .3)) == ReadingLevels.OfShare(.97)
            && ReadingLevels.Of(CompactMonitorItems.Columns, Cores(double.NaN, .1)) == ReadingLevels.OfShare(.1)
            && ReadingLevels.Of(CompactMonitorItems.Columns, Cores(.2, double.NaN, .9)) == ReadingLevels.OfShare(.9));
        // The processor's share and its kinds of core, added up by index, are what Average and Max gave.
        var random = new Random(3);
        bool sameCpu = true;
        for (int n = 1; n < 40; n++)
        {
            var cores = Enumerable.Range(0, n).Select(i => new CoreSample(i, random.Next(3), CoreTier.Unknown, i + 1, random.NextDouble(), Reading<double>.Unavailable(""), null)).ToList();
            var cpu = new CpuSample(cores, Reading<double>.Unavailable(""));
            sameCpu &= cpu.Usage == cores.Average(core => core.Usage) && cpu.GroupCount == cores.Max(core => core.Group) + 1;
        }
        check("Idle cost: the processor's share and core kinds are as before", sameCpu && new CpuSample([], Reading<double>.Unavailable("")) is { Usage: 0, GroupCount: 0 });
    }
}
