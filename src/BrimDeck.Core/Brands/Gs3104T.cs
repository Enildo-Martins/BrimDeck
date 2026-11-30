namespace BrimDeck.Core;

// GANSS GS3104T (the regular, non-Pro model) on its 2.4 GHz dongle: an OnMicro-platform receiver whose vendor control
// collection is usage page 0xFFB5, usage 0x01, report id 0xB5, 8-byte input and output reports (the report id included).
// It shares Apple's borrowed ids 05AC:024F with the Sonix-platform receivers SonixQuery reads (FF60:0061, 33-byte reports)
// and with Lofree's Flow Lite84 (FF02:0002, 17-byte reports); neither exposes an 0xFFB5 collection, and the FFB5 shape
// below is the OnMicro dongle's own descriptor fingerprint (byte-for-byte the same as Acer PopGo's OnMicro 32C2:0066
// dongle: ReportID 0xB5, Usage(0x02) 7x8 bit input and output, no feature reports), so the shape alone is a safe target.
//
// The read is an echo query: the output report [0xB5, 0x01, 0, 0, 0, 0, 0, 0] is answered on the interrupt-in reports as
// [0xB5, 0x01, flags, percent, d4, d5, d6, d7]. flags (byte 2) is always 1; the level is byte 3 (0x00-0x64); bytes 4-7 are
// a device-id tail this firmware keeps on every answer (identity and status answer with the same tail), not battery data
// (the Acer firmware carries the battery's millivolts there; this one does not — measured). No charge state exists on this
// channel. Nothing is answered while the keyboard is asleep (a timed-out read means that, never 0 %), which is why a level
// of 0 is taken as the asleep marker and left out (vigil-watt's rule for the same family), and why the read is spaced.
//
// Sources: ksanjeev284/acer-popgo-companion docs/PROTOCOL_MAP.md (the OnMicro 32C2:0066 command table: 0x01 level, 0x20
// identity, 0x04 status, 0x02 bank dump; the descriptor fingerprint; the asleep behaviour), evren-oct/vigil-watt's pct=0
// rule (facts only), and this machine's own measurements: kb-battery-bridge/tools/experiment-log-r4.md (2026-11-29: the
// identity, status, level and bank-dump answers byte for byte, on 05AC:024F dongle firmware "USB Dongle", level 0x38=56).
[BrandFamilies]
public static class Gs3104T
{
    public const int Vendor = 0x05AC, Product = 0x024F;
    public const int Page = 0xFFB5;

    // The level query: the output report, report id first, echoed back with the level in byte 3.
    public static byte[] Request() => new byte[] { 0xB5, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };

    // The answer: [0xB5, 0x01, flags, percent, ...]. Percent 0 is the asleep marker (the level the firmware caches while
    // the keyboard sleeps), over 100 does not happen; both go back as "no answer", never as a level. No charge bit.
    public static BatteryRead? Battery(byte[] report)
    {
        if (report.Length < 8 || report[0] != 0xB5 || report[1] != 0x01) return null;
        return report[3] is > 0 and <= 100 ? new BatteryRead(report[3]) : null;
    }

    // The OnMicro dongle's own collection: Apple's borrowed ids, but the vendor page, the usage and the two 8-byte report
    // lengths are the receiver's fingerprint, shared with no other 05AC:024F device this code reads. The interface is not
    // part of the guard: the fingerprint is distinctive alone, and the receiver may move (SonixQuery's interface-3 note).
    public static bool Takes(HidShape shape)
        => shape.Vendor == Vendor && shape.Product == Product && UsagePages.Is(shape.UsagePage, Page)
            && shape.Usage == 0x0001 && shape.InputLength == 8 && shape.OutputLength == 8;

    // Explicit arrays and named methods instead of collection expressions and lambdas: a collection expression
    // targeting IEnumerable<T> emits a private helper type (<>z__ReadOnlySingleElementList`1) and a lambda emits a
    // display class (<>c) with compiler-generated methods, all inside this assembly — any tool that copies the type
    // into another assembly would leave them behind and the copied type would fail at runtime. Named static methods
    // and plain arrays carry everything with the type itself.
    private static BrandWay Way() => new BrandWay("gs3104t.battery", WayTransport.Output, Request(), Battery)
    {
        TimeoutMs = 1000,
        // One query per read, no immediate second one: the receiver answers only while the keyboard is awake, and
        // when it is asleep the request simply times out — a retry inside the same pass would send the frame twice
        // within one MinIntervalMs window (CodeRabbit's note on PR #421).
        Attempts = 1,
        // The keyboard is asked at most once in half a minute; between, the last level stands (the link is a 2.4 GHz
        // one and the firmware caches the level anyway, so asking more often buys nothing).
        MinIntervalMs = 30_000,
    };

    private static BrandFamily Family() => new BrandFamily("GANSS GS3104T", Takes, WaysOf)
    { Kind = KindOf, Prefix = "gs3104t", DisplayName = DisplayNameOf };

    private static BrandWay[] WaysOf(HidShape _) => new BrandWay[] { Way() };
    private static DeviceKind? KindOf(HidShape _) => DeviceKind.Keyboard;
    private static string? DisplayNameOf(HidShape _) => "GS3104T (2.4G)";

    public static IEnumerable<BrandFamily> Families => new BrandFamily[] { Family() };
}
