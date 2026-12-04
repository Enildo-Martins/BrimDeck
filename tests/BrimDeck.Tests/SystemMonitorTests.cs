using BrimDeck.Core;

// The system monitor's pure logic. The SteadyRanking cases are ported from ftop's tests by Nongfsq
// (https://github.com/Nongfsq/ftop, MIT License; see src/BrimDeck/ThirdPartyNotices.txt).
static class SystemMonitorTests
{
    public static void Run(Action<string, bool> check)
    {
        Readings(check);
        Metrics(check);
        Folding(check);
        Ranking(check);
        Formatting(check);
        Layouts(check);
        Compact(check);
        Pages(check);
        Colors(check);
        Motion(check);
        Grips(check);
    }

    // A build that does not know a setting (another build of the same version) keeps it when it saves; an older version's
    // unknown settings are left to the migrations. Saving in two steps writes what Save writes.
    public static void Store(string root, Action<string, bool> check)
    {
        var folder = Path.Combine(root, "store-unknown");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "settings.json");
        File.WriteAllText(file, "{ \"AppVersion\": \"1.1.1\", \"PanelTheme\": \"dracula\", \"Width\": 600 }");
        var store = new SettingsStore(folder, "1.1.1");
        var settings = store.Load();
        store.Save(settings);
        var saved = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        check("Settings: a key this build does not know survives a save", saved["PanelTheme"]?.GetValue<string>() == "dracula" && saved["Width"]?.GetValue<double>() == 600);
        File.WriteAllText(file, "{ \"AppVersion\": \"1.0.0\", \"RetiredSetting\": true }");
        store = new SettingsStore(folder, "1.1.1");
        store.Save(store.Load());
        saved = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        check("Settings: an older version's unknown key is not carried forward", !saved.ContainsKey("RetiredSetting"));
        var text = store.Serialize(new DeckSettings { Width = 700 });
        store.Write(text);
        check("Settings: Serialize then Write saves the settings", File.ReadAllText(file) == text && new SettingsStore(folder, "1.1.1").Load().Width == 700);
    }

    private static void Readings(Action<string, bool> check)
    {
        var unavailable = Reading<double>.Unavailable("no sensor").Map(value => value * 2);
        check("An unavailable reading keeps its reason through conversion", !unavailable.HasValue && unavailable.Reason == "no sensor");
    }

    private static void Metrics(Action<string, bool> check)
    {
        check("Monitor processor usage from idle, kernel and user time", MonitorMetrics.Usage((0, 0, 0), (25, 50, 50)) is { } usage && Math.Abs(usage - .75) < 1e-9);
        check("Monitor processor usage skips an interval without time", MonitorMetrics.Usage((10, 10, 10), (10, 10, 10)) is null);
        check("Monitor processor usage skips counters that went back", MonitorMetrics.Usage((50, 100, 100), (10, 20, 20)) is null);
        check("Monitor rate per second", MonitorMetrics.Rate(1000, 3000, 2) == 1000);
        check("Monitor rate skips a counter reset", MonitorMetrics.Rate(3000, 1000, 1) is null && MonitorMetrics.Rate(1, 2, 0) is null);
        check("Monitor process CPU in percent of one core", MonitorMetrics.CpuPercent(0, 25_000_000, 1) == 250);
        var shares = new ProcessorShares();
        shares.Fill(new Dictionary<(int, int), double> { [(0, 0)] = 10, [(0, 1)] = 20, [(0, 2)] = 30 });
        var gapped = shares.Fill(new Dictionary<(int, int), double> { [(0, 0)] = 40, [(0, 2)] = 50 });
        check("Monitor processor left out of a reading keeps its last share", gapped.Count == 3 && gapped[(0, 0)] == 40 && gapped[(0, 1)] == 20 && gapped[(0, 2)] == 50);
        check("Monitor reading without processors stays empty", shares.Fill(new Dictionary<(int, int), double>()).Count == 0);
        check("Monitor memory without a total reads zero shares", new MemorySample(0, 0, 0, 0) is { UsedFraction: 0, CommitFraction: 0, FreeFraction: 0, Free: 0 });
        check("Monitor memory free is what is not in use, shown when chosen", new MemorySample(100, 70, 0, 0) is { Free: 30 } free
            && Math.Abs(free.FreeFraction - .3) < 1e-9 && Math.Abs(free.Shown(true) - .3) < 1e-9 && free.Shown(false) == .7);
        StorageRow Filled(double usedGb, DiskActivity? activity = null) =>
            new("C:", activity, [new StorageDrive(0, "", [new StorageVolume("C:", "", 100UL << 30, (ulong)((100 - usedGb) * (1UL << 30)))])], false);
        check("Monitor drive entry takes its level from the space in use, not the busy share", Filled(85).Level == MemoryLevel.Elevated
            && Filled(95).Level == MemoryLevel.Critical && Filled(10, new DiskActivity(.99, 0, 0)).Level == MemoryLevel.Normal
            && new StorageRow("C:", null, [], false).Level == MemoryLevel.Normal);
        check("Monitor drive entry shows the share in use or free", Math.Abs(Filled(30).ShownFraction(false) - .3) < 1e-9 && Math.Abs(Filled(30).ShownFraction(true) - .7) < 1e-9
            && new StorageRow("C:", null, [], false).ShownFraction(true) == 0);
        var core = new CoreSample(0, 0, CoreTier.Performance, 1, .5, 2000d, 4000);
        check("Monitor frequency fraction", core.FrequencyFraction == .5 && (core with { FrequencyMhz = Reading<double>.Unavailable("x") }).FrequencyFraction is null
            && (core with { MaxFrequencyMhz = 0 }).FrequencyFraction is null && (core with { FrequencyMhz = 9000d }).FrequencyFraction == 1);
        var cpu = new CpuSample([core, core with { Id = 1, Group = 1, Usage = .1 }, core with { Id = 2, Group = 1, Usage = .3 }], 3000d);
        check("Monitor CPU usage is the cores' mean", Math.Abs(cpu.Usage - .3) < 1e-9 && cpu.GroupCount == 2 && cpu.Groups.Select(g => g.Count).SequenceEqual([1, 2]));
        check("Monitor CPU without cores", new CpuSample([], 0d) is { Usage: 0, GroupCount: 0, Groups.Count: 0 });
        string previousLanguage = Loc.Language;
        try
        {
            var perfThread = new CoreSample(0, 0, CoreTier.Performance, 1, .47, 3410d, 4700, Thread: 2);
            var effCore = new CoreSample(12, 1, CoreTier.Efficiency, 3, .18, Reading<double>.Unavailable("x"), null);
            var logicalCore = new CoreSample(3, 0, CoreTier.Unknown, 4, .25, Reading<double>.Unavailable("x"), null);
            Loc.Use(Loc.English);
            check("The monitor distinguishes a physical core's thread from a logical processor",
                perfThread.Describe().Contains("thread 2", StringComparison.OrdinalIgnoreCase)
                && !effCore.Describe().Contains("thread", StringComparison.OrdinalIgnoreCase)
                && logicalCore.Describe().Contains("4"));
        }
        finally { Loc.Use(previousLanguage); }
    }

    private static void Folding(Action<string, bool> check)
    {
        // Engine 0 is the 3D engine: Chrome's three processes are on it at 4 + 12 + 0, and two of them also on other engines.
        var gpu = new GpuProcessUsage([(1, 0, 4), (2, 0, 12), (2, 1, 3), (3, 0, 40), (4, 0, 1), (5, 2, 2)]);
        ProcessSample[] list =
        [
            new(1, "Chrome", 10, 300, "chrome.exe") { GpuPercent = gpu.Of(1) }, new(2, "Chrome", 30, 100, "CHROME.EXE") { GpuPercent = gpu.Of(2) },
            new(3, "Code", 25, 900, "code.exe") { GpuPercent = gpu.Of(3) }, new(4, "System", 1, 50) { GpuPercent = gpu.Of(4) },
            new(5, "Chrome", 5, 200, "chrome.exe") { GpuPercent = gpu.Of(5) }
        ];
        var byCpu = ProcessSample.Folded(list, ProcessSort.Cpu, gpu);
        // GPU 16 is the 3D engine with Chrome's shares summed; adding each process's busiest engine would give 18.
        check("Monitor folding sums an app's processes", byCpu[0] is { Pid: 2, CpuPercent: 45, MemoryBytes: 600, GpuPercent: 16, Members.Count: 3 });
        check("Monitor folding leaves an app's GPU unknown without the engines", ProcessSample.Folded(list, ProcessSort.Cpu)[0].GpuPercent is null
            && ProcessSample.Folded(list, ProcessSort.Cpu)[1].GpuPercent == 40);
        check("Monitor folding ranks by CPU", byCpu.Select(p => p.Pid).SequenceEqual([2, 3, 4]));
        check("Monitor folded members are heaviest first", byCpu[0].Members.Select(m => m.CpuPercent).SequenceEqual([30d, 10, 5]));
        check("Monitor a lone process keeps no members", byCpu[1].Members.Count == 0 && byCpu[2].Id == "pid 4");
        var byMemory = ProcessSample.Folded(list, ProcessSort.Memory, gpu);
        check("Monitor folding ranks by memory", byMemory.Select(p => p.Pid).SequenceEqual([3, 1, 4]) && byMemory[1].MemoryBytes == 600);
        var byGpu = ProcessSample.Folded(list, ProcessSort.Gpu, gpu);
        check("Monitor folding ranks by GPU", byGpu.Select(p => p.Pid).SequenceEqual([3, 2, 4]) && byGpu[1].GpuPercent == 16);
        var all = ProcessSample.FoldedRanks(list, gpu);
        check("Folding all ranks shares app totals and preserves each sort's representative and member order",
            all.Top[0] is { Pid: 2, CpuPercent: 45, MemoryBytes: 600, GpuPercent: 16 }
            && all.ByMemory[1] is { Pid: 1, CpuPercent: 45, MemoryBytes: 600, GpuPercent: 16 }
            && all.ByGpu[1] is { Pid: 2, CpuPercent: 45, MemoryBytes: 600, GpuPercent: 16 }
            && all.Top[0].Members.Select(p => p.CpuPercent).SequenceEqual([30d, 10, 5])
            && all.ByMemory[1].Members.Select(p => p.CpuPercent).SequenceEqual([10d, 5, 30])
            && all.ByGpu[1].Members.Select(p => p.CpuPercent).SequenceEqual([30d, 10, 5]));
        check("Monitor folding an empty list", ProcessSample.Folded([], ProcessSort.Cpu).Count == 0);
        var lists = new ProcessList(byCpu, byMemory, byGpu);
        check("Monitor process list picks the ranking", lists.Ranked(ProcessSort.Memory) == byMemory && lists.Ranked(ProcessSort.Cpu) == byCpu
            && lists.Ranked(ProcessSort.Gpu) == byGpu);
        check("Monitor process list shows the chosen sort", lists.GpuReadable && lists.Shown(ProcessSort.Gpu) == ProcessSort.Gpu);
        var unreadable = lists with { GpuReadable = false };
        check("Monitor process list shows a GPU sort it cannot read as CPU", unreadable.Shown(ProcessSort.Gpu) == ProcessSort.Cpu
            && unreadable.Shown(ProcessSort.Memory) == ProcessSort.Memory);
        ProcessSample[] crowded =
        [
            new(1, "a", 60, 1, "app.exe") { GpuPercent = 1 }, new(2, "b", 50, 1, "app.exe") { GpuPercent = 2 },
            new(3, "c", 40, 1, "app.exe") { GpuPercent = 3 }, new(4, "d", 30, 1, "app.exe") { GpuPercent = 4 },
            new(5, "e", 20, 1, "app.exe") { GpuPercent = 5 }, new(6, "f", 10, 1, "app.exe") { GpuPercent = 90 }
        ];
        var cpuCrowd = ProcessSample.Folded(crowded, ProcessSort.Cpu);
        var gpuCrowd = ProcessSample.Folded(crowded, ProcessSort.Gpu);
        var memCrowd = ProcessSample.Folded(crowded, ProcessSort.Memory);
        var crowdedList = new ProcessList(cpuCrowd, memCrowd, gpuCrowd);
        check("Monitor a card prefers the current sort's members",
            crowdedList.For("app.exe", ProcessSort.Gpu)!.Members.Take(5).Any(m => m.GpuPercent == 90)
            && !crowdedList.For("app.exe", ProcessSort.Cpu)!.Members.Take(5).Any(m => m.GpuPercent == 90)
            && ReferenceEquals(crowdedList.For("app.exe", ProcessSort.Gpu), gpuCrowd[0]));
        var onlyGpu = new ProcessList([], [], [new ProcessSample(9, "Rare", 1, 1, "rare.exe") { GpuPercent = 50 }]);
        check("Monitor a card falls back to another ranking", onlyGpu.For("rare.exe", ProcessSort.Cpu) is { GpuPercent: 50 });
        check("Monitor a card is gone when it leaves every ranking", onlyGpu.For("missing", ProcessSort.Gpu) is null);
    }

    private static void Ranking(Action<string, bool> check)
    {
        static IReadOnlyList<(string, double)> E(params (string, double)[] entries) => entries;
        var ranking = SteadyRanking.Cpu();
        bool steady = ranking.Step(E(("a", 20), ("b", 19), ("c", 5)), 0).SequenceEqual(["a", "b", "c"]);
        for (int turn = 0; turn < 20; turn++)
        {
            double first = turn % 2 == 0 ? 18 : 21;
            steady &= ranking.Step(E(("a", first), ("b", 39 - first), ("c", 5)), 1).SequenceEqual(["a", "b", "c"]);
        }
        check("Monitor ranking: close readings do not swap places", steady);

        ranking = SteadyRanking.Cpu();
        ranking.Step(E(("a", 20), ("b", 10), ("c", 5)), 0);
        bool lead = ranking.Step(E(("a", 20), ("b", 10), ("c", 60)), 1).SequenceEqual(["c", "a", "b"]);
        lead &= ranking.Step(E(("a", 20), ("b", 10), ("c", 5)), 1).SequenceEqual(["c", "a", "b"]);
        IReadOnlyList<string> order = [];
        for (int i = 0; i < 20; i++) order = ranking.Step(E(("a", 20), ("b", 10), ("c", 5)), 1);
        check("Monitor ranking: a clear lead takes its place at once and leaves slowly", lead && order.SequenceEqual(["a", "b", "c"]));

        ranking = SteadyRanking.Cpu();
        ranking.Step(E(("a", 20), ("b", 10)), 0);
        bool held = ranking.Step(E(("c", 90), ("b", 80), ("a", 1)), 1, hold: true).SequenceEqual(["a", "b", "c"]);
        held &= ranking.Step(E(("c", 90), ("b", 80)), 1, hold: true).SequenceEqual(["b", "c"]);
        held &= ranking.Step(E(("c", 90), ("b", 40)), 1).SequenceEqual(["c", "b"]);
        check("Monitor ranking: a held ranking keeps its order and puts arrivals last", held);

        ranking = new SteadyRanking(0, 1, 0);
        ranking.Step(E(("a", 30), ("b", 20), ("c", 10), ("d", 0)), 0);
        check("Monitor ranking: two promotions pass the earliest qualifying row in an unsorted prefix",
            ranking.Step(E(("a", 9), ("b", 10), ("c", 12), ("d", 11)), 1).SequenceEqual(["c", "d", "a", "b"]));

    }

    private static void Formatting(Action<string, bool> check)
    {
        check("A missing GPU percentage is distinguishable from zero", MonitorFormat.ProcessGpu(null) != MonitorFormat.ProcessGpu(0));
        check("Network rate formatting promotes units at a rounding boundary", MonitorFormat.Rate(999_600).Unit == "MB/s");
    }

    private static void Layouts(Action<string, bool> check)
    {
        check("Monitor layout: a process list can move below the readings in a narrow window",
            MonitorLayout.For(580, 160, true).List == ListPlacement.Side && MonitorLayout.For(440, 360, true).List == ListPlacement.Below);
        check("Monitor layout: a disabled list or unusable viewport never requests processes",
            !MonitorLayout.For(1200, 400, false).Processes && !MonitorLayout.For(double.NaN, -5, true).Processes);
    }

    private static void Compact(Action<string, bool> check)
    {
        // At 125 % and 150 % the row rounds the readings' region down to whole device pixels; the readings ask for their width
        // rounded up, so CPU, memory, GPU, download and upload (3 × 43 + 2 × 50 + 4 × 10 = 269 DIP) all stay, alone or beside
        // the song and the clock, while a row set too short still lets upload go first.
        var chosen = CompactMonitorItems.Cpu | CompactMonitorItems.Memory | CompactMonitorItems.Gpu | CompactMonitorItems.Download | CompactMonitorItems.Upload;
        static double Strip(CompactMonitorItems item) => item is CompactMonitorItems.Download or CompactMonitorItems.Upload ? 50 : 43;
        double content = CompactMonitor.Width(chosen, Strip, 10);
        check("Compact monitor: rounding the region down alone dropped upload", content == 269 && CompactMonitor.Fit(chosen, Strip, 10, DevicePixels.Down(269, 1.5)) == (chosen & ~CompactMonitorItems.Upload));
        foreach (double dpi in new[] { 1.25, 1.5 })
        {
            double wanted = DevicePixels.Up(content, dpi);
            bool fits = wanted >= content && wanted < content + 1 / dpi + 1e-9 && Math.Abs(wanted * dpi - Math.Round(wanted * dpi)) < 1e-6;
            foreach (var (media, text, clock) in new[] { (false, false, 0d), (true, true, 0d), (true, true, 60d), (false, false, 60d) })
            {
                var row = CompactMusicLayout.Calculate(CompactMusicLayout.NaturalWidth(1, media, 0, text, clock, wanted), 1, media, 0, text, clock, wanted);
                double region = DevicePixels.Down(Math.Max(0, row.MonitorWidth - (row.MonitorAlone ? 0 : 8)), dpi);
                fits &= CompactMonitor.Fit(chosen, Strip, 10, region) == chosen;
            }
            check($"Compact monitor: every reading stays after snapping at {dpi:P0}", fits);
            check($"Compact monitor: a short row still drops upload at {dpi:P0}", CompactMonitor.Fit(chosen, Strip, 10, DevicePixels.Down(260, dpi)) == (chosen & ~CompactMonitorItems.Upload));
        }
        check("Compact rates keep their rounded precision when crossing units",
            MonitorFormat.CompactRate(9_996_000) == new MonitorFormat.Quantity("10.0", "M")
            && MonitorFormat.CompactRate(999_600).Unit == "M");
        // An auto-width row asks for a fraction of a DIP (a clock face that is not a whole number of DIPs) and is laid out in whole
        // device pixels, rounded down: unrounded, the readings were a fraction short of their room and scrolled, cutting the last
        // one. The row's own arithmetic (MainWindow): the room the readings share is the row less the cover, the equalizer, the
        // clock, the gaps between the parts and the lyric's slot.
        double[] stripItems = [56, 47, 47, 47, 94, 41];
        const double readingsGap = 6, clockFace = 31.83, partGap = 8;
        bool Roomy(double dpi, bool rounded)
        {
            double asks = stripItems.Sum() + (stripItems.Length - 1) * readingsGap;
            double row = DevicePixels.Down(rounded ? CompactMusicLayout.NaturalWidth(1, true, 0, true, clockFace, DevicePixels.Up(asks, dpi), dpi)
                : CompactMusicLayout.NaturalWidth(1, true, 0, true, clockFace, DevicePixels.Up(asks, dpi)), dpi);
            double pool = row - (20 + 18 + clockFace + 4 * partGap) - CompactMusicLayout.TextSlot;
            var (_, readings) = CompactSpacing.Share([], 0, stripItems, readingsGap, pool);
            return readings.Count == stripItems.Length && readings.Travel == 0;
        }
        check("Compact fit: an auto-width row rounded up to whole device pixels gives the readings all their room at every display scale",
            new[] { 1, 1.25, 1.5, 1.75, 2 }.All(dpi => Roomy(dpi, rounded: true)));
        check("Compact fit: the width unrounded left the readings short at 100 % (the cut-off last reading)", !Roomy(1, rounded: false));
        var engines = GpuEngines.Order([new("Copy", .1), new("3D", .4), new("Compute_0", .2), new("Compute_1", .5), new("Foo", .3)]);
        check("GPU engines: kinds folded and ordered as Task Manager", engines.Select(e => e.Kind).SequenceEqual(["3D", "Compute", "Copy", "Foo"]) && engines[1].Usage == .5);
        check("Memory cache share is of what is not in use", new MemorySample(100, 60, 0, 0, 30).CachedFraction == .3 && new MemorySample(100, 60, 0, 0, 70).CachedFraction == .4);
        check("GPU memory share", new GpuSample(.5, 2UL) { DedicatedTotal = 8 }.DedicatedFraction == .25 && new GpuSample(.5, 2UL).DedicatedFraction is null);
    }

    private static void Pages(Action<string, bool> check)
    {
        var settings = new DeckSettings();
        var sized = new DeckSettings();
        DeckPages.SetSize(sized, DeckPage.Music, 700, 300); DeckPages.SetSize(sized, DeckPage.Monitor, 800, 320); DeckPages.SetSize(sized, DeckPage.Usage, 900, 260);
        check("Pages: a drag sets the size of the page it is on and of no other",
            DeckPages.Size(sized, DeckPage.Music) == (700, 300) && DeckPages.Size(sized, DeckPage.Monitor) == (800, 320) && DeckPages.Size(sized, DeckPage.Usage) == (900, 260));
        DeckPages.SetSize(sized, DeckPage.Music, 5000, 10); DeckPages.SetSize(sized, DeckPage.Usage, 10, 5000);
        check("Pages: a size set by a drag stays within the page's limits",
            DeckPages.Size(sized, DeckPage.Music) == (DeckPages.MaxWidth, DeckPages.MinHeight) && DeckPages.Size(sized, DeckPage.Usage) == (DeckPages.Limits(sized, DeckPage.Usage).MinWidth, DeckPages.MaxHeight));
        settings.UsagePage = false;
        check("Pages: a hidden page falls back to the first shown one", DeckPages.Resolve(settings, DeckPage.Usage) == DeckPage.Music);
        settings.MonitorPage = false;
        settings.MusicPage = false; settings.ClipboardPage = false; settings.DevicesPage = false; settings.WeatherPage = false; settings.NoticesPage = false; settings.AgendaPage = false;
        check("Pages: with every page off the usage page says so", DeckPages.Resolve(settings, DeckPage.Music) == DeckPage.Usage && DeckPages.Visible(settings).Count == 0);
        var ordered = new DeckSettings { PageOrder = [DeckPage.Devices, DeckPage.Monitor, DeckPage.Usage, DeckPage.Music], ClipboardPage = false, NoticesPage = false, AgendaPage = false };
        check("Pages: the switch follows the chosen order", DeckPages.Visible(ordered).SequenceEqual([DeckPage.Devices, DeckPage.Monitor, DeckPage.Usage, DeckPage.Music, DeckPage.Weather]));
        ordered.MonitorPage = false;
        check("Pages: a hidden page falls back to the first shown one in the chosen order", DeckPages.Resolve(ordered, DeckPage.Monitor) == DeckPage.Devices && DeckPages.Visible(ordered).SequenceEqual([DeckPage.Devices, DeckPage.Usage, DeckPage.Music, DeckPage.Weather]));
        var odd = System.Text.Json.JsonSerializer.Deserialize<DeckSettings>("""{"PageOrder":[2,9,2]}""")!;
        check("Pages: unknown and repeated pages are dropped and missing ones added", odd.PageOrder.SequenceEqual([DeckPage.Monitor, DeckPage.Usage, DeckPage.Music, DeckPage.Clipboard, DeckPage.Devices, DeckPage.Weather, DeckPage.Notices, DeckPage.Agenda]));
        var copy = ordered.Copy(); copy.PageOrder = [.. DeckPages.Order];
        var orderRead = System.Text.Json.JsonSerializer.Deserialize<DeckSettings>(System.Text.Json.JsonSerializer.Serialize(ordered))!;
        check("Pages: the order is copied deeply and survives saving and reading", ordered.PageOrder[0] == DeckPage.Devices && orderRead.PageOrder.SequenceEqual([DeckPage.Devices, DeckPage.Monitor, DeckPage.Usage, DeckPage.Music, DeckPage.Clipboard, DeckPage.Weather, DeckPage.Notices, DeckPage.Agenda])
            && new DeckSettings().PageOrder.SequenceEqual(DeckPages.Order));
        var wheelOff = System.Text.Json.JsonSerializer.Deserialize<DeckSettings>("""{"MouseWheelPages":false}""")!; wheelOff.Normalize();
        var wheelOn = System.Text.Json.JsonSerializer.Deserialize<DeckSettings>("""{"MouseWheelPages":true}""")!; wheelOn.Normalize();
        check("The wheel: an older file's switch is carried across and then left out of the file",
            wheelOff.MouseWheel == MouseWheelAction.None && wheelOn.MouseWheel == MouseWheelAction.Pages
            && !System.Text.Json.JsonSerializer.Serialize(wheelOff).Contains("MouseWheelPages"));
        check("The wheel: enum values stay saved as before", (int)MouseWheelAction.None == 0 && (int)MouseWheelAction.Pages == 1 && (int)MouseWheelAction.Volume == 2);
        check("Pages: opening choices", DeckPages.Opening(DefaultDeckPage.Monitor) == DeckPage.Monitor && DeckPages.Opening(DefaultDeckPage.Last) is null
            && DeckPages.Opening(DefaultDeckPage.Usage) == DeckPage.Usage && DeckPages.Opening(DefaultDeckPage.Music) == DeckPage.Music
            && DeckPages.Opening(DefaultDeckPage.Hover) is null && (int)DefaultDeckPage.Hover == 6);
        var sizes = new DeckSettings { Width = 500, Height = 150, MusicWidth = 700, MusicHeight = 180, MonitorWidth = 600, MonitorHeight = 300, ClipboardWidth = 480, ClipboardHeight = 160, AgendaWidth = 640, AgendaHeight = 260, WeatherPage = false };
        check("Pages: the window holds the largest shown page", DeckPages.Largest(sizes) == (700, 300));
        sizes.MusicPage = false; sizes.MonitorPage = false; sizes.ClipboardPage = false; sizes.DevicesPage = false; sizes.NoticesPage = false; sizes.AgendaPage = false; sizes.WeatherPage = false;
        check("Pages: only shown pages size the window", DeckPages.Largest(sizes) == (Math.Max(500, sizes.MinimumWidth), 150));
        var saved = new DeckSettings { MonitorWidth = 5000, MonitorHeight = double.NaN, MonitorInterval = 9, MonitorPalette = (MonitorPalette)42, MonitorSort = (ProcessSort)7, LastPage = (DeckPage)9 };
        saved.Normalize();
        check("Pages: monitor settings are normalized", saved is { MonitorWidth: 1200, MonitorInterval: 2, MonitorPalette: MonitorPalette.Theme, MonitorSort: ProcessSort.Cpu, LastPage: DeckPage.Usage }
            && saved.MonitorHeight == MonitorSizes.Default.Height);
        check("Pages: enum values stay saved as before", (int)DeckPage.Usage == 0 && (int)DeckPage.Music == 1 && (int)DeckPage.Monitor == 2 && (int)DefaultDeckPage.Monitor == 3);
    }

    // The easing the monitor's gauges follow, and the spring the drag follows.
    private static void Motion(Action<string, bool> check)
    {
        const double t0 = 1000;
        var eased = new Eased(0);
        check("A value without motion takes its target at once", !eased.Set(.5, false, t0) && eased.At(t0) == .5);
        eased.Set(1, true, t0);
        double current = eased.At(t0 + .1);
        eased.Set(.2, true, t0 + .1);
        check("A new target starts from the current value", Math.Abs(eased.At(t0 + .1) - current) < 1e-9);

        var spring = new Spring(100) { Target = 200 };
        for (int frame = 0; frame < 1000 && spring.Step(1 / 144.0); frame++) { }
        check("The spring comes to rest on its target", spring.Value == 200 && spring.Velocity == 0);
        spring = new Spring(100) { Target = 200 };
        spring.Step(1 / 144.0);
        double small = spring.Value;
        spring = new Spring(100) { Target = 200 };
        spring.Step(5);
        check("A stalled frame does not throw the spring", double.IsFinite(spring.Value) && Math.Abs(spring.Value - 200) < 120 && small > 100);

        check("Dragging beyond a limit applies resistance while a fixed range cannot move",
            Spring.Resist(300, 100, 500) == 300 && Spring.Resist(900, 100, 500) < 500 && Spring.Resist(300, 200, 200) == 200);
    }

    // Where a drag resizes the open panel and the collapsed surface.
    private static void Grips(Action<string, bool> check)
    {
        var panel = new DipRect(100, 0, 500, 260);
        const double header = 36;
        ResizeEdges At(double x, double y) => ResizeGrips.Panel(x, y, panel, header);
        check("The panel edge and its corner can be dragged without intercepting the header",
            At(610, 120) == ResizeEdges.Right && At(590, 245) == (ResizeEdges.Bottom | ResizeEdges.Right)
            && At(598, 20) == ResizeEdges.None);
        var capsule = new DipRect(1000, 5, 300, 32);
        check("The collapsed capsule can be resized at an end and opened in the middle",
            ResizeGrips.Compact(1310, 20, capsule, false) == ResizeEdges.Right
            && ResizeGrips.Compact(1150, 20, capsule, false) == ResizeEdges.None);
        var line = new DipRect(1250, 4, 56, 4);
        check("A thin line can be grabbed outside its end", ResizeGrips.Compact(1310, 14, line, true) == ResizeEdges.Right);
    }

    private static void Colors(Action<string, bool> check)
    {
        var palette = MonitorColors.For(MonitorPalette.Sea);
        check("Critical readings use the alert color while normal readings keep their own",
            palette.Level(MemoryLevel.Critical, palette.Memory) == palette.Critical
            && palette.Level(MemoryLevel.Normal, palette.Memory) == palette.Memory);
        var flat = MonitorColors.FromTheme("#808080", ["#808081", "#808082"], "#808080", "#808080");
        check("Monitor theme scheme without distinct colors still gives colors", flat.Efficiency.Length == 7 && flat.Gpu.Length == 7);
    }
}
