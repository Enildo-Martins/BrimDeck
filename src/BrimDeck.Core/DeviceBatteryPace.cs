using System.Text.Json;

namespace BrimDeck.Core;

// Time left and time to full for a wireless device, worked out from how its percent moved while BrimDeck was reading it
// (DeviceBatteryPace). Null where there is not yet enough of a slope, or the reading is too coarse to trust.
public readonly record struct DeviceBatteryEstimate(TimeSpan? TimeLeft, TimeSpan? TimeToFull);

// Remembers recent charge readings per device while the setting is on, and turns a same-mode slope into an estimate. Fed from
// the devices' existing reports only: it never asks a device for anything further. Kept across runs in device-battery-pace.json
// (DeviceBatteryPaceStore), one file for every profile; turning the setting off keeps it, and only Clear in the settings erases it.
//
// Each Observe while the device is in the list adds the short gap since it was last seen (MaxAway) to its recognized time. Gaps
// longer than that (BrimDeck closed, devices not watched, or the device gone) do not count. Call Observe on a steady tick while
// estimates are on so stable percentages still accrue recognized time. A slope uses that recognized time when BrimDeck saw the
// device for at least ContinuousShare of the time between its two readings, and the elapsed time otherwise (SlopeHours).
public sealed class DeviceBatteryPace
{
    public const int MaxSamples = 48;
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(7);
    // A discharge that has barely moved is noise on a mouse that reports in whole percents; charging usually moves faster.
    public static readonly TimeSpan MinDischargeSpan = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan MinChargeSpan = TimeSpan.FromMinutes(2);
    // Keyboards and some mice last for weeks on a charge.
    public static readonly TimeSpan Longest = TimeSpan.FromDays(60);
    // How often the app should call Observe while estimates are on, so recognition keeps accruing between percent changes.
    public static readonly TimeSpan TickEvery = TimeSpan.FromSeconds(30);
    // Longer than this since the device was last seen: BrimDeck was away or the device left the list; do not count that gap.
    public static readonly TimeSpan MaxAway = TimeSpan.FromMinutes(2);
    // Older pace files have no activeHours; wall gaps up to this many hours are treated as recognized when loading them.
    private const double LegacyGapHours = 24;
    // Share of the elapsed time between two readings that BrimDeck must have seen the device for, for the slope to use seen time.
    public const double ContinuousShare = 0.5;
    // A 1 % bump from a reconnect or a coarse meter is noise; more than that starts a new slope.
    public const int ReverseSlackPercent = 1;

    private sealed class SampleRow
    {
        public DateTimeOffset At { get; set; }
        public int Percent { get; set; }
        public bool Charging { get; set; }
        // Null in files written before recognized-time tracking.
        public double? ActiveHours { get; set; }
    }
    private sealed class DeviceRow
    {
        public string Key { get; set; } = "";
        // The device's recognized-time clock when the file was written; each sample keeps the clock it was recorded at.
        // Null in files written before the clock was stored on its own.
        public double? ActiveHours { get; set; }
        public List<SampleRow> Samples { get; set; } = [];
    }

    private readonly record struct Sample(DateTimeOffset At, int Percent, bool Charging, double ActiveHours);

    private readonly Dictionary<string, List<Sample>> _series = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _lastSeen = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _activeHours = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    // Set when the kept samples changed; cleared by Serialize.
    public bool Dirty { get; private set; }

    // Set when recognized time has accrued since the last Serialize without a new sample. Not Dirty, so the tick does not write
    // for it, but a save on exit should (DeviceBatteryPaceStore.Finish).
    public bool HasUnsavedTime { get; private set; }

    // Drops every kept reading (Clear readings in the settings); DeviceBatteryPaceStore.Erase removes the file.
    public void Clear()
    {
        lock (_gate)
        {
            _series.Clear();
            _lastSeen.Clear();
            _activeHours.Clear();
            Dirty = false;
            HasUnsavedTime = false;
        }
    }

    // Estimates were turned off: the next Observe must not count the time in between. Readings and accrued time are kept.
    public void Pause()
    {
        lock (_gate) _lastSeen.Clear();
    }

    // Replaces what is kept with a file's contents (Start), trimmed to what is still worth keeping.
    public void Load(string? json, DateTimeOffset now)
    {
        lock (_gate)
        {
            _series.Clear();
            _lastSeen.Clear();
            _activeHours.Clear();
            foreach (var (key, (list, clock)) in Parse(json, now))
            {
                _series[key] = list;
                _activeHours[key] = Math.Max(clock, list[^1].ActiveHours);
            }
            Dirty = false;
            HasUnsavedTime = false;
        }
    }

    // Accrues recognized time for devices currently in the list, and records a sample when percent or charging changed.
    // Earlier / asleep / stepped readings are skipped. Call on each roster change and on TickEvery while estimates are on.
    public void Observe(IReadOnlyList<DeviceBattery> devices, DateTimeOffset now)
    {
        lock (_gate)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var device in devices)
            {
                if (!Eligible(device)) continue;
                string key = device.Key;
                seen.Add(key);
                int percent = Devices.Clamp(device.Lowest!.Value);
                bool charging = device.Charging;
                if (!_series.TryGetValue(key, out var list)) _series[key] = list = [];
                if (Trim(list, now)) Dirty = true;

                double active = _activeHours.TryGetValue(key, out var hours) ? hours : list.Count > 0 ? list[^1].ActiveHours : 0;
                double carried = active;
                if (_lastSeen.TryGetValue(key, out var lastSeen))
                {
                    var gap = now - lastSeen;
                    if (gap > TimeSpan.Zero && gap <= MaxAway) active += gap.TotalHours;
                }
                _lastSeen[key] = now;
                if (active > carried) HasUnsavedTime = true;
                _activeHours[key] = active;

                if (list.Count > 0)
                {
                    var last = list[^1];
                    if (last.Percent == percent && last.Charging == charging) continue;
                }
                list.Add(new Sample(now, percent, charging, active));
                if (list.Count > MaxSamples) list.RemoveRange(0, list.Count - MaxSamples);
                Dirty = true;
            }
            foreach (var key in _lastSeen.Keys.Where(key => !seen.Contains(key)).ToList()) _lastSeen.Remove(key);
            foreach (var key in _series.Keys.Where(key => !seen.Contains(key)).ToList())
            {
                if (Trim(_series[key], now)) Dirty = true;
                if (_series[key].Count == 0)
                {
                    _series.Remove(key);
                    _activeHours.Remove(key);
                    Dirty = true;
                }
            }
        }
    }

    public DeviceBatteryEstimate Of(DeviceBattery device, DateTimeOffset now) => Estimate(device, now).Estimate;

    // Collecting only while this device has no usable slope yet (a new device, or after Clear). After a reconnect, a bump, or a
    // gap that starts a new slope, the last usable estimate in this mode is kept until the new slope has enough readings. A full
    // battery, an empty one, or a slope too slow still gives no estimate and is not collecting.
    private (DeviceBatteryEstimate Estimate, bool Collecting) Estimate(DeviceBattery device, DateTimeOffset now)
    {
        if (!Eligible(device)) return (default, false);
        bool charging = device.Charging;
        int percent = Devices.Clamp(device.Lowest!.Value);
        if (charging ? percent >= 100 : percent <= 0) return (default, false);
        lock (_gate)
        {
            if (!_series.TryGetValue(device.Key, out var list)) return (default, true);
            Trim(list, now);
            if (list.Count == 0) return (default, true);
            var mode = new List<Sample>();
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i].Charging != charging) break;
                mode.Add(list[i]);
            }
            mode.Reverse();
            var points = Session(mode, charging);
            var kind = TrySlope(points, charging, percent, out var estimate);
            if (kind == SlopeKind.Ready) return (estimate, false);
            if (kind == SlopeKind.Unusable) return (default, false);
            if (Holdover(mode, points.Count, charging, percent) is { } held) return (held, false);
            return (default, !HasUsableHistory(list));
        }
    }

    // The detail line's estimate, or that readings are still being collected on a new device; null when there is nothing to say
    // (the device cannot be estimated, the readings give no estimate, or a known device is starting a new slope).
    public string? Status(DeviceBattery device, DateTimeOffset now)
    {
        var (estimate, collecting) = Estimate(device, now);
        if (estimate.TimeToFull is { } full)
            return Loc.T("约 " + PowerFormat.Duration(full) + " 充满", "~" + PowerFormat.Duration(full) + " to full");
        if (estimate.TimeLeft is { } left)
            return Loc.T("约 " + PowerFormat.Duration(left) + " 可用", "~" + PowerFormat.Duration(left) + " left");
        return collecting ? Loc.T("正在收集电量数据…", "Collecting battery data…") : null;
    }

    public string Serialize()
    {
        lock (_gate)
        {
            Dirty = false;
            HasUnsavedTime = false;
            var rows = _series.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new DeviceRow
                {
                    Key = pair.Key,
                    ActiveHours = _activeHours.TryGetValue(pair.Key, out var clock) ? clock : null,
                    Samples = [.. pair.Value.Select(sample => new SampleRow
                    {
                        At = sample.At,
                        Percent = sample.Percent,
                        Charging = sample.Charging,
                        ActiveHours = sample.ActiveHours
                    })]
                }).ToList();
            return JsonSerializer.Serialize(rows, Options);
        }
    }

    public static DeviceBatteryPace FromFile(string? json, DateTimeOffset now)
    {
        var pace = new DeviceBatteryPace();
        pace.Load(json, now);
        return pace;
    }

    private static Dictionary<string, (List<Sample> Samples, double Clock)> Parse(string? json, DateTimeOffset now)
    {
        var series = new Dictionary<string, (List<Sample> Samples, double Clock)>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(json)) return series;
        try
        {
            var rows = JsonSerializer.Deserialize<List<DeviceRow>>(json, Options) ?? [];
            foreach (var row in rows.Where(row => row is { Key.Length: > 0 }).Take(256))
            {
                var list = new List<Sample>();
                bool legacy = false;
                // A file edited by hand or cut short can hold null samples; they are skipped, never thrown on at start.
                foreach (var sample in (row.Samples ?? []).Where(sample => sample is { Percent: >= 0 and <= 100 }).Take(MaxSamples))
                {
                    legacy |= sample.ActiveHours is null;
                    list.Add(new Sample(sample.At, sample.Percent, sample.Charging, sample.ActiveHours ?? 0));
                }
                list.Sort((a, b) => a.At.CompareTo(b.At));
                if (legacy && list.Count > 0)
                {
                    double active = 0;
                    list[0] = list[0] with { ActiveHours = 0 };
                    for (int i = 1; i < list.Count; i++)
                    {
                        var gap = list[i].At - list[i - 1].At;
                        if (gap > TimeSpan.Zero) active += Math.Min(gap.TotalHours, LegacyGapHours);
                        list[i] = list[i] with { ActiveHours = active };
                    }
                }
                Trim(list, now);
                if (list.Count > MaxSamples) list.RemoveRange(0, list.Count - MaxSamples);
                if (list.Count > 0) series[row.Key] = (list, row.ActiveHours is { } clock && double.IsFinite(clock) ? clock : 0);
            }
        }
        catch (JsonException) { }
        return series;
    }

    private enum SlopeKind { Incomplete, Ready, Unusable }

    // Turns a session into an estimate at the given percent. Incomplete: still too few or too short. Unusable: a slope that
    // finished but is too slow, or out of range.
    private static SlopeKind TrySlope(List<Sample> points, bool charging, int percent, out DeviceBatteryEstimate estimate)
    {
        estimate = default;
        if (points.Count < 2) return SlopeKind.Incomplete;
        var last = points[^1];
        int first = -1;
        for (int i = 0; i < points.Count; i++)
        {
            if (points[i].Percent != last.Percent) { first = i; break; }
        }
        if (first < 0) return SlopeKind.Incomplete;
        double hours = SlopeHours(points[first], last);
        var min = charging ? MinChargeSpan : MinDischargeSpan;
        if (hours * 3600 < min.TotalSeconds || hours <= 0) return SlopeKind.Incomplete;
        double rate = (last.Percent - points[first].Percent) / hours;
        if (charging)
        {
            if (rate < 0.5) return SlopeKind.Unusable;
            var full = Bounded(TimeSpan.FromHours((100 - percent) / rate));
            if (full is null) return SlopeKind.Unusable;
            estimate = new(null, full);
            return SlopeKind.Ready;
        }
        if (rate > -0.05) return SlopeKind.Unusable;
        var left = Bounded(TimeSpan.FromHours(percent / -rate));
        if (left is null) return SlopeKind.Unusable;
        estimate = new(left, null);
        return SlopeKind.Ready;
    }

    // The time a slope covers. BrimDeck counts as reading the device continuously over the span when it saw it (the time Observe
    // accrued, which stops across a gap longer than MaxAway and while nothing is being read) for at least ContinuousShare of the
    // elapsed time between the two readings. Then the seen time is used, so a PC that was off or asleep does not stretch the
    // slope. Otherwise most of the drop happened unseen, and the elapsed time is the only honest basis.
    private static double SlopeHours(Sample from, Sample to)
    {
        double elapsed = (to.At - from.At).TotalHours;
        double seen = to.ActiveHours - from.ActiveHours;
        return seen > 0 && seen >= elapsed * ContinuousShare - 1e-6 ? seen : elapsed;
    }

    // The latest earlier session in this mode that still gives an estimate at the current percent.
    private static DeviceBatteryEstimate? Holdover(List<Sample> mode, int currentCount, bool charging, int percent)
    {
        int keep = mode.Count - currentCount;
        while (keep > 0)
        {
            var rest = mode.GetRange(0, keep);
            var session = Session(rest, charging);
            if (session.Count == 0) break;
            if (TrySlope(session, charging, percent, out var estimate) == SlopeKind.Ready) return estimate;
            if (session.Count >= keep) break;
            keep -= session.Count;
        }
        return null;
    }

    // True when any finished session, in either mode, already produced an estimate. Used so a known device does not go back
    // to collecting after a reconnect or a mode change.
    private static bool HasUsableHistory(List<Sample> list)
    {
        foreach (var charging in new[] { false, true })
        {
            var mode = new List<Sample>();
            foreach (var sample in list)
            {
                if (sample.Charging == charging) mode.Add(sample);
            }
            int keep = mode.Count;
            while (keep > 0)
            {
                var rest = mode.GetRange(0, keep);
                var session = Session(rest, charging);
                if (session.Count == 0) break;
                if (TrySlope(session, charging, session[^1].Percent, out _) == SlopeKind.Ready) return true;
                if (session.Count >= keep) break;
                keep -= session.Count;
            }
        }
        return false;
    }

    // The newest suffix that still moves with the mode. A reverse bump starts a new slope.
    private static List<Sample> Session(List<Sample> mode, bool charging)
    {
        int start = mode.Count - 1;
        for (int i = mode.Count - 2; i >= 0; i--)
        {
            int delta = mode[i + 1].Percent - mode[i].Percent;
            if (charging ? delta < -ReverseSlackPercent : delta > ReverseSlackPercent) break;
            start = i;
        }
        return start < 0 ? [] : mode.GetRange(start, mode.Count - start);
    }

    private static bool Eligible(DeviceBattery device)
        => device.Lowest is not null && !device.Earlier && !device.Asleep && device.Accuracy != BatteryAccuracy.Steps;

    private static bool Trim(List<Sample> list, DateTimeOffset now)
    {
        var keep = now - KeepFor;
        int drop = 0;
        while (drop < list.Count && list[drop].At < keep) drop++;
        if (drop == 0) return false;
        list.RemoveRange(0, drop);
        return true;
    }

    private static TimeSpan? Bounded(TimeSpan time) => time > TimeSpan.Zero && time <= Longest ? time : null;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };
}
