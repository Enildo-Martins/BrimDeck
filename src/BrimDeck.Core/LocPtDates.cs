namespace BrimDeck.Core;

// Dates and times in Brazilian Portuguese: the code paths that write English dates ("Sun, Dec 6", "5:24 PM") with fixed
// English names ask here instead when the interface is in Portuguese ("Dom, 6 dez", "17:24").
public static class LocPtDates
{
    private static readonly string[] Weekdays = ["Dom", "Seg", "Ter", "Qua", "Qui", "Sex", "Sáb"];
    private static readonly string[] WeekdayNames = ["Domingo", "Segunda-feira", "Terça-feira", "Quarta-feira", "Quinta-feira", "Sexta-feira", "Sábado"];
    private static readonly string[] Months = ["jan", "fev", "mar", "abr", "mai", "jun", "jul", "ago", "set", "out", "nov", "dez"];
    private static readonly string[] MonthNames = ["Janeiro", "Fevereiro", "Março", "Abril", "Maio", "Junho", "Julho", "Agosto", "Setembro", "Outubro", "Novembro", "Dezembro"];

    // "Dom" … "Sáb".
    public static string Weekday(DayOfWeek day) => Weekdays[(int)day];
    // "Domingo" … "Sábado".
    public static string WeekdayName(DayOfWeek day) => WeekdayNames[(int)day];
    // "dez".
    public static string MonthShort(int month) => Months[month - 1];
    // "Dezembro".
    public static string MonthName(int month) => MonthNames[month - 1];
    // "Dezembro de 2026".
    public static string Month(int year, int month) => $"{MonthNames[month - 1]} de {year}";
    // "6 dez"; with the year, "6 dez 2026".
    public static string Date(int day, int month, int? year = null) => year is { } y ? $"{day} {Months[month - 1]} {y}" : $"{day} {Months[month - 1]}";
    public static string Date(DateTime date, bool year = false) => Date(date.Day, date.Month, year ? date.Year : null);
    // "Dom, 6 dez".
    public static string DayTitle(DateTime date, bool year = false) => Weekday(date.DayOfWeek) + ", " + Date(date, year);
    // "17:24".
    public static string Clock(DateTime time) => time.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
    // "17h".
    public static string Hour(int hour) => hour + "h";
}
