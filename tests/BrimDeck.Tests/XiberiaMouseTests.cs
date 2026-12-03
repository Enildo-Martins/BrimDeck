using BrimDeck.Core;
using static BrandFamilyTests;

// XIBERIA / CROCIRIS mouse families (src/BrimDeck.Core/Brands/Xiberia.cs): ds-mouse-hid (X7 / X7 Pro Max / X7 Ultra Max /
// X7S / Z7 / M7) and iton-mouse-hid / legacy-ex02 (EX02 / EX02 PRO), plus isolation from headsets and shared 0x3554 devices.
static class XiberiaMouseTests
{
    private static byte[] Pad(int length, params byte[] head) => BrandFamilies.Frame(length, head);
    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", ""));

    public static void Run(Action<string, bool> check)
    {
        DsMouseCollections(check);
        DsMouseProtocol(check);
        DsMouseIdentify(check);
        ItonEx02Collections(check);
        ItonEx02Protocol(check);
        HeadsetAndLimits(check);
    }

    private static void DsMouseCollections(Action<string, bool> check)
    {
        var x7Receiver = Shape(0x36F9, 0xAA20, 0xFF0A, 1, 3, input: 65, output: 65, outputIds: [0x00], name: "X7 Receiver 8K");
        var x7ProMax = Shape(0x36F9, 0xAA23, 0xFF0A, 1, 3, input: 65, output: 65, outputIds: [0x00], name: "X7 Pro Max Gaming Mouse");
        var dsReceiver = Shape(0x36F9, 0xAA22, 0x0AFF, 0x0100, 3, input: 65, output: 65, outputIds: [0x00], name: "DS Receiver");
        var futureXiberia = Shape(0x36F9, 0xAA99, 0xFF0A, 1, 3, input: 65, output: 65, outputIds: [0x00], name: "X9 Gaming Mouse");
        var m7Cable = Shape(0x3554, 0x1111, 0xFF0A, 1, 3, input: 65, output: 65, outputIds: [0x00], name: "M7 Gaming Mouse");
        var m7Receiver = Shape(0x3554, 0x1112, 0xFF0A, 1, 3, input: 65, output: 65, outputIds: [0x00], name: "M7 Receiver");

        check("XIBERIA ds-mouse-hid: any 0x36F9 mouse (including X7 Pro Max, shared receivers, swapped page and future PIDs) plus M7 (3554:1111/1112) take xiberia.ds-mouse",
            new[] { x7Receiver, x7ProMax, dsReceiver, futureXiberia, m7Cable, m7Receiver }.All(s =>
                BrandFamilies.Find(s) is { Family: { Brand: "XIBERIA mouse", Prefix: "xiberia" } fam, Ways: [var way] }
                && way.Name == "xiberia.ds-mouse" && way.Transport == WayTransport.Output && !way.StripZero
                && fam.Kind(s) == DeviceKind.Mouse));

        check("XIBERIA ds-mouse-hid: DisplayName names dedicated wired/M7 models and leaves shared receivers and unknown future PIDs to their product string or Identify",
            BrandFamilies.Find(x7ProMax)!.Value.Family.DisplayName(x7ProMax) == "XIBERIA X7 Pro Max"
            && BrandFamilies.Find(m7Cable)!.Value.Family.DisplayName(m7Cable) == "XIBERIA M7"
            && BrandFamilies.Find(m7Receiver)!.Value.Family.DisplayName(m7Receiver) == "XIBERIA M7"
            && BrandFamilies.Find(x7Receiver)!.Value.Family.DisplayName(x7Receiver) is null
            && BrandFamilies.Find(dsReceiver)!.Value.Family.DisplayName(dsReceiver) is null
            && BrandFamilies.Find(futureXiberia)!.Value.Family.DisplayName(futureXiberia) is null);

        check("XIBERIA ds-mouse-hid: rejects short reports, other pages/usages, missing report 0, standard collections, and other 0x3554 products",
            BrandFamilies.Find(x7ProMax with { InputLength = 64 }) is null
            && BrandFamilies.Find(x7ProMax with { OutputLength = 64 }) is null
            && BrandFamilies.Find(x7ProMax with { UsagePage = 0xFF00 }) is null
            && BrandFamilies.Find(x7ProMax with { Usage = 2 }) is null
            && BrandFamilies.Find(x7ProMax with { UsagePage = 0x0001, Usage = 2 }) is null
            && BrandFamilies.Find(x7ProMax with { OutputIds = new HashSet<byte> { 0x01 } }) is { Ways.Count: 0 }
            && BrandFamilies.Find(m7Cable with { Product = 0x1113 }) is null
            && BrandFamilies.Find(m7Cable with { Product = 0xF58A }) is null
            && BrandFamilies.Find(m7Cable with { Vendor = 0x1915 }) is null);
    }

    private static void DsMouseProtocol(Action<string, bool> check)
    {
        var req = Xiberia.DsRequest();
        check("XIBERIA ds-mouse-hid: request is 65 bytes 00 AA 12 00 00 followed by zeros",
            req.Length == 65 && req[..5].SequenceEqual(Hex("00 AA 12 00 00")) && req[5..].All(b => b == 0));

        // 00 55 12 <len=0x1A> <result=00> <charging> <percent> <full> <mode|channel> <wirelessConnected>
        var wireless85 = Pad(65, Hex("00 55 12 1A 00 00 55 00 01 01"));
        var wiredCharging60 = Pad(65, Hex("00 55 12 1A 00 01 3C 00 00 00"));
        var wiredFull = Pad(65, Hex("00 55 12 1A 00 01 64 01 00 00"));
        var fullZeroByte = Pad(65, Hex("00 55 12 1A 00 01 00 01 00 00"));
        var receiverAsleep = Pad(65, Hex("00 55 12 1A 00 00 32 00 01 00"));
        var receiverAsleepZero = Pad(65, Hex("00 55 12 1A 00 00 00 00 21 00"));
        var voltideDocStyle = Pad(65, Hex("00 55 12 00 00 01 4B"));
        var unsolicitedPush = Pad(65, Hex("00 55 12 1A 01 00 50 00 01 01"));

        check("XIBERIA ds-mouse-hid: parses wireless level, wired charging, full, Voltide zero-len format, unsolicited push, and receiver asleep",
            Xiberia.DsBattery(wireless85) == new BatteryRead(85)
            && Xiberia.DsBattery(wiredCharging60) == new BatteryRead(60, true)
            && Xiberia.DsBattery(wiredFull) == new BatteryRead(100, true)
            && Xiberia.DsBattery(fullZeroByte) == new BatteryRead(100, true)
            && Xiberia.DsBattery(voltideDocStyle) == new BatteryRead(75, true)
            && Xiberia.DsBattery(unsolicitedPush) == new BatteryRead(80)
            && Xiberia.DsBattery(receiverAsleep) == new BatteryRead(null, Asleep: true)
            && Xiberia.DsBattery(receiverAsleepZero) == new BatteryRead(null, Asleep: true));

        check("XIBERIA ds-mouse-hid: rejects request echo, result 0xFF error, wrong command, 0% not full, >100%, bad payload length, and short frames",
            Xiberia.DsBattery(req) is null
            && Xiberia.DsBattery(Pad(65, Hex("00 55 12 1A FF 00 55 00 01 01"))) is null
            && Xiberia.DsBattery(Pad(65, Hex("00 55 14 05 00 01 F9 36 23 AA"))) is null
            && Xiberia.DsBattery(Pad(65, Hex("00 55 12 1A 00 00 00 00 00 00"))) is null
            && Xiberia.DsBattery(Pad(65, Hex("00 55 12 1A 00 00 65 00 01 01"))) is null
            && Xiberia.DsBattery(Pad(65, Hex("00 55 12 01 00 00 55"))) is null
            && Xiberia.DsBattery(Pad(65, Hex("00 55 12 40 00 00 55"))) is null
            && Xiberia.DsBattery(Hex("00 55 12 02 00 00")) is null);
    }

    private static void DsMouseIdentify(Action<string, bool> check)
    {
        var x7Receiver = Shape(0x36F9, 0xAA20, 0xFF0A, 1, 3, input: 65, output: 65, outputIds: [0x00]);
        var dsReceiver = Shape(0x36F9, 0xAA22, 0xFF0A, 1, 3, input: 65, output: 65, outputIds: [0x00]);
        var x7ProMax = Shape(0x36F9, 0xAA23, 0xFF0A, 1, 3, input: 65, output: 65, outputIds: [0x00]);

        var wayAa20 = BrandFamilies.Find(x7Receiver)!.Value.Ways.Single();
        var wayAa22 = BrandFamilies.Find(dsReceiver)!.Value.Ways.Single();
        var wayWired = BrandFamilies.Find(x7ProMax)!.Value.Ways.Single();
        var idReq = Xiberia.DsDongleStatusRequest();

        check("XIBERIA ds-mouse-hid Identify: attached only to shared receivers (AA20, AA22), with 65-byte 00 AA 14 00 00 request",
            idReq.Length == 65 && idReq[..5].SequenceEqual(Hex("00 AA 14 00 00")) && idReq[5..].All(b => b == 0)
            && wayAa20.Identify is not null && wayAa20.Identify.SequenceEqual(idReq) && wayAa20.Identity is not null
            && wayAa22.Identify is not null && wayAa22.Identity is not null
            && wayWired.Identify is null && wayWired.Identity is null);

        check("XIBERIA ds-mouse-hid Identify: resolves paired X7 Pro Max, X7 Ultra Max, Z7 Pro Max, and stops on unpaired or unknown PID while ignoring other commands",
            Xiberia.DsPairedModel(Pad(65, Hex("00 55 14 05 00 01 F9 36 23 AA"))) == "XIBERIA X7 Pro Max"
            && Xiberia.DsPairedModel(Pad(65, Hex("00 55 14 05 00 01 F9 36 25 AA"))) == "XIBERIA X7 Ultra Max"
            && Xiberia.DsPairedModel(Pad(65, Hex("00 55 14 05 00 01 F9 36 10 AA"))) == "XIBERIA X7"
            && Xiberia.DsPairedModel(Pad(65, Hex("00 55 14 05 00 01 F9 36 21 AA"))) == "XIBERIA X7S Ultra Max"
            && Xiberia.DsPairedModel(Pad(65, Hex("00 55 14 05 00 01 F9 36 27 AA"))) == "XIBERIA Z7 Pro Max"
            && Xiberia.DsPairedModel(Pad(65, Hex("00 55 14 05 00 01 F9 36 28 AA"))) == "XIBERIA Z7 Ultra Max"
            && Xiberia.DsPairedModel(Pad(65, Hex("00 55 14 05 00 00 F9 36 23 AA"))) == ""
            && Xiberia.DsPairedModel(Pad(65, Hex("00 55 14 05 00 01 F9 36 99 AA"))) == ""
            && Xiberia.DsPairedModel(Pad(65, Hex("00 55 14 05 00 01 FF FF FF FF"))) == ""
            && Xiberia.DsPairedModel(Pad(65, Hex("00 55 12 1A 00 00 55 00 01 01"))) is null
            && Xiberia.DsPairedModel(Pad(65, Hex("00 55 14 05 FF 01 F9 36 23 AA"))) is null
            && Xiberia.DsPairedModel(Pad(65, Hex("00 55 14 04 00 01 F9 36 23"))) is null);
    }

    private static void ItonEx02Collections(Action<string, bool> check)
    {
        var ex02Pro = Shape(0x36F9, 0xAA02, 0xFFA0, 2, input: 64, output: 64, outputIds: [0xA0]);
        var ex02Wired = Shape(0x36F9, 0xAA05, 0xA0FF, 0x0200, input: 33, output: 33, outputIds: [0xA0]);
        var ex02Receiver = Shape(0x36F9, 0xAA09, 0xFFA0, 2, input: 64, output: 64, outputIds: [0xA0]);
        var futureIton = Shape(0x36F9, 0xAA30, 0xFFA0, 2, input: 64, output: 64, outputIds: [0xA0]);

        check("XIBERIA iton/EX02: any 0x36F9 collection on 0xFFA0 / 2 (>=33B, report 0xA0) takes xiberia.iton-battery then xiberia.ex02-info",
            new[] { ex02Pro, ex02Wired, ex02Receiver, futureIton }.All(s =>
                BrandFamilies.Find(s) is { Family: { Brand: "XIBERIA mouse", Prefix: "xiberia" } fam, Ways: var ways }
                && ways.Select(w => w.Name).SequenceEqual(["xiberia.iton-battery", "xiberia.ex02-info"])
                && fam.Kind(s) == DeviceKind.Mouse));

        check("XIBERIA iton/EX02: DisplayName names EX02 PRO and EX02 wired, and leaves shared receivers (AA06, AA09) to product string",
            BrandFamilies.Find(ex02Pro)!.Value.Family.DisplayName(ex02Pro) == "XIBERIA EX02 PRO"
            && BrandFamilies.Find(ex02Wired)!.Value.Family.DisplayName(ex02Wired) == "XIBERIA EX02"
            && BrandFamilies.Find(ex02Receiver)!.Value.Family.DisplayName(ex02Receiver) is null);

        check("XIBERIA iton/EX02: rejects short reports, other usages/pages, missing report 0xA0, and non-Xiberia vendors",
            BrandFamilies.Find(ex02Pro with { InputLength = 32 }) is null
            && BrandFamilies.Find(ex02Pro with { OutputLength = 32 }) is null
            && BrandFamilies.Find(ex02Pro with { Usage = 1 }) is null
            && BrandFamilies.Find(ex02Pro with { UsagePage = 0x0001, Usage = 2 }) is null
            && BrandFamilies.Find(ex02Pro with { OutputIds = new HashSet<byte> { 0x00 } }) is { Ways.Count: 0 }
            && BrandFamilies.Find(ex02Pro with { Vendor = 0x369B }) is not { Family.Brand: "XIBERIA mouse" });
    }

    private static void ItonEx02Protocol(Action<string, bool> check)
    {
        var batReq = Xiberia.ItonBatteryRequest();
        var infoReq = Xiberia.Ex02InfoRequest();
        check("XIBERIA iton/EX02: requests are 33 bytes A0 02 25 and A0 02 followed by zeros",
            batReq.Length == 33 && batReq[..3].SequenceEqual(Hex("A0 02 25")) && batReq[3..].All(b => b == 0)
            && infoReq.Length == 33 && infoReq[..2].SequenceEqual(Hex("A0 02")) && infoReq[2..].All(b => b == 0));

        var flatReply = Pad(33, Hex("A1 02 25 4E"));
        var tlvWithFf = Pad(64, Hex("A1 02 FF 02 04 04 00 01 00 02 02 11 04 F9 36 02 AA 02 25 01 50 02 26 01 01"));
        var tlvNoFf = Pad(64, Hex("A1 02 02 04 02 01 02 02 25 01 4B 02 26 01 01"));
        // Thunderobot lengthless TLV (02 04 <2B> 02 11 <4B> 02 25 <1B>) must be rejected by Xiberia's length-prefixed parser.
        var thunderobotNoLen = Pad(64, Hex("A1 02 04 01 11 02 11 E3 01 9B 36 02 13 31 32 33 34 35 36 02 25 23 02 26 01"));
        var duplicateBattery = Pad(64, Hex("A1 02 FF 02 25 01 50 02 25 01 50"));
        var trailingGarbage = Pad(64, Hex("A1 02 FF 02 25 01 50 00 01"));
        var truncatedTlv = Hex("A1 02 FF 02 25 02 50");

        check("XIBERIA iton-battery: parses flat A1 02 25 <pct> and A1 02 FF length-prefixed TLV; rejects echo, 0%, >100%, lengthless TLV, duplicates, and malformed frames",
            Xiberia.ItonBattery(flatReply) == new BatteryRead(78)
            && Xiberia.ItonBattery(tlvWithFf) == new BatteryRead(80)
            && Xiberia.ItonBattery(batReq) is null
            && Xiberia.ItonBattery(Pad(33, Hex("A1 02 25 00"))) is null
            && Xiberia.ItonBattery(Pad(33, Hex("A1 02 25 65"))) is null
            && Xiberia.ItonBattery(thunderobotNoLen) is null
            && Xiberia.ItonBattery(duplicateBattery) is null
            && Xiberia.ItonBattery(trailingGarbage) is null
            && Xiberia.ItonBattery(truncatedTlv) is null);

        check("XIBERIA ex02-info: parses length-prefixed TLV with or without 0xFF prefix; rejects flat reply, lengthless TLV, echo, and malformed frames",
            Xiberia.Ex02InfoBattery(tlvWithFf) == new BatteryRead(80)
            && Xiberia.Ex02InfoBattery(tlvNoFf) == new BatteryRead(75)
            && Xiberia.Ex02InfoBattery(flatReply) is null
            && Xiberia.Ex02InfoBattery(thunderobotNoLen) is null
            && Xiberia.Ex02InfoBattery(infoReq) is null
            && Xiberia.Ex02InfoBattery(Pad(64, Hex("A1 02 02 25 01 00"))) is null
            && Xiberia.Ex02InfoBattery(Pad(64, Hex("A1 02 02 25 00 50"))) is null
            && Xiberia.Ex02InfoBattery(duplicateBattery) is null
            && Xiberia.Ex02InfoBattery(trailingGarbage) is null);
    }

    private static void HeadsetAndLimits(Action<string, bool> check)
    {
        var headset = Shape(0x36F9, 0xF008, 0xFF90, 1, input: 64, output: 64, outputIds: [0x55]);
        check("XIBERIA headset family remains untouched and separate from mouse families",
            BrandFamilies.Find(headset) is { Family: { Brand: "XIBERIA" } fam, Ways: [var way] }
            && way.Name == "xiberia.battery" && fam.Kind(headset) == DeviceKind.Headphones
            && fam.StandAsideFor.SequenceEqual(["XIBERIA HUB.exe"]));

        var ways = new[]
        {
            Shape(0x36F9, 0xAA20, 0xFF0A, 1, input: 65, output: 65, outputIds: [0x00]),
            Shape(0x36F9, 0xAA02, 0xFFA0, 2, input: 64, output: 64, outputIds: [0xA0]),
        }.SelectMany(s => BrandFamilies.Find(s)!.Value.Ways).ToList();
        check("XIBERIA mouse reads stay within BrimDeck attempt and timeout limits",
            ways.Count == 3 && ways.All(w => w.Attempts is >= 1 and <= 2 && w.TimeoutMs <= 1000));
    }
}
