using System.Globalization;
using System.Text.Json;

namespace BrimDeck.Core;

// What one day of the measured machine used: the energy the power readings add up to (watt-hours) and for how long it was read (seconds).
// The seconds let a fixed extra (a monitor, drives, the parts the reading leaves out) be added for exactly the time the machine was read.
public sealed record EnergyDay(double WattHours, double Seconds);

// The energy the machine used, day by day, from the power readings: each reading counts for the time since the one before it, unless
// that gap is too long to trust (the machine slept, the reading stopped). Kept in a small JSON file so the month survives restarts.
// Safe to use from the sampler thread and the UI thread at once.
public sealed class EnergyLedger
{
    // A reading further than this from the one before it starts again rather than counting the gap.
    public const double LongestGap = 15;
    public const int KeptDays = 400;

    private readonly object _gate = new();
    private readonly Dictionary<DateOnly, EnergyDay> _days = [];
    private double? _lastTime;
    private double _lastWatts;

    public bool Dirty { get; private set; }

    // A reading of `watts` at `seconds` on a steady clock (never goes back), on the local date `day`. The step since the last reading is
    // counted with the mean of both ends.
    public void Add(double watts, double seconds, DateOnly day)
    {
        if (!double.IsFinite(watts) || watts < 0 || !double.IsFinite(seconds)) return;
        lock (_gate)
        {
            if (_lastTime is double last && seconds > last && seconds - last <= LongestGap)
            {
                double step = seconds - last;
                double wattHours = (watts + _lastWatts) / 2 * step / 3600;
                var known = _days.GetValueOrDefault(day, new EnergyDay(0, 0));
                _days[day] = new EnergyDay(known.WattHours + wattHours, known.Seconds + step);
                Dirty = true;
            }
            _lastTime = seconds; _lastWatts = watts;
        }
    }

    // The readings stopped: the next one starts afresh instead of spanning the pause.
    public void Pause() { lock (_gate) _lastTime = null; }

    public EnergyDay Day(DateOnly day) { lock (_gate) return _days.GetValueOrDefault(day, new EnergyDay(0, 0)); }

    // Every day from `from` to `to`, both included, added up.
    public EnergyDay Range(DateOnly from, DateOnly to)
    {
        lock (_gate)
        {
            double wh = 0, s = 0;
            foreach (var (day, used) in _days)
                if (day >= from && day <= to) { wh += used.WattHours; s += used.Seconds; }
            return new EnergyDay(wh, s);
        }
    }

    // The first day of the billing cycle `today` belongs to, the meter being read on `readingDay` of each month (a day the month lacks
    // being its last day): reading day 10 → from the 10th of this month, or of last month before the 10th.
    public static DateOnly CycleStart(DateOnly today, int readingDay)
    {
        readingDay = Math.Clamp(readingDay, 1, 31);
        DateOnly In(int year, int month) => new(year, month, Math.Min(readingDay, DateTime.DaysInMonth(year, month)));
        var thisMonth = In(today.Year, today.Month);
        if (today >= thisMonth) return thisMonth;
        var previous = today.AddMonths(-1);
        return In(previous.Year, previous.Month);
    }

    // Kilowatt-hours of `used` with `extraWatts` added for the time it was read.
    public static double KilowattHours(EnergyDay used, double extraWatts) =>
        (used.WattHours + Math.Max(0, extraWatts) * used.Seconds / 3600) / 1000;

    private static readonly CultureInfo Brazil = CultureInfo.GetCultureInfo("pt-BR");
    // "R$ 1,23", the tariff being in reais per kWh.
    public static string Money(double reais) => "R$ " + Math.Max(0, reais).ToString("0.00", Brazil);
    // "0,84 kWh" under 10, "12,3 kWh" under 100, "123 kWh" from there.
    public static string Energy(double kWh)
    {
        double value = Math.Max(0, kWh);
        string format = value < 10 ? "0.00" : value < 100 ? "0.0" : "0";
        return value.ToString(format, Brazil) + " kWh";
    }
    // What `kWh` costs at `tariff` reais per kWh, or the energy itself while no tariff is set.
    public static string Cost(double kWh, double tariff) => tariff > 0 ? Money(kWh * tariff) : Energy(kWh);

    // A tariff typed with a comma or a dot ("0,95", "0.95", "R$ 0,95"); null when it is not a number.
    public static double? ParseTariff(string text)
    {
        var cleaned = text.Replace("R$", "", StringComparison.OrdinalIgnoreCase).Trim().Replace(',', '.');
        return double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) && value >= 0 ? value : null;
    }

    // { "days": { "2026-12-06": [wattHours, seconds], ... } }
    public string ToJson()
    {
        lock (_gate)
        {
            var days = _days.OrderBy(pair => pair.Key).ToDictionary(pair => pair.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                pair => new[] { Math.Round(pair.Value.WattHours, 3), Math.Round(pair.Value.Seconds, 1) });
            return JsonSerializer.Serialize(new Dictionary<string, object> { ["days"] = days });
        }
    }

    public static EnergyLedger FromJson(string json)
    {
        var ledger = new EnergyLedger();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("days", out var days) || days.ValueKind != JsonValueKind.Object) return ledger;
            foreach (var day in days.EnumerateObject())
            {
                if (!DateOnly.TryParseExact(day.Name, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) continue;
                if (day.Value.ValueKind != JsonValueKind.Array || day.Value.GetArrayLength() < 2) continue;
                if (!day.Value[0].TryGetDouble(out var wh) || !day.Value[1].TryGetDouble(out var s) || !double.IsFinite(wh) || !double.IsFinite(s) || wh < 0 || s < 0) continue;
                ledger._days[date] = new EnergyDay(wh, s);
            }
        }
        catch (JsonException) { }
        return ledger;
    }

    // Days older than KeptDays before `today` are let go.
    public void Prune(DateOnly today)
    {
        lock (_gate)
            foreach (var day in _days.Keys.Where(day => day < today.AddDays(-KeptDays)).ToList()) { _days.Remove(day); Dirty = true; }
    }

    // The ledger's text to write, taken together with clearing Dirty so a reading arriving meanwhile marks it again.
    public string TakeForSave() { lock (_gate) { Dirty = false; return ToJson(); } }
}

// The words of the energy cost: the power line's short text and the tooltip's notes.
public static class EnergyText
{
    // "Hoje R$ 0,84 · Mês R$ 12,30" (kWh while no tariff is set).
    public static string Line(double todayKWh, double cycleKWh, double tariff) =>
        Loc.T("今日 ", "Today ") + EnergyLedger.Cost(todayKWh, tariff) + " · " + Loc.T("本期 ", "Month ") + EnergyLedger.Cost(cycleKWh, tariff);

    public static IReadOnlyList<string> Notes(double todayKWh, double cycleKWh, DateOnly cycleStart, double tariff, int extraWatts)
    {
        string Both(double kWh) => tariff > 0 ? EnergyLedger.Energy(kWh) + " · " + EnergyLedger.Money(kWh * tariff) : EnergyLedger.Energy(kWh);
        var notes = new List<string>
        {
            Loc.T("今日用电：", "Energy today: ") + Both(todayKWh),
            Loc.T("本期（自 ", "Billing cycle since ") + cycleStart.ToString("dd/MM", System.Globalization.CultureInfo.InvariantCulture) + Loc.T("）：", ": ") + Both(cycleKWh),
        };
        if (extraWatts > 0) notes.Add(Loc.T("已含固定附加 ", "Includes a fixed extra of ") + extraWatts + " W");
        notes.Add(tariff > 0
            ? Loc.T("电价 ", "Tariff ") + EnergyLedger.Money(tariff) + "/kWh"
            : Loc.T("在设置 › 监控中填写电价即可显示金额", "Set the tariff in Settings › Monitor to see it in reais"));
        return notes;
    }
}
