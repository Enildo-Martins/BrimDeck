using BrimDeck.Core;

// The whole machine's power and its own battery: which source wins and how it is labelled (PowerResolver), the counters' names
// (FromCounters), a battery's state, time and health from made-up reports (BatteryModel), the collapsed row's Power and Charge readings,
// the monitor page's lines for them, and every theme's look.
static class PowerTests
{
    private static Reading<double> W(double watts) => watts;
    private static Reading<double> None_(string why = "none") => Reading<double>.Unavailable(why);
    private static BatteryCell Cell(double remaining, double full, double design, double? rate = null, bool charging = false, bool discharging = false)
        => new("b", remaining, full, design, rate, charging, discharging);

    public static void Run(Action<string, bool> check)
    {
        string language = Loc.Language;
        Loc.Use(Loc.Chinese);
        try
        {
            Resolver(check);
            Counters(check);
            Packages(check);
            MissingPackageText(check);
            Batteries(check);
            Admission(check);
            Readings(check);
            Layout(check);
            Looks(check);
            Texts(check);
        }
        finally { Loc.Use(language); }
    }

    private static void Resolver(Action<string, bool> check)
    {
        // A desktop without a battery: the processor and a graphics adapter in use are summed, and it is an estimate.
        var desktop = PowerResolver.Resolve(new PowerInputs { Cpu = W(42.5), Gpus = [new GpuPowerInput("NVIDIA GeForce RTX 4070", W(118.2))] });
        check("Power: a desktop sums the processor and the graphics board, marked an estimate",
            desktop.TryGet(out var sum) && Math.Abs(sum.Watts - 160.7) < 1e-9 && sum.Estimated && sum.Source == PowerSource.Components && sum.Parts.Count == 2);
        var none = PowerResolver.Resolve(new PowerInputs { NoSourceReason = "no meter" });
        check("A missing power source preserves the supplied reason", !none.HasValue && none.Reason == "no meter");

        // A whole-system meter wins over everything and is a measurement.
        var metered = PowerResolver.Resolve(new PowerInputs { SystemMeter = W(95.5), BatteryDischarge = W(30), Cpu = W(40) });
        check("Power: a system meter is measured and comes first", metered.TryGet(out var m) && m.Watts == 95.5 && !m.Estimated && m.Source == PowerSource.SystemMeter);
        // A meter below the processor plus the discrete GPU board is incomplete (PSYS / ACPI without the GPU rail): use the parts.
        var underGpu = PowerResolver.Resolve(new PowerInputs { SystemMeter = W(53), Cpu = W(12), Gpus = [new GpuPowerInput("NVIDIA GeForce RTX 4060 Ti", W(159.6))] });
        check("Power: a system meter below the CPU plus GPU board falls back to the component sum",
            underGpu.TryGet(out var ug) && ug.Estimated && ug.Source == PowerSource.Components && Math.Abs(ug.Watts - 171.6) < 1e-9);
        // Mid load: the GPU alone (50 W) is under the meter (60 W), but CPU + GPU (65 W) is not.
        var midLoad = PowerResolver.Resolve(new PowerInputs { SystemMeter = W(60), Cpu = W(15), Gpus = [new GpuPowerInput("GPU", W(50))] });
        check("Power: a system meter below the CPU plus GPU mid-load also falls back to the component sum",
            midLoad.TryGet(out var mid) && mid.Estimated && mid.Source == PowerSource.Components && Math.Abs(mid.Watts - 65) < 1e-9);
        check("Power: a system meter still wins when it covers the CPU plus GPU board",
            PowerResolver.Resolve(new PowerInputs { SystemMeter = W(220), Cpu = W(15), Gpus = [new GpuPowerInput("GPU", W(160))] }).OrDefault is { Source: PowerSource.SystemMeter, Watts: 220 });

        // On battery the discharge is the whole machine, measured, with the parts kept for the breakdown.
        var discharging = PowerResolver.Resolve(new PowerInputs { BatteryDischarge = W(23.4), Cpu = W(9.1) });
        check("Power: on battery the discharge rate is the measured whole", discharging.TryGet(out var d) && d.Watts == 23.4 && d.Origin == PowerOrigin.Measured && d.Source == PowerSource.Battery && d.Parts.Count == 1);

        // Broken counters never show.
        check("Power: NaN, negative and absurd readings are ignored", !PowerResolver.Resolve(new PowerInputs { Cpu = W(double.NaN), SystemMeter = W(-4), BatteryDischarge = W(99999) }).HasValue);

        // An idle discrete adapter is listed as missing, not summed as zero.
        var idle = PowerResolver.Resolve(new PowerInputs { Cpu = W(18), Gpus = [new GpuPowerInput("NVIDIA RTX 4060", None_("空闲，未读取"))] });
        check("Power: a sleeping adapter is not summed, and says why", idle.TryGet(out var i) && i.Watts == 18 && i.Missing.Count == 1 && i.Missing[0].Contains("空闲"));

        // Memory from its own meter is added; a zero memory meter is left out.
        check("Power: memory with its own meter is added, a zero one is not", PowerResolver.Resolve(new PowerInputs { Cpu = W(10), Memory = W(3) }).OrDefault is { Watts: 13 }
            && PowerResolver.Resolve(new PowerInputs { Cpu = W(10), Memory = W(0) }).OrDefault is { Watts: 10 } z && z.Parts.Count == 1);

        // Two identical cards are two readings, each its own; one the driver does not list twice has none of its own.
        (string, double?)[] twins = [("NVIDIA RTX 4090", 210.5), ("NVIDIA RTX 4090", 198.2)];
        check("Power: identical adapters are read by their order, not one counted twice", PowerResolver.PickGpu(twins, "NVIDIA RTX 4090", 0).OrDefault == 210.5 && PowerResolver.PickGpu(twins, "NVIDIA RTX 4090", 1).OrDefault == 198.2
            && !PowerResolver.PickGpu(twins, "NVIDIA RTX 4090", 2).HasValue);
        // One line for two identical cards (the driver's first lines not all in yet) is the first card's, not both cards' (210 W, not 420 W).
        (string, double?)[] single = [("NVIDIA RTX 4090", 210.0)];
        check("Power: a single line is not read again for a second identical adapter", PowerResolver.PickGpu(single, "NVIDIA RTX 4090", 0).OrDefault == 210
            && !PowerResolver.PickGpu(single, "NVIDIA RTX 4090", 1).HasValue && !PowerResolver.PickGpu([("NVIDIA GPU", 9.0)], "NVIDIA RTX 3050 Laptop", 1).HasValue);
        (string, double?)[] mixed = [("NVIDIA GeForce RTX 4060 Laptop GPU", 14.5), ("NVIDIA T400", null)];
        check("Power: an adapter is found by its name, a figure that is not a number is none", PowerResolver.PickGpu(mixed, "NVIDIA GeForce RTX 4060 Laptop GPU", 0).OrDefault == 14.5 && !PowerResolver.PickGpu(mixed, "NVIDIA T400", 0).HasValue
            && !PowerResolver.PickGpu(mixed, "NVIDIA RTX A2000", 0).HasValue && PowerResolver.PickGpu([("NVIDIA GPU", 9.0)], "NVIDIA RTX 3050 Laptop", 0).OrDefault == 9.0);
        check("Power: an absurd driver figure is none", !PowerResolver.PickGpu([("NVIDIA X", 99999.0)], "NVIDIA X", 0).HasValue);

        check("Power: an ended helper is started again after the interval, not before, and a running one never", !PowerResolver.RestartDue(true, 10, 0) && PowerResolver.RestartDue(true, PowerResolver.RestartSeconds, 0)
            && !PowerResolver.RestartDue(true, 80, 60) && PowerResolver.RestartDue(true, 100, 60) && !PowerResolver.RestartDue(false, 1000, 0));
        var window = new PowerStats(3);
        window.Add(90, 0);
        window.Add(12, 2);
        window.Add(double.NaN, 3);
        window.Add(18, 4);
        window.Add(15, 6);
        check("The rolling power window ignores invalid samples and expires the old peak",
            window.Summary(6) is { Count: 3, Peak: 18, Average: 15 });
        // The CPU's and the GPU's own power, for the page's power line: a part's watts, two adapters together, and none where it is not read.
        var twoCards = new PowerSample(80, PowerOrigin.Estimated, PowerSource.Components, [new("cpu", "CPU", 20, "RAPL"), new("gpu", "A", 25, "x"), new("gpu", "B", 35, "x")]);
        check("Power: a part's own watts, adapters summed, none where absent", PowerResolver.PartWatts(twoCards, "cpu") == 20 && PowerResolver.PartWatts(twoCards, "gpu") == 60
            && PowerResolver.PartWatts(twoCards with { Parts = [] }, "gpu") is null);
        var trail = new PowerTrail(3);
        foreach (var (watts, at) in new[] { (10.0, 1.0), (30, 2), (double.NaN, 3), (20, 4), (15, 5) }) trail.Add(watts, at);
        var track = trail.Track(9);
        check("Power: a series keeps its last readings, and its peak, mean and time over the same readings", track.History.SequenceEqual([30.0, 20, 15]) && track.Summary is { Peak: 30, Count: 3, Seconds: 8 }
            && Math.Abs(track.Summary.Average - 65.0 / 3) < 1e-9);
        trail.Clear();
        check("Power: a cleared series starts over", trail.Track(10) == PowerTrack.None);
    }

    private static void Counters(Action<string, bool> check)
    {
        var (system, cpu, memory) = PowerResolver.FromCounters(
            [("RAPL_Package0_PKG", 55_089.2), ("RAPL_Package0_PP0", 43_764.3), ("RAPL_Package0_PP1", 0), ("RAPL_Package0_DRAM", 0), ("_Total", 0)], []);
        check("Counters: the package power is the processor's, in watts", cpu.TryGet(out var package) && Math.Abs(package - 55.0892) < 1e-4);
        check("Counters: cores and graphics inside the package are not added again, a zero DRAM is a zero", memory.TryGet(out var dram) && dram == 0 && !system.HasValue);
        var two = PowerResolver.FromCounters([("RAPL_Package0_PKG", 100_000), ("RAPL_Package1_PKG", 90_000), ("RAPL_Package0_DRAM", 12_000), ("RAPL_Package1_DRAM", 11_000)], []);
        check("Counters: sockets add up", two.Cpu.OrDefault == 190 && two.Memory.OrDefault == 23);
        var complete = PowerResolver.FromCounters([("RAPL_Package0_PKG", 100_000), ("RAPL_Package1_PKG", 90_000)], [], 2);
        check("Counters: with every package's meter the sum is the processor's", complete.Cpu.OrDefault == 190);
        var partial = PowerResolver.FromCounters([("RAPL_Package0_PKG", 100_000)], [], 2);
        check("Counters: a package the meter leaves out is none, not half the processor", !partial.Cpu.HasValue && partial.Cpu.Reason.Length > 0);
        var platform = PowerResolver.FromCounters([("Battery rail", 12_000), ("Board", 8_000), ("_Total", 20_000), ("RAPL_Package0_PKG", 30_000)], [("Power Meter (0)", 5_000), ("_Total", 5_000)]);
        check("Counters: the ACPI meter stands for the system meter, not on top of other channels; _Total is not counted twice", platform.System.OrDefault == 5 && platform.Cpu.OrDefault == 30);
        check("Counters: channels that are not RAPL make the system meter without an ACPI one; the platform domain counts", PowerResolver.FromCounters([("Battery rail", 12_000), ("Board", 8_000), ("_Total", 20_000)], []).System.OrDefault == 20
            && PowerResolver.FromCounters([("RAPL_Package0_PSYS", 70_000), ("RAPL_Package0_PKG", 30_000)], []) is { } psys && psys.System.OrDefault == 70 && psys.Cpu.OrDefault == 30);
        var empty = PowerResolver.FromCounters([], []);
        check("Counters: none is unavailable, not zero", !empty.System.HasValue && !empty.Cpu.HasValue && !empty.Memory.HasValue);
        var broken = PowerResolver.FromCounters([("RAPL_Package0_PKG", double.NaN), ("RAPL_Package0_DRAM", -5)], []);
        check("Counters: a NaN or negative reading is skipped", !broken.Cpu.HasValue && !broken.Memory.HasValue);
    }

    private static void Packages(Action<string, bool> check)
    {
        // The sensor service reads the package its thread runs on: on a machine with more than one, its figure is one package's and
        // the counters' sum (every package) is the processor's. A one-package machine keeps taking the service's figure first.
        var counters = Reading<double>.Of(121.5);
        var memory = Reading<double>.Of(24.0);
        var two = PowerResolver.PackagePower(counters, memory, 2, 60.7, 12.0);
        check("Power: a multi-package machine takes the counters' sum, not one package's sensor figure", two.Cpu.OrDefault == 121.5 && two.Memory.OrDefault == 24);
        var one = PowerResolver.PackagePower(counters, memory, 1, 60.7, 12.0);
        check("Power: a one-package machine takes the sensor's processor figure first and the counters' memory first", one.Cpu.OrDefault == 60.7 && one.Memory.OrDefault == 24);
        var sensorOnly = PowerResolver.PackagePower(Reading<double>.Unavailable("no package power"), Reading<double>.Unavailable("no dram"), 1, 60.7, 12.0);
        check("Power: without counters the sensor's figures stand in on a one-package machine", sensorOnly.Cpu.OrDefault == 60.7 && sensorOnly.Memory.OrDefault == 12);
        var missing = PowerResolver.PackagePower(Reading<double>.Unavailable("no package power"), Reading<double>.Unavailable("no dram"), 2, 60.7, 12.0);
        check("Power: on a multi-package machine one package's figure is not put in the whole's place", !missing.Cpu.HasValue && !missing.Memory.HasValue && missing.Cpu.Reason == "no package power");
    }

    private static void MissingPackageText(Action<string, bool> check)
    {
        var counters = PowerResolver.FromCounters([("RAPL_Package0_PKG", 60_000)], [], 2);
        var inputs = new PowerInputs { Cpu = counters.Cpu, ProcessorPackages = 2, Gpus = [new("GPU", 40)] };
        PowerTable Table(PowerInputs sample) => PowerText.Table(PowerResolver.Resolve(sample), null, PowerTrack.None, PowerTrack.None)!;
        var partial = Table(inputs);
        check("Power: on startup a missing package has a CPU column and explains a GPU-only estimate",
            partial.Columns.SequenceEqual(["整机", "CPU", "GPU"]) && partial.Rows[0].Cells.SequenceEqual(["40.0 W", "—", "40.0 W"])
            && !partial.Sum && partial.Notes.SequenceEqual(["CPU  封装功率不完整", "来源  整机估算仅计入 GPU"]));
        var memory = Table(inputs with { Memory = 8, Gpus = [] });
        check("Power: the missing CPU note names the actual parts without introducing a GPU",
            memory.Columns.SequenceEqual(["整机", "CPU"]) && memory.Notes.Contains("来源  整机估算仅计入 内存"));
        var measured = Table(inputs with { SystemMeter = 180 });
        check("Power: missing CPU detail leaves the measured system total and source intact",
            measured.Rows[0].Cells.SequenceEqual(["180 W", "—", "40.0 W"]) && measured.Notes.Contains("来源  整机功率计（实测）"));
        var none = PowerResolver.Resolve(inputs with { Gpus = [] });
        check("Power: without other sources the unavailable system reading keeps the package reason",
            !none.HasValue && PowerText.NoPower(none.Reason).Contains("封装功率不完整"));
        var recovered = Table(inputs with { Cpu = 110 });
        check("Power: a complete CPU reading clears the missing note and restores the component sum",
            recovered.Sum && recovered.Rows[0].Cells.SequenceEqual(["150 W", "110 W", "40.0 W"])
            && recovered.Notes.SequenceEqual(["来源  CPU + GPU 估算，不含屏幕、硬盘、风扇等"]));
    }

    private static void Batteries(Action<string, bool> check)
    {
        check("Battery: none listed is unavailable, with the reason a desktop shows", !BatteryModel.Build(new BatteryInputs([])).HasValue && BatteryModel.Build(new BatteryInputs([])).Reason == BatteryModel.NoBattery);

        // Discharging at 23.4 W with 40 Wh of 60 Wh left; Windows says 1 h 50 min.
        var onBattery = BatteryModel.Build(new BatteryInputs([Cell(40_000, 60_000, 66_000, -23_400, discharging: true)], AcOnline: false, WindowsRemaining: TimeSpan.FromMinutes(110)));
        check("Battery: discharging, the share, the rate and the state", onBattery.TryGet(out var b) && Math.Abs(b.Percent - 66.667) < .01 && b.State == BatteryState.Discharging && b.HasRate && Math.Abs(b.Watts - 23.4) < 1e-9);
        check("Battery: Windows' time left is used when it gives one", b!.TimeLeft == TimeSpan.FromMinutes(110) && b.TimeToFull is null);
        check("Battery: health is full charge over design capacity", b.Health is { } h && Math.Abs(h - 60_000.0 / 66_000) < 1e-9 && b.FullWh == 60 && b.DesignWh == 66 && b.RemainingWh == 40);
        var computed = BatteryModel.Build(new BatteryInputs([Cell(40_000, 60_000, 66_000, -20_000, discharging: true)], AcOnline: false)).OrDefault!;
        check("Battery: without Windows' estimate the time is the charge over the rate", computed.TimeLeft is { } left && Math.Abs(left.TotalHours - 2) < 1e-9);

        // Charging at 31 W.
        var plugged = BatteryModel.Build(new BatteryInputs([Cell(40_000, 60_000, 66_000, 31_000, charging: true)], AcOnline: true)).OrDefault!;
        check("Battery: charging, with the time to full", plugged.State == BatteryState.Charging && plugged.Charging && plugged.TimeLeft is null
            && plugged.TimeToFull is { } toFull && Math.Abs(toFull.TotalHours - 20.0 / 31) < 1e-9 && plugged.AcOnline);

        // Full on mains, and held below full by a charge limit.
        check("Battery: full on mains", BatteryModel.Build(new BatteryInputs([Cell(59_000, 60_000, 66_000, 0)], AcOnline: true)).OrDefault is { State: BatteryState.Full });
        var limited = BatteryModel.Build(new BatteryInputs([Cell(48_000, 60_000, 66_000, 0)], AcOnline: true)).OrDefault!;
        check("Battery: on mains below full and not charging is plugged in (a charge limit)", limited.State == BatteryState.PluggedIn && limited.TimeToFull is null && limited.TimeLeft is null && !limited.HasRate);
        check("Battery: a rate within the noise floor is idle, with no absurd time",
            BatteryModel.Build(new BatteryInputs([Cell(30_000, 60_000, 66_000, -300)], AcOnline: false)).OrDefault is { TimeLeft: null, HasRate: false, State: BatteryState.Discharging });
        check("Battery: a time past two days is left out", BatteryModel.Build(new BatteryInputs([Cell(50_000, 60_000, 66_000, -600, discharging: true)], AcOnline: false)).OrDefault is { TimeLeft: null });

        // Two batteries: capacities add up and the share is weighted by size (15/30 and 60/60 Wh is 83 %, not 75 %).
        var two = BatteryModel.Build(new BatteryInputs([Cell(15_000, 30_000, 33_000, -4_000, discharging: true), Cell(60_000, 60_000, 66_000, -6_000, discharging: true)], AcOnline: false)).OrDefault!;
        check("Battery: two batteries are one, weighted by size", two.Count == 2 && Math.Abs(two.Percent - 83.333) < .01 && Math.Abs(two.Watts - 10) < 1e-9 && two.FullWh == 90 && two.DesignWh == 99);
        check("Battery: two batteries' time is the sum of what is left over the sum of the rates", two.TimeLeft is { } both && Math.Abs(both.TotalHours - 7.5) < 1e-9);

        // Two batteries of 40 Wh where only the first says its design capacity and its rate: no total is made of the first alone (it would read
        // a health of 100 %, four hours left and 10 W measured for the whole machine).
        var partialInputs = new BatteryInputs([new BatteryCell("a", 20_000, 40_000, 50_000, -10_000, Discharging: true), new BatteryCell("b", 20_000, 40_000, null, null, Discharging: true)], AcOnline: false);
        var partial = BatteryModel.Build(partialInputs).OrDefault!;
        check("Battery: a capacity or rate one battery lacks makes no total", partial.Health is null && partial.DesignWh is null && !partial.HasRate && partial.TimeLeft is null
            && partial.FullWh == 80 && partial.RemainingWh == 40 && Math.Abs(partial.Percent - 50) < 1e-9 && partial.State == BatteryState.Discharging);
        check("Battery: ...and its discharge is not the machine's measured draw", !BatteryModel.Discharge(partialInputs, BatteryModel.Build(partialInputs)).HasValue);
        check("Battery: ...while Windows' own time is still used", BatteryModel.Build(partialInputs with { WindowsRemaining = TimeSpan.FromMinutes(200) }).OrDefault is { TimeLeft: { TotalMinutes: 200 } });

        // A system that reports only a percentage (no capacities, no rate).
        var bare = BatteryModel.Build(new BatteryInputs([new BatteryCell("system", null, null, null, null)], AcOnline: false, WindowsPercent: 55)).OrDefault!;
        check("Battery: without capacities the system's own share is used, and there is no health", Math.Abs(bare.Percent - 55) < 1e-9 && bare.Health is null && bare.FullWh is null && bare.State == BatteryState.Discharging);
        check("Battery: no share at all is unavailable", !BatteryModel.Build(new BatteryInputs([new BatteryCell("system", null, null, null, null)])).HasValue);
        check("Battery: a full charge above the design capacity reads 100 % health", BatteryModel.Build(new BatteryInputs([Cell(50_000, 70_000, 66_000, 0)], AcOnline: true)).OrDefault is { Health: 1 });

        // The whole machine's draw is the discharge only while it discharges.
        var inputs = new BatteryInputs([Cell(40_000, 60_000, 66_000, -23_400, discharging: true)], AcOnline: false);
        check("Battery: the discharge feeds the power reading on battery only", BatteryModel.Discharge(inputs, BatteryModel.Build(inputs)).OrDefault is { } w && Math.Abs(w - 23.4) < 1e-9
            && !BatteryModel.Discharge(new BatteryInputs([Cell(40_000, 60_000, 66_000, 31_000, charging: true)], AcOnline: true), plugged.AsReading()).HasValue
            && !BatteryModel.Discharge(inputs, Reading<BatterySample>.Unavailable("x")).HasValue);

        // On mains the battery covers only a shortfall (a weak charger): that is not the machine's draw.
        var weak = new BatteryInputs([Cell(40_000, 60_000, 66_000, -23_400, discharging: true)], AcOnline: true);
        check("Battery: on mains a discharge is not the machine's draw", BatteryModel.Build(weak).OrDefault is { State: BatteryState.Discharging } && !BatteryModel.Discharge(weak, BatteryModel.Build(weak)).HasValue);
        // The system's own fallback cell (the listing gave none): discharging off mains, with Windows' time.
        var flagged = BatteryModel.Build(new BatteryInputs([new BatteryCell("system", null, null, null, null, false, true)], AcOnline: false, WindowsPercent: 40, WindowsRemaining: TimeSpan.FromMinutes(90))).OrDefault!;
        check("Battery: the fallback cell discharges off mains with Windows' time", flagged.State == BatteryState.Discharging && flagged.TimeLeft == TimeSpan.FromMinutes(90) && Math.Abs(flagged.Percent - 40) < 1e-9);
        var charging = BatteryModel.Build(new BatteryInputs([new BatteryCell("system", null, null, null, null, true, false)], AcOnline: true, WindowsPercent: 40)).OrDefault!;
        check("Battery: the fallback cell charges when the system flags charging", charging.State == BatteryState.Charging);

        // Low charge is an alert while discharging.
        check("A low charge signals only while discharging",
            BatteryModel.Level(new BatterySample(5, BatteryState.Discharging, 1), 15) == MemoryLevel.Critical
            && BatteryModel.Level(new BatterySample(5, BatteryState.Charging, 1), 15) == MemoryLevel.Normal);

        check("Battery: Windows' power modes by their overlay GUID",
            BatteryModel.ModeOf(Guid.Parse("961cc777-2547-4f9d-8174-7d86181b8a7a")) == PowerMode.BestEfficiency && BatteryModel.ModeOf(Guid.Empty) == PowerMode.Balanced
            && BatteryModel.ModeOf(Guid.Parse("ded574b5-45a0-4f42-8737-46345c09c238")) == PowerMode.BestPerformance
            && BatteryModel.ModeOf(Guid.Parse("3af9b8d9-7c97-431d-ad78-34a8bfea439f")) == PowerMode.BetterPerformance && BatteryModel.ModeOf(Guid.NewGuid()) == PowerMode.Unknown);
    }

    private static Reading<BatterySample> AsReading(this BatterySample sample) => sample;

    // The collapsed row's Power and Charge readings join once they give a figure, stay away on a machine that has none, and keep the
    // sampler running until they are known to be absent.
    private static void Admission(Action<string, bool> check)
    {
        var all = CompactMonitor.Normalize(null);
        foreach (var reading in all) reading.Visible = reading.Item is CompactMonitorItems.Power or CompactMonitorItems.Charge;
        var admission = new StripAdmission();
        const CompactMonitorItems Both = CompactMonitorItems.Power | CompactMonitorItems.Charge;
        check("Selected meters keep sampling until the hardware is known to be absent",
            admission.Awaits(all, null, SensorStates.Unknown) && !admission.Awaits(all, null, SensorStates.Unknown with { Power = SensorState.None, Charge = SensorState.None }));

        var drawn = new PowerSample(30, PowerOrigin.Estimated, PowerSource.Components, []);
        var snapshot = MonitorSnapshot.Empty(4, "t") with { Power = drawn };
        var (hidden, arriving) = admission.Update(snapshot, all, SensorStates.Unknown);
        check("Strip: the power reading joins with its first figure, the charge reading (no battery figure) does not", (hidden & Both) == CompactMonitorItems.Charge && arriving == CompactMonitorItems.Power);
        var withBattery = snapshot with { Battery = new BatterySample(80, BatteryState.Discharging, 1) };
        var (hidden2, arriving2) = admission.Update(withBattery, all, SensorStates.Unknown);
        check("Strip: the charge reading joins when the battery gives a figure", (hidden2 & Both) == CompactMonitorItems.None && arriving2 == CompactMonitorItems.Charge);

        var (hidden3, _) = admission.Update(null, all, SensorStates.Unknown with { Power = SensorState.None, Charge = SensorState.None });
        check("Strip: both leave once the sampler finds the machine has neither", (hidden3 & Both) == Both);

    }

    private static void Readings(Action<string, bool> check)
    {
        var table = CompactMonitor.Normalize(null);
        // A saved table from before them still loads, and one with them round-trips.
        var saved = CompactMonitor.Normalize(table.Where(reading => reading.Item != CompactMonitorItems.Power && reading.Item != CompactMonitorItems.Charge));
        check("Readings: a table saved before them gets them hidden", saved.Count == table.Count && saved.Where(reading => reading.Item is CompactMonitorItems.Power or CompactMonitorItems.Charge).All(reading => !reading.Visible));
        var settings = new DeckSettings();
        settings.CompactReadings.First(reading => reading.Item == CompactMonitorItems.Power).Visible = true;
        var folder = Path.Combine(Path.GetTempPath(), "BrimDeck-Tests-power-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        DeckSettings copy;
        try { var store = new SettingsStore(folder); store.Save(settings); copy = new SettingsStore(folder).Load(); }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
        check("Readings: Power survives the settings file", copy.CompactReadings.First(reading => reading.Item == CompactMonitorItems.Power).Visible && (CompactMonitor.Shown(copy.CompactReadings) & CompactMonitorItems.Power) != 0 && copy.MonitorPower);

    }

    private static void Layout(Action<string, bool> check)
    {
        check("Layout: available space determines whether power and battery can both be shown",
            MonitorLayout.For(700, 400, true, 2, power: 2).PowerLines == 2
            && MonitorLayout.For(620, 100, true, 2, power: 2).PowerLines == 0);
    }

    // Power gauge colors have enough contrast against the surface, including in high contrast mode.
    private static void Looks(Action<string, bool> check)
    {
        var palettes = ThemeCoverageTests.Palettes().ToList();
        check("Look: high contrast draws with text colors only", PowerLooks.HighContrast.References.All(name => name == "textPrimary") && PowerLooks.For(palettes[0].Palette, highContrast: true) == PowerLooks.HighContrast);

        var failures = new List<string>();
        foreach (var (id, palette) in palettes)
        {
            var look = PowerLooks.For(palette, id.StartsWith("high-contrast", StringComparison.Ordinal));
            foreach (var name in look.References)
            {
                bool token = PowerLook.Tokens.Contains(name);
                if (!token && !PowerLook.Roles.Contains(name)) { failures.Add($"{id}: unknown color {name}"); continue; }
                // A role comes from the monitor scheme, drawn readable on the theme by the app; only the tokens are the theme's own.
                if (!token) continue;
                if (!palette.Colors.ContainsKey(name)) { failures.Add($"{id}: no token {name}"); continue; }
                double ratio = ThemeCoverageTests.Contrast(palette, name, ["surface"]);
                if (ratio < 3 - .005) failures.Add($"{id}: {name} {ratio:0.00} < 3");
            }
        }
        check("Look: every color a look takes from a theme reads on that theme" + (failures.Count > 0 ? ": " + string.Join("; ", failures) : ""), failures.Count == 0);
    }

    private static void Texts(Action<string, bool> check)
    {
        PowerPart[] parts = [new("cpu", "CPU", 9.1, "RAPL"), new("gpu", "GPU", 7.9, PowerResolver.GpuSource)];
        var estimate = new PowerSample(17.0, PowerOrigin.Estimated, PowerSource.Components, parts);
        var table = PowerText.Table(Reading<PowerSample>.Of(estimate), null, PowerTrack.None, PowerTrack.None)!;
        check("The estimated total is shown alongside the contributing components",
            table.Sum && table.Rows[0].Cells.SequenceEqual(["17.0 W", "9.1 W", "7.9 W"]));

        var measured = new PowerSample(23.4, PowerOrigin.Measured, PowerSource.Battery, [parts[0]]);
        var measuredTable = PowerText.Table(Reading<PowerSample>.Of(measured), null, PowerTrack.None, PowerTrack.None)!;
        check("A measured total with no GPU reading omits the GPU column",
            !measuredTable.Sum && measuredTable.Rows[0].Cells.SequenceEqual(["23.4 W", "9.1 W"]));
        check("Missing power cannot produce a numeric table",
            PowerText.Table(Reading<PowerSample>.Unavailable("missing"), null, PowerTrack.None, PowerTrack.None) is null);
    }
}
