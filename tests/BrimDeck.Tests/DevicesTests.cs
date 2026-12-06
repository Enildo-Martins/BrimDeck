using BrimDeck.Core;

// The devices' batteries, core: kind classification, address/hardware extraction, roster merge/earlier readings,
// warning/low levels, and battery pace estimation.
static class DevicesTests
{
    public static void Run(Action<string, bool> check)
    {
        KindsAndIds(check);
        Roster(check);
        Earlier(check);
        LevelsAndPace(check);
    }

    private static void KindsAndIds(Action<string, bool> check)
    {
        check("Devices: Windows Bluetooth categories and earbuds name override give the kind",
            Devices.Kind("Input.Mouse", null, "MCHOSE A7 V2 Ultra+") == DeviceKind.Mouse
            && Devices.Kind("Input.Gaming.Gamepad", 964, "Xbox Wireless Controller") == DeviceKind.Controller
            && Devices.Kind("Input.Keyboard", null, "F99") == DeviceKind.Keyboard
            && Devices.Kind("Communication.Headset.Bluetooth", null, "WH-1000XM4") == DeviceKind.Headphones
            && Devices.Kind("Communication.Headset.Bluetooth", null, "OPPO Enco X3") == DeviceKind.Earbuds
            && Devices.Kind("Communication.Headset.Bluetooth", null, "AirPods Pro") == DeviceKind.Earbuds);
        check("Devices: LE appearance and phone category classify mouse, keyboard, controller, pen, earbuds, headphones and phone",
            Devices.Kind(null, 0x03C2, "x") == DeviceKind.Mouse && Devices.Kind(null, 0x03C1, "x") == DeviceKind.Keyboard
            && Devices.Kind(null, 0x03C4, "x") == DeviceKind.Controller && Devices.Kind(null, 0x03C7, "x") == DeviceKind.Pen
            && Devices.Kind(null, 0x0941, "x") == DeviceKind.Earbuds && Devices.Kind(null, 0x0943, "x") == DeviceKind.Headphones
            && Devices.Kind("Communication.Phone", null, "Pixel 8") == DeviceKind.Phone && Devices.Kind(null, 0x0040, "iPhone") == DeviceKind.Phone
            && Devices.Rank(DeviceKind.Phone) < Devices.Rank(DeviceKind.Other));
        check("Devices: Chinese and English names give the kind without matching substrings inside other words",
            Devices.Named("罗技无线鼠标") == DeviceKind.Mouse && Devices.Named("Logitech MX Keys") == DeviceKind.Keyboard
            && Devices.Named("Surface Pen") == DeviceKind.Pen && Devices.Named("DualSense Wireless Controller") == DeviceKind.Controller
            && Devices.Named("Razer BlackShark V2 Pro") == DeviceKind.Headphones && Devices.Named("Razer BlackWidow V3 Pro") == DeviceKind.Keyboard
            && Devices.Named("OpenRGB hub") is null && Devices.Named("联想笔记本") is null && Devices.Kind(null, null, "F99 MAX Dongle") == DeviceKind.Other);
        check("Devices: Bluetooth address and VID:PID extraction from LE, classic, endpoint and USB ids",
            Devices.AddressIn(@"BTHLE\Dev_cd5994078968\7&2dd3ebc8&0&cd5994078968") == "CD5994078968"
            && Devices.AddressIn(@"BTHENUM\{0000111e-0000-1000-8000-00805f9b34fb}_VID&0002054c_PID&0d58\7&8ee6b29&0&8099E7C236A8_C00000000") == "8099E7C236A8"
            && Devices.AddressIn("Bluetooth#Bluetooth3c:91:80:12:34:56-cd:59:94:07:89:68") == "CD5994078968"
            && Devices.AddressIn(@"BTH\MS_BTHLE\6&19f74fd8&0&3") is null && Devices.AddressIn(null) is null
            && Devices.HardwareIn(@"BTHLEDevice\{00001812-0000-1000-8000-00805f9b34fb}_Dev_VID&02045e_PID&0b13_REV&0517_0c3526eaff88\8&1") == "045E:0B13"
            && Devices.HardwareIn(@"BTHENUM\{0000111e}_VID&0002054c_PID&0d58\7&8") == "054C:0D58"
            && Devices.HardwareIn(@"HID\VID_046D&PID_C52B&MI_02&Col01\8&1") == "046D:C52B" && Devices.Hardware(0x45E, 0xB13) == "045E:0B13");
    }

    private static DeviceBattery Bt(string address, int? percent, string name = "Mouse", DeviceKind kind = DeviceKind.Mouse) =>
        new("bt:" + address, name, kind, DeviceSource.Bluetooth, percent) { Address = address };

    private static bool Nearly(TimeSpan actual, TimeSpan expected) => Math.Abs((actual - expected).TotalSeconds) < 1;

    // Observe on TickEvery so recognized time accrues the same way the app's pace timer does.
    private static void Watch(DeviceBatteryPace pace, DeviceBattery device, DateTimeOffset from, DateTimeOffset to)
    {
        for (var at = from; ; )
        {
            pace.Observe([device], at);
            if (at >= to) break;
            var next = at + DeviceBatteryPace.TickEvery;
            at = next < to ? next : to;
        }
    }

    private static void Roster(Action<string, bool> check)
    {
        var roster = new DeviceRoster();
        var initial = roster.Set(DeviceSource.Bluetooth, [Bt("AA", 50), Bt("BB", null, "Buds", DeviceKind.Earbuds)]);
        var sameAgain = !roster.Set(DeviceSource.Bluetooth, [Bt("AA", 50), Bt("BB", null, "Buds", DeviceKind.Earbuds)]);
        var before = roster.All;
        var levelChanged = roster.Set(DeviceSource.Bluetooth, [Bt("AA", 48), Bt("BB", null, "Buds", DeviceKind.Earbuds)])
            && !ReferenceEquals(before, roster.All) && roster.All.Single(d => d.Key == "bt:AA").Percent == 48
            && roster.Set(DeviceSource.Bluetooth, [Bt("AA", 48) with { Charging = true }, Bt("BB", null, "Buds", DeviceKind.Earbuds)])
            && roster.All.Single(d => d.Key == "bt:AA").Charging;
        check("Devices roster: populates, ignores identical updates, and emits a new list on level or charging change",
            initial && sameAgain && levelChanged);

        roster.Set(DeviceSource.Bluetooth, [Bt("AA", 50), Bt("BB", null, "Buds", DeviceKind.Earbuds)]);
        roster.Set(DeviceSource.Gatt, [new DeviceBattery("bt:BB", "Buds", DeviceKind.Earbuds, DeviceSource.Gatt, 70) { Address = "BB" }]);
        roster.Set(DeviceSource.Logitech, [new DeviceBattery("hidpp:1", "MX Master 3", DeviceKind.Mouse, DeviceSource.Logitech, 85) { Address = "AA", Charging = true }]);
        var aa = roster.All.Single(d => d.Key == "bt:AA");
        check("Devices roster: GATT fills missing Bluetooth level and more exact vendor source wins while keeping Bluetooth key",
            roster.All.Count == 2 && roster.All.Single(d => d.Key == "bt:BB").Percent == 70
            && aa.Source == DeviceSource.Logitech && aa.Percent == 85 && aa.Charging && aa.Name == "MX Master 3");

        roster.Set(DeviceSource.Gaming, [new DeviceBattery("gip:x", "Xbox", DeviceKind.Controller, DeviceSource.Gaming, 40) { Hardware = "045E:0B13" }]);
        roster.Set(DeviceSource.Bluetooth, [Bt("AA", 50), Bt("BB", null, "Buds", DeviceKind.Earbuds), Bt("CC", 100, "Xbox Wireless Controller", DeviceKind.Controller) with { Hardware = "045E:0B13" }]);
        check("Devices roster: Gaming+Bluetooth controller merges and ordering is by kind then name",
            roster.All.Count(d => d.Kind == DeviceKind.Controller) == 1
            && roster.All.Select(d => d.Kind).SequenceEqual([DeviceKind.Mouse, DeviceKind.Earbuds, DeviceKind.Controller]));
        roster.Set(DeviceSource.Logitech, []);
        check("Devices roster: emptying one source restores fallback source",
            roster.All.Single(d => d.Key == "bt:AA").Source == DeviceSource.Bluetooth);

        var two = DeviceRoster.Merge([
            new DeviceBattery("ps:1", "DualSense", DeviceKind.Controller, DeviceSource.Sony, 40) { Hardware = "054C:0CE6" },
            new DeviceBattery("ps:2", "DualSense", DeviceKind.Controller, DeviceSource.Sony, 90) { Hardware = "054C:0CE6" },
            Bt("X1", null, "DualSense Wireless Controller", DeviceKind.Controller) with { Hardware = "054C:0CE6" },
            Bt("X2", null, "DualSense Wireless Controller", DeviceKind.Controller) with { Hardware = "054C:0CE6" }]);
        var chain = DeviceRoster.Merge([Bt("AA", null), new DeviceBattery("logitech:1", "M", DeviceKind.Mouse, DeviceSource.Logitech, 50) { Address = "AA" },
            new DeviceBattery("logitech:1", "M", DeviceKind.Mouse, DeviceSource.Hid, 49)]);
        var charge = new DeviceBattery("hid:m", "M", DeviceKind.Mouse, DeviceSource.Hid, null) { Address = "AA", Charging = true };
        var parts = new DeviceBattery("bt:DD", "AirPods", DeviceKind.Earbuds, DeviceSource.Apple, 90)
            { Parts = [new(BatteryPart.Left, 80, false), new(BatteryPart.Right, 60, false), new(BatteryPart.Case, 10, false)] };
        check("Devices merge: identical dual controllers stay separate, chained sources merge, active HID charging pairs with BT level, earbuds lowest ignores case",
            two.Count == 4 && chain is [{ Key: "bt:AA", Percent: 50 }]
            && DeviceRoster.Merge([Bt("AA", 57), charge]) is [{ Percent: 57, Charging: true }]
            && DeviceRoster.Merge([Bt("AA", 57), charge with { Asleep = true }]) is [{ Percent: 57, Charging: false }]
            && parts.Lowest == 60 && Bt("EE", null).Lowest is null);
    }

    private static void Earlier(Action<string, bool> check)
    {
        var earlier = new List<DeviceBattery> { Bt("AA", 60), Bt("BB", 40, "Buds", DeviceKind.Earbuds), Bt("CC", null, "Pad", DeviceKind.Controller) };
        var beforeAny = DeviceRoster.WithEarlier([], earlier);
        var mixed = DeviceRoster.WithEarlier([Bt("AA", 58), Bt("BB", null, "Buds", DeviceKind.Earbuds)], earlier);
        var ordered = DeviceRoster.WithEarlier([Bt("DD", 90, "Keys", DeviceKind.Keyboard)], earlier);
        IReadOnlyList<DeviceBattery> now = [Bt("AA", 58)];
        check("Devices earlier: shows previous readings marked, replaces when live arrives, preserves order and marks Same diff",
            beforeAny.Count == 2 && beforeAny.All(d => d.Earlier) && beforeAny.Select(d => d.Key).SequenceEqual(["bt:AA", "bt:BB"])
            && mixed.Single(d => d.Key == "bt:AA") is { Percent: 58, Earlier: false }
            && mixed.Single(d => d.Key == "bt:BB") is { Percent: 40, Earlier: true }
            && ordered.Select(d => d.Kind).SequenceEqual([DeviceKind.Mouse, DeviceKind.Keyboard, DeviceKind.Earbuds])
            && ReferenceEquals(DeviceRoster.WithEarlier(now, []), now)
            && !Bt("AA", 60).Same(Bt("AA", 60) with { Earlier = true }));
    }

    private static void LevelsAndPace(Action<string, bool> check)
    {
        check("Devices levels & figures: critical/warning/normal thresholds, charging/null never low, figure clamping",
            Devices.Level(15, false, 25, 15) == MemoryLevel.Critical && Devices.Level(16, false, 25, 15) == MemoryLevel.Elevated
            && Devices.Level(25, false, 25, 15) == MemoryLevel.Elevated && Devices.Level(26, false, 25, 15) == MemoryLevel.Normal
            && Devices.Level(3, true, 25, 15) == MemoryLevel.Normal && Devices.Level(null, false, 25, 15) == MemoryLevel.Normal
            && Devices.Figure(42) == "42%" && Devices.Figure(null) == "—" && Devices.Figure(130) == "100%");

        var pace = new DeviceBatteryPace();
        var start = new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
        var mouse = Bt("AA", 80);
        pace.Observe([mouse], start);
        var oneSample = pace.Of(mouse, start) is { TimeLeft: null, TimeToFull: null } && pace.Status(mouse, start) is { Length: > 0 };
        Watch(pace, mouse with { Percent = 70 }, start.AddMinutes(2), start.AddMinutes(2));
        var shortSpan = pace.Of(mouse with { Percent = 70 }, start.AddMinutes(2)).TimeLeft is null;
        Watch(pace, mouse with { Percent = 70 }, start.AddMinutes(2), start.AddMinutes(10));
        pace.Observe([mouse with { Percent = 60 }], start.AddMinutes(10));
        var left = pace.Of(mouse with { Percent = 60 }, start.AddMinutes(10));
        // 20 % over 10 minutes of recognition -> 120 %/h -> 60 / 120 = 0.5 h.
        check("Devices pace: waits for sufficient span, then computes discharge time left",
            oneSample && shortSpan && left is { TimeLeft: var tl, TimeToFull: null } && tl == TimeSpan.FromMinutes(30)
            && pace.Status(mouse with { Percent = 60 }, start.AddMinutes(10)) is { } s && s.Contains("30", StringComparison.Ordinal));

        var charging = mouse with { Percent = 40, Charging = true };
        pace.Observe([charging], start.AddHours(1));
        // A mode change on a known device is not collecting; time-to-full waits for a charge slope.
        var freshCharge = pace.Of(charging, start.AddHours(1)) is { TimeLeft: null, TimeToFull: null } && pace.Status(charging, start.AddHours(1)) is null;
        Watch(pace, charging, start.AddHours(1), start.AddHours(1).AddMinutes(6));
        pace.Observe([charging with { Percent = 70 }], start.AddHours(1).AddMinutes(6));
        var full = pace.Of(charging with { Percent = 70 }, start.AddHours(1).AddMinutes(6));
        check("Devices pace: charge mode resets and computes time to full; stepped readings are never estimated",
            freshCharge && full is { TimeToFull: var ttf, TimeLeft: null } && ttf == TimeSpan.FromMinutes(6)
            && pace.Of(mouse with { Percent = 50, Accuracy = BatteryAccuracy.Steps }, start.AddHours(2)) is { TimeLeft: null, TimeToFull: null }
            && pace.Status(mouse with { Percent = 50, Accuracy = BatteryAccuracy.Steps }, start.AddHours(2)) is null);

        pace.Clear();
        var kept = new DeviceBatteryPace();
        kept.Observe([mouse], start);
        Watch(kept, mouse, start, start.AddMinutes(10));
        kept.Observe([mouse with { Percent = 60 }], start.AddMinutes(10));
        var roundTrip = DeviceBatteryPace.FromFile(kept.Serialize(), start.AddMinutes(10));
        var nulls = DeviceBatteryPace.FromFile("[null, {\"key\":\"bt:AA\",\"samples\":[null,{\"at\":\"2026-03-01T12:00:00+00:00\",\"percent\":80,\"charging\":false}]}]", start);
        check("Devices pace: clear resets, serialization round-trips cleanly, and null samples in file are skipped",
            pace.Of(mouse with { Percent = 60 }, start.AddMinutes(10)).TimeLeft is null
            && roundTrip.Of(mouse with { Percent = 60 }, start.AddMinutes(10)).TimeLeft == TimeSpan.FromMinutes(30) && !roundTrip.Dirty
            && nulls.Serialize().Contains("\"percent\": 80", StringComparison.Ordinal));

        // Saving must not move a device's slope base: the clock is stored beside the samples, and each sample keeps its own.
        var clocked = new DeviceBatteryPace();
        clocked.Observe([mouse], start);
        clocked.Serialize();
        Watch(clocked, mouse, start, start.AddHours(2));
        var unsaved = clocked.HasUnsavedTime && !clocked.Dirty;
        var saved = clocked.Serialize();
        var cleanAfterSave = !clocked.HasUnsavedTime && !clocked.Dirty;
        Watch(clocked, mouse, start.AddHours(2), start.AddHours(3));
        clocked.Observe([mouse with { Percent = 79 }], start.AddHours(3));
        // 1 % over 3 hours of recognition -> 79 / (1 / 3) = 237 h.
        var sameBase = clocked.Of(mouse with { Percent = 79 }, start.AddHours(3)).TimeLeft is { } sameLeft && Nearly(sameLeft, TimeSpan.FromHours(237));
        // A restart keeps the time accrued while the percent stayed the same.
        var restarted = DeviceBatteryPace.FromFile(saved, start.AddHours(2));
        Watch(restarted, mouse, start.AddHours(2), start.AddHours(2).AddMinutes(20));
        restarted.Observe([mouse with { Percent = 79 }], start.AddHours(2).AddMinutes(20));
        var restartLeft = restarted.Of(mouse with { Percent = 79 }, start.AddHours(2).AddMinutes(20)).TimeLeft is { } rl && Nearly(rl, TimeSpan.FromHours(79 * (2 + 20 / 60.0)));
        check("Devices pace: unsaved recognized time is flagged, saving keeps each sample's clock, and a restart keeps accrued time",
            unsaved && cleanAfterSave && sameBase && restartLeft);

        // Turning estimates off must not let the time until they are turned on again count.
        var paused = new DeviceBatteryPace();
        paused.Observe([mouse], start);
        Watch(paused, mouse, start, start.AddMinutes(10));
        paused.Pause();
        Watch(paused, mouse, start.AddMinutes(11), start.AddMinutes(16));
        paused.Observe([mouse with { Percent = 70 }], start.AddMinutes(16));
        // 10 % over 15 minutes of recognition (the minute after the pause does not count) -> 40 %/h -> 70 / 40 h = 105 min.
        check("Devices pace: pause drops the last-seen time but keeps the readings",
            paused.Of(mouse with { Percent = 70 }, start.AddMinutes(16)).TimeLeft is { } pl && Nearly(pl, TimeSpan.FromMinutes(105)));

        // A drop that happens while the device is away has no recognized time: the slope starts at the sample after the return.
        var away = new DeviceBatteryPace();
        away.Observe([mouse], start);
        Watch(away, mouse, start, start.AddHours(1));
        away.Observe([mouse with { Percent = 60 }], start.AddHours(15));
        var awayCollecting = away.Of(mouse with { Percent = 60 }, start.AddHours(15)) is { TimeLeft: null, TimeToFull: null }
            && away.Status(mouse with { Percent = 60 }, start.AddHours(15)) is { Length: > 0 };
        Watch(away, mouse with { Percent = 60 }, start.AddHours(15), start.AddHours(15).AddMinutes(10));
        away.Observe([mouse with { Percent = 50 }], start.AddHours(15).AddMinutes(10));
        // 10 % over 10 minutes after the return -> 60 %/h -> 50 / 60 h, not a slope back to the 80 % before the gap.
        var awayLeft = away.Of(mouse with { Percent = 50 }, start.AddHours(15).AddMinutes(10)).TimeLeft is { } al && Nearly(al, TimeSpan.FromMinutes(50));
        var awayAgain = DeviceBatteryPace.FromFile(away.Serialize(), start.AddHours(15).AddMinutes(10));
        var awayKept = awayAgain.Of(mouse with { Percent = 50 }, start.AddHours(15).AddMinutes(10)).TimeLeft is { } ak && Nearly(ak, TimeSpan.FromMinutes(50));
        // A known device keeps its last estimate across the same return.
        var known = new DeviceBatteryPace();
        known.Observe([mouse], start);
        Watch(known, mouse, start, start.AddMinutes(10));
        known.Observe([mouse with { Percent = 60 }], start.AddMinutes(10));
        Watch(known, mouse with { Percent = 60 }, start.AddMinutes(10), start.AddMinutes(20));
        known.Observe([mouse with { Percent = 40 }], start.AddHours(12));
        var keptEstimate = known.Of(mouse with { Percent = 40 }, start.AddHours(12)).TimeLeft is not null;
        check("Devices pace: a drop while the device was away starts a new slope, and a known device keeps its last estimate",
            awayCollecting && awayLeft && awayKept && keptEstimate);

        // Regressions (c31b4422): case recharge / unreported cable charge resets slope, multi-day discharge estimates, full/slow stop collecting.
        var buds = new DeviceBatteryPace();
        var earbuds = Bt("BB", 70, "Buds", DeviceKind.Earbuds);
        buds.Observe([earbuds], start);
        buds.Observe([earbuds with { Percent = 95 }], start.AddHours(3));
        Watch(buds, earbuds with { Percent = 95 }, start.AddHours(3), start.AddHours(3.5));
        buds.Observe([earbuds with { Percent = 90 }], start.AddHours(3.5));

        var cable = new DeviceBatteryPace();
        cable.Observe([mouse with { Percent = 20 }], start);
        cable.Observe([mouse with { Percent = 100 }], start.AddHours(1));
        Watch(cable, mouse with { Percent = 100 }, start.AddHours(1), start.AddHours(2));
        cable.Observe([mouse with { Percent = 95 }], start.AddHours(2));

        var keyboard = new DeviceBatteryPace();
        keyboard.Observe([mouse with { Percent = 80 }], start);
        for (int i = 1; i <= 10; i++)
        {
            Watch(keyboard, mouse with { Percent = 80 - (i - 1) }, start.AddHours(2 * (i - 1)), start.AddHours(2 * i));
            keyboard.Observe([mouse with { Percent = 80 - i }], start.AddHours(2 * i));
        }

        var plugged = new DeviceBatteryPace();
        var full100 = mouse with { Percent = 100, Charging = true };
        plugged.Observe([full100], start);

        var slow = new DeviceBatteryPace();
        slow.Observe([mouse with { Percent = 51 }], start);
        Watch(slow, mouse with { Percent = 51 }, start, start.AddHours(30));
        slow.Observe([mouse with { Percent = 50 }], start.AddHours(30));

        check("Devices pace: unseen recharge restarts slope, multi-day devices estimate, and full or overly slow slopes stop collecting",
            buds.Of(earbuds with { Percent = 90 }, start.AddHours(3.5)).TimeLeft is { } budsLeft && Nearly(budsLeft, TimeSpan.FromHours(9))
            && cable.Of(mouse with { Percent = 95 }, start.AddHours(2)).TimeLeft is { } cableLeft && Nearly(cableLeft, TimeSpan.FromHours(19))
            && keyboard.Of(mouse with { Percent = 70 }, start.AddHours(20)).TimeLeft is { } keyLeft && Nearly(keyLeft, TimeSpan.FromHours(140))
            && plugged.Status(full100, start.AddHours(1)) is null
            && slow.Status(mouse with { Percent = 50 }, start.AddHours(30)) is null
            && new DeviceBatteryPace().Status(mouse with { Percent = 50 }, start) is { Length: > 0 });

        // Away overnight does not count; only the hour BrimDeck kept seeing the headset does.
        var idle = new DeviceBatteryPace();
        var headset = Bt("CC", 60, "Headset", DeviceKind.Headphones);
        idle.Observe([headset], start);
        idle.Observe([headset with { Percent = 55 }], start.AddHours(14));
        Watch(idle, headset with { Percent = 55 }, start.AddHours(14), start.AddHours(15));
        idle.Observe([headset with { Percent = 50 }], start.AddHours(15));
        var afterIdle = idle.Of(headset with { Percent = 50 }, start.AddHours(15));
        check("Devices pace: time away from BrimDeck does not count",
            afterIdle.TimeLeft is { } sessionLeft && Math.Abs(sessionLeft.TotalHours - 10) < 0.05);

        // A reconnect bump starts a new slope; only recognition after the bump counts.
        var bump = new DeviceBatteryPace();
        bump.Observe([headset], start);
        bump.Observe([headset with { Percent = 40 }], start.AddHours(20));
        bump.Observe([headset with { Percent = 45 }], start.AddHours(20).AddMinutes(5));
        Watch(bump, headset with { Percent = 45 }, start.AddHours(20).AddMinutes(5), start.AddHours(22));
        bump.Observe([headset with { Percent = 35 }], start.AddHours(22));
        var afterBump = bump.Of(headset with { Percent = 35 }, start.AddHours(22));
        check("Devices pace: a reverse bump starts a fresh session slope",
            afterBump.TimeLeft is { } bumpLeft && bumpLeft < TimeSpan.FromHours(12) && bumpLeft > TimeSpan.FromHours(5));

        // Device gone from the list does not accrue; heartbeats while present do, even across a slow mouse.
        var sparse = new DeviceBatteryPace();
        sparse.Observe([mouse with { Percent = 70 }], start);
        Watch(sparse, mouse with { Percent = 70 }, start, start.AddHours(3));
        sparse.Observe([mouse with { Percent = 69 }], start.AddHours(3));
        // Gap with the device absent (empty observes) must not count.
        for (var at = start.AddHours(3).AddMinutes(30); at <= start.AddHours(20); at += DeviceBatteryPace.TickEvery)
            sparse.Observe([], at);
        Watch(sparse, mouse with { Percent = 69 }, start.AddHours(20), start.AddHours(23));
        sparse.Observe([mouse with { Percent = 68 }], start.AddHours(23));
        var sparseLeft = sparse.Of(mouse with { Percent = 68 }, start.AddHours(23));
        // 2 % over 6 h recognized -> about 204 h left at 68 % (absence between the drops does not count).
        check("Devices pace: only recognized time counts for a slow mouse",
            sparseLeft.TimeLeft is { } mouseLeft && Math.Abs(mouseLeft.TotalHours - 204) < 2);

        // A new device collects; after a slope, a reconnect or a bump keeps the last estimate until the new slope is ready.
        var hold = new DeviceBatteryPace();
        hold.Observe([mouse], start);
        var newDevice = hold.Status(mouse, start) == Loc.T("正在收集电量数据…", "Collecting battery data…")
            && hold.Of(mouse, start) is { TimeLeft: null, TimeToFull: null };
        Watch(hold, mouse, start, start.AddMinutes(10));
        hold.Observe([mouse with { Percent = 60 }], start.AddMinutes(10));
        hold.Observe([mouse with { Percent = 58 }], start.AddHours(14));
        var afterReconnect = hold.Of(mouse with { Percent = 58 }, start.AddHours(14));
        hold.Observe([mouse with { Percent = 65 }], start.AddHours(14).AddMinutes(5));
        var afterHoldBump = hold.Of(mouse with { Percent = 65 }, start.AddHours(14).AddMinutes(5));
        // 20 % / 10 min → 120 %/h; 58 % ≈ 29 min, 65 % ≈ 32.5 min.
        check("Devices pace: a new device collects, a reconnect keeps the last estimate",
            newDevice
            && afterReconnect.TimeLeft is { } heldLeft && Nearly(heldLeft, TimeSpan.FromMinutes(29)) && afterReconnect.TimeToFull is null
            && hold.Status(mouse with { Percent = 58 }, start.AddHours(14)) is { } heldStatus && heldStatus.Contains("29", StringComparison.Ordinal)
            && afterHoldBump.TimeLeft is { } bumpHeld && Nearly(bumpHeld, TimeSpan.FromMinutes(32.5))
            && hold.Status(mouse with { Percent = 65 }, start.AddHours(14).AddMinutes(5)) is { } bumpStatus && !bumpStatus.Contains("收集", StringComparison.Ordinal));
        hold.Clear();
        hold.Observe([mouse], start.AddHours(15));
        check("Devices pace: clearing readings starts collecting again",
            hold.Of(mouse, start.AddHours(15)) is { TimeLeft: null, TimeToFull: null }
            && hold.Status(mouse, start.AddHours(15)) == Loc.T("正在收集电量数据…", "Collecting battery data…"));
    }
}
