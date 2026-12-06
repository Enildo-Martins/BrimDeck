using BrimDeck.Core;

internal static class EnergyLedgerTests
{
    internal static void Run(Action<string, bool> check)
    {
        var day = new DateOnly(2026, 12, 6);
        var ledger = new EnergyLedger();
        // 100 W read every second for an hour → 100 Wh over 3600 s.
        for (int s = 0; s <= 3600; s++) ledger.Add(100, s, day);
        var used = ledger.Day(day);
        check("Energy: steady 100 W for an hour adds up to 100 Wh", Math.Abs(used.WattHours - 100) < 1e-6 && Math.Abs(used.Seconds - 3600) < 1e-6);
        check("Energy: a fixed extra counts for the time read", Math.Abs(EnergyLedger.KilowattHours(used, 50) - 0.15) < 1e-9);

        // A gap longer than LongestGap is not counted.
        ledger.Add(100, 3600 + 120, day); ledger.Add(100, 3600 + 121, day);
        check("Energy: a long gap between readings is skipped", Math.Abs(ledger.Day(day).Seconds - 3601) < 1e-6);
        ledger.Pause(); ledger.Add(100, 3600 + 122, day);
        check("Energy: after a pause the next reading starts afresh", Math.Abs(ledger.Day(day).Seconds - 3601) < 1e-6);
        check("Energy: readings make the ledger dirty", ledger.Dirty);

        ledger.Add(200, 10_000, day.AddDays(1)); ledger.Add(200, 10_001, day.AddDays(1));
        var range = ledger.Range(day, day.AddDays(1));
        check("Energy: a range adds the days together", Math.Abs(range.Seconds - 3602) < 1e-6 && ledger.Range(day.AddDays(2), day.AddDays(3)).Seconds == 0);

        var restored = EnergyLedger.FromJson(ledger.TakeForSave());
        check("Energy: saving clears dirty", !ledger.Dirty);
        check("Energy: the ledger survives a round trip through JSON", Math.Abs(restored.Day(day).WattHours - ledger.Day(day).WattHours) < 0.01
            && Math.Abs(restored.Day(day.AddDays(1)).Seconds - 1) < 1e-6);
        check("Energy: a broken file reads as empty", EnergyLedger.FromJson("{not json").Range(DateOnly.MinValue, DateOnly.MaxValue).Seconds == 0
            && EnergyLedger.FromJson("{\"days\":{\"x\":[1,2],\"2026-01-01\":[-1,5]}}").Range(DateOnly.MinValue, DateOnly.MaxValue).Seconds == 0);

        var old = EnergyLedger.FromJson("{\"days\":{\"2024-01-01\":[10,60],\"2026-12-01\":[10,60]}}");
        old.Prune(day);
        check("Energy: days older than the kept span are let go", old.Day(new DateOnly(2024, 1, 1)).Seconds == 0 && old.Day(new DateOnly(2026, 12, 1)).Seconds == 60);

        check("Energy: the cycle starts on this month's reading day once it has passed", EnergyLedger.CycleStart(new DateOnly(2026, 12, 15), 10) == new DateOnly(2026, 12, 10));
        check("Energy: before the reading day the cycle started last month", EnergyLedger.CycleStart(new DateOnly(2026, 12, 5), 10) == new DateOnly(2026, 11, 10));
        check("Energy: the reading day itself starts a new cycle", EnergyLedger.CycleStart(new DateOnly(2026, 12, 10), 10) == new DateOnly(2026, 12, 10));
        check("Energy: a reading day the month lacks is its last day", EnergyLedger.CycleStart(new DateOnly(2027, 3, 5), 31) == new DateOnly(2027, 2, 28)
            && EnergyLedger.CycleStart(new DateOnly(2027, 2, 28), 31) == new DateOnly(2027, 2, 28));
        check("Energy: reading day 1 is the calendar month", EnergyLedger.CycleStart(new DateOnly(2027, 1, 1), 1) == new DateOnly(2027, 1, 1));

        check("Energy: reais are written the Brazilian way", EnergyLedger.Money(1234.5) == "R$ 1234,50" && EnergyLedger.Cost(2, 0.9) == "R$ 1,80");
        check("Energy: without a tariff the cost is shown in kWh", EnergyLedger.Cost(0.845, 0) == "0,85 kWh" && EnergyLedger.Energy(123.4) == "123 kWh");
        check("Energy: a tariff may be typed with a comma or a dot", EnergyLedger.ParseTariff("0,95") == 0.95 && EnergyLedger.ParseTariff("R$ 1.2") == 1.2
            && EnergyLedger.ParseTariff("abc") is null && EnergyLedger.ParseTariff("-1") is null);
    }
}
