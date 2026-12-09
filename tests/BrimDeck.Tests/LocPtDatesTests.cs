using BrimDeck.Core;
using BrimDeck.Core.Agenda;

// The dates the planner, the weather and the clock write in Portuguese.
static class LocPtDatesTests
{
    public static void Run(Action<string, bool> check)
    {
        var day = new DateOnly(2026, 12, 6);
        var before = Loc.Language;
        Loc.Use(Loc.Portuguese);
        try
        {
            check("Portuguese dates: weekday, month title, day title, clock, hour and weather words",
                AgendaText.Weekday(DayOfWeek.Monday) == "Seg" && AgendaText.Month(2026, 12) == "Dezembro de 2026"
                && AgendaText.DayTitle(day, day) == "Dom, 6 dez" && AgendaText.Date(new DateOnly(2027, 1, 2), 2026) == "2 jan 2027"
                && WeatherText.Clock(new DateTime(2026, 12, 6, 17, 24, 0)) == "17:24" && WeatherText.Hour(15) == "15h"
                && WeatherText.Weekday(DayOfWeek.Saturday) == "Sáb"
                && Loc.T("", "Updated 17:24") == "Atualizado às 17:24" && Loc.T("", "force 2") == "força 2"
                && Loc.T("", "Next 14 days") == "Próximos 14 dias" && Loc.T("", "From the title") == "Pelo título"
                && ClockDates.Text(new DateTime(2026, 12, 6), ClockDateFormat.MonthDayWords, ClockWeekday.After, true) == "6 dez Dom");
        }
        finally { Loc.Use(before); }
    }
}
