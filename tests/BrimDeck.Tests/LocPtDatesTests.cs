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
                AgendaText.Weekday(DayOfWeek.Monday) == "Seg" && AgendaText.Month(new DateOnly(2026, 12, 1)) == "Dezembro de 2026"
                && AgendaText.DayTitle(day, day) == "Dom, 6 dez" && AgendaText.Date(new DateOnly(2027, 1, 2), day) == "2 jan 2027"
                && WeatherText.Clock(new DateTime(2026, 12, 6, 17, 24, 0)) == "17:24" && WeatherText.Hour(15) == "15h"
                && WeatherText.Weekday(DayOfWeek.Saturday) == "Sáb"
                && Loc.T("", "Updated 17:24") == "Atualizado às 17:24" && Loc.T("", "force 2") == "força 2"
                && Loc.T("", "Next 14 days") == "Próximos 14 dias" && Loc.T("", "From the title") == "Pelo título"
                && ClockDates.Text(new DateTime(2026, 12, 6), ClockDateFormat.MonthDayWords, ClockWeekday.After, true) == "6 dez Dom");
            string Rule(AgendaRule rule) => AgendaText.Rule(rule, day);
            check("Portuguese repeat rules of other calendars",
                Rule(new() { Text = "", Frequency = AgendaFrequency.Weekly, Interval = 2, Days = [(0, DayOfWeek.Monday), (0, DayOfWeek.Wednesday)] }) == "A cada 2 semanas: Seg, Qua"
                && Rule(new() { Text = "", Frequency = AgendaFrequency.Monthly, Days = [(2, DayOfWeek.Tuesday)] }) == "Mensalmente: 2ª Ter"
                && Rule(new() { Text = "", Frequency = AgendaFrequency.Monthly, MonthDays = [-1] }) == "Mensalmente: último dia"
                && Rule(new() { Text = "", Frequency = AgendaFrequency.Yearly, Months = [3], Days = [(2, DayOfWeek.Sunday)] }) == "Anualmente: 2º Dom de mar");
            check("Portuguese counts and short dates",
                Loc.Count(1, "unread notice", "unread notices") == "1 notificação não lida" && Loc.Count(3, "tool", "tools") == "3 ferramentas"
                && new DateTime(2026, 12, 6).ToString(Loc.MonthDay, System.Globalization.CultureInfo.InvariantCulture) == "06/12"
                && Loc.T("", "Updated 5 min ago") == "Atualizado há 5 min" && Loc.T("", "Review in Claude Code") == "Revisar no Claude Code");
        }
        finally { Loc.Use(before); }
    }
}
