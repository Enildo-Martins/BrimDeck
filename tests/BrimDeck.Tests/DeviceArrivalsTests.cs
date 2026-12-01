using BrimDeck.Core;

// The devices' notices (DeviceArrivals): which list changes tell that a device connected, charged or ran low.
static class DeviceArrivalsTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
    private static DeviceBattery Mouse(int? percent, bool charging = false) => new("bt:AABBCCDDEEFF", "MX Master", DeviceKind.Mouse, DeviceSource.Bluetooth, percent) { Charging = charging };
    private static DeviceBattery Keys(int? percent) => new("hid:keys", "Keys", DeviceKind.Keyboard, DeviceSource.Hid, percent);

    public static void Run(Action<string, bool> check)
    {
        var arrivals = new DeviceArrivals();
        check("Device notices: nothing before the readings settle", arrivals.Observe([Mouse(50)], false, Start).Count == 0);
        check("Device notices: the first settled list is what was there", arrivals.Observe([Mouse(50)], true, Start).Count == 0);
        var joined = arrivals.Observe([Mouse(50), Keys(70)], true, Start.AddSeconds(5));
        check("Device notices: a device that appears connected", joined is [{ Kind: DeviceEventKind.Connected, Device.Key: "hid:keys" }]);
        check("Device notices: one that left under Rejoin ago and came back does not tell",
            arrivals.Observe([Mouse(50)], true, Start.AddSeconds(10)).Count == 0 && arrivals.Observe([Mouse(50), Keys(70)], true, Start.AddSeconds(12)).Count == 0);
        arrivals.Observe([Mouse(50)], true, Start.AddSeconds(20));
        check("Device notices: one that left Rejoin ago or more and came back tells",
            arrivals.Observe([Mouse(50), Keys(70)], true, Start.AddSeconds(20) + DeviceArrivals.Rejoin).Count == 1);
        var later = Start.AddMinutes(5);
        check("Device notices: charging under the mark tells nothing", arrivals.Observe([Mouse(75, true), Keys(70)], true, later).Count == 0);
        var charged = arrivals.Observe([Mouse(80, true), Keys(70)], true, later.AddMinutes(1));
        check("Device notices: charging that reaches the mark tells once", charged is [{ Kind: DeviceEventKind.Charged, Device.Percent: 80 }]
            && arrivals.Observe([Mouse(85, true), Keys(70)], true, later.AddMinutes(2)).Count == 0);
        check("Device notices: a rise without charging tells nothing",
            arrivals.Observe([Mouse(70), Keys(70)], true, later.AddMinutes(3)).Count == 0 && arrivals.Observe([Mouse(90), Keys(70)], true, later.AddMinutes(4)).Count == 0);
        check("Device notices: a missing reading in between is not a rise",
            arrivals.Observe([Mouse(null, true), Keys(70)], true, later.AddMinutes(5)).Count == 0 && arrivals.Observe([Mouse(95, true), Keys(70)], true, later.AddMinutes(6)).Count == 0);
        var low = arrivals.Observe([Mouse(95), Keys(20)], true, later.AddMinutes(7));
        check("Device notices: falling to the low mark on the battery tells once", low is [{ Kind: DeviceEventKind.Low, Device.Key: "hid:keys" }]
            && arrivals.Observe([Mouse(95), Keys(15)], true, later.AddMinutes(8)).Count == 0);
        check("Device notices: low again only after being over the mark",
            arrivals.Observe([Mouse(95), Keys(40)], true, later.AddMinutes(9)).Count == 0 && arrivals.Observe([Mouse(95), Keys(18)], true, later.AddMinutes(10)).Count == 1);
        check("Device notices: a charging device under the low mark tells nothing",
            arrivals.Observe([Mouse(30, true), Keys(18)], true, later.AddMinutes(11)).Count == 0 && arrivals.Observe([Mouse(20, true), Keys(18)], true, later.AddMinutes(12)).Count == 0);
        var earbuds = new DeviceBattery("bt:112233445566", "Buds", DeviceKind.Earbuds, DeviceSource.Bluetooth, null)
            { Parts = [new(BatteryPart.Left, 78, true), new(BatteryPart.Right, 79, true), new(BatteryPart.Case, 40, false)] };
        arrivals.Observe([earbuds], true, later.AddMinutes(20));
        var full = earbuds with { Parts = [new(BatteryPart.Left, 80, true), new(BatteryPart.Right, 81, true), new(BatteryPart.Case, 40, false)] };
        check("Device notices: earbuds charge by their lowest bud", arrivals.Observe([full], true, later.AddMinutes(21)) is [{ Kind: DeviceEventKind.Charged }]);
        check("Device notices: devices that reconnect together each tell (the computer woke)",
            arrivals.Observe([full, Keys(70), Mouse(50)], true, later.AddMinutes(30)) is [{ Kind: DeviceEventKind.Connected }, { Kind: DeviceEventKind.Connected }]);
        check("Device notices: an earlier reading is not a device", arrivals.Observe([full, Keys(70), Mouse(50), Mouse(50) with { Key = "x", Earlier = true }], true, later.AddMinutes(31)).Count == 0);
        check("Device notices: an unsettled list starts over",
            arrivals.Observe([], false, later.AddMinutes(32)).Count == 0 && arrivals.Observe([full, Keys(70), Mouse(50)], true, later.AddMinutes(33)).Count == 0);
    }
}
