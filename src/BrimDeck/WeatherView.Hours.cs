using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// The hours: one chart of the temperature and the chance of precipitation, 24 hours, one column an hour. The icons every three
// hours at the top; the temperature as a smooth line with a soft fill under it, a dot and its figure every three hours; the
// chance of precipitation as a bar an hour on the base line, the highest one with its figure; the daytime a little lighter; the
// sunset, the sunrise and the day after midnight marked under the hours. The pointer on an hour shows that hour's readings. With
// more than 24 hours from the source, the wheel moves on to the 48th. Under 220 high: eight cells, one every three hours.
internal sealed partial class WeatherView
{
    private const int Shown = 24;
    // The hour under the pointer: its line, its ring and its tip, laid over the chart.
    private Canvas? _hover;
    // Shows an hour's readings as the pointer does (the README renderer's).
    internal Action<int>? HoverHour { get; private set; }

    // The window: hours from its start, relative to the default start (the current hour); negative is earlier today.
    private int _hourShift;
    // What the right column's head shows for the hours: its title, the note after it, and the arrows and "回到现在".
    private string _hoursTitle = "", _hoursNote = "";
    private FrameworkElement? _hoursTools;
    // A drag of the chart: where it began, and the window's shift then.
    private (double X, int Shift, double Slot, int Min, int Max)? _drag;

    // The hours from today's first one with data (the earlier ones recorded on this PC, WeatherHourHistory) to the source's last,
    // one an hour; an hour without data inside the span stays empty and is not drawn. With outdated data, from the current hour.
    private List<(HourPoint Hour, DateTime Time)> Timeline(WeatherSnapshot s, DateTimeOffset now)
    {
        var hourStart = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0);
        var from = Outdated(s) ? hourStart : now.Date;
        var known = new SortedDictionary<DateTime, HourPoint>();
        foreach (var hour in s.Hours.Concat(s.Earlier))
            if (WeatherText.Local(hour.Time) is { } time && time >= from && hour.HasData() && !known.ContainsKey(time)) known[time] = hour;
        var line = new List<(HourPoint Hour, DateTime Time)>();
        if (known.Count == 0) return line;
        var first = known.Keys.First();
        if (first > hourStart) first = hourStart;
        for (var time = first; time <= known.Keys.Last(); time = time.AddHours(1))
            line.Add((known.TryGetValue(time, out var hour) ? hour : new HourPoint { Time = time.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture) }, time));
        return line;
    }

    private FrameworkElement Hours(WeatherSnapshot s, DateTimeOffset now, double width, double height, out int count)
    {
        var line = Timeline(s, now);
        var hourStart = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0);
        int current = Math.Max(0, line.FindIndex(item => item.Time == hourStart));
        int min = -current, max = Math.Max(0, line.Count - Shown - current);
        int shift = _hourShift = Math.Clamp(_hourShift, min, max);
        int start = current + shift;
        var hours = line.Skip(start).Take(Shown).ToList();
        count = Math.Max(1, Math.Min(Shown, line.Count - current));
        _hoursTitle = Loc.T($"未来 {count} 小时", $"Next {count} hours"); _hoursNote = ""; _hoursTools = null;
        if (hours.Count == 0) return Words(Loc.T("来源没有逐小时预报。", "The source gives no hourly forecast."), 12, 18, Look.Tertiary);
        // Away from now the title is the day the window starts on.
        if (shift != 0)
        {
            var day = hours[0].Time.Date;
            _hoursTitle = day == now.Date ? Loc.T("今天", "Today") : day == now.Date.AddDays(1) ? Loc.T("明天", "Tomorrow") : WeatherText.Weekday(day.DayOfWeek);
            _hoursNote = Loc.IsEnglish ? day.ToString("ddd, MMM d", CultureInfo.InvariantCulture) : $"{day.Month}月{day.Day}日 {WeatherText.Weekday(day.DayOfWeek)}";
        }
        if (min < 0 || max > 0) _hoursTools = HourTools(shift, min, max);
        // The current hour's temperature is the left column's, so the two agree.
        var temperatures = hours.Select(item => item.Hour.Temperature).ToArray();
        int nowAt = current - start;
        if (nowAt >= 0 && nowAt < hours.Count && s.Temperature is { } temperature) temperatures[nowAt] = temperature;
        if (Short) return Cells(s, hours, temperatures, shift == 0, height >= CellsHeight(true));
        var chart = Chart(s, hours, temperatures, shift == 0, nowAt, now, width, height);
        void Move(int to) { to = Math.Clamp(to, min, max); if (to == _hourShift) return; _hourShift = to; Show(force: true); }
        if (min < 0 || max > 0)
        {
            chart.MouseWheel += (_, e) => { e.Handled = true; Move(_hourShift + (e.Delta < 0 ? 3 : -3)); };
            chart.MouseLeftButtonDown += (_, e) =>
            {
                _drag = (e.GetPosition(this).X, _hourShift, width / Shown, min, max);
                CaptureMouse(); e.Handled = true;
            };
        }
        _moveHours = Move;
        return chart;
    }
    private Action<int>? _moveHours;

    // A drag moves the window by the hours the pointer passed.
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_drag is not { } drag || !IsMouseCaptured) return;
        int to = Math.Clamp(drag.Shift + (int)Math.Round((drag.X - e.GetPosition(this).X) / drag.Slot), drag.Min, drag.Max);
        if (to != _hourShift) { _hourShift = to; Show(force: true); }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_drag is null) return;
        _drag = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); _drag = null; }

    // The arrows after the title, 12 hours a step, the one at its end faded; "回到现在" while away from now.
    private FrameworkElement HourTools(int shift, int min, int max)
    {
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
        var earlier = IconButton(BackIcon, Loc.T("向前 12 小时", "12 hours earlier"), () => _moveHours?.Invoke(_hourShift - 12));
        earlier.IsEnabled = shift > min;
        var later = IconButton(NextIcon, Loc.T("向后 12 小时", "12 hours later"), () => _moveHours?.Invoke(_hourShift + 12));
        later.IsEnabled = shift < max;
        tools.Children.Add(earlier); tools.Children.Add(later);
        if (shift != 0)
        {
            var label = Text(Loc.T("回到现在", "Back to now"), 12, Look.Primary);
            var back = AgendaDraw.Face(Look, label, Loc.T("回到现在", "Back to now"), () => _moveHours?.Invoke(0), 24, 6, new Thickness(8, 0, 8, 0), Look.Fill);
            back.Margin = new Thickness(8, 0, 0, 0);
            tools.Children.Add(back);
        }
        return tools;
    }

    // ---- Eight cells ----

    // The cells' height with and without the line of the chance of precipitation.
    private static double CellsHeight(bool chances) => 14 + 26 + 18 + (chances ? 14 : 0);

    private FrameworkElement Cells(WeatherSnapshot s, List<(HourPoint Hour, DateTime Time)> hours, double?[] temperatures, bool fromNow, bool chances = true)
    {
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Columns = 8, VerticalAlignment = VerticalAlignment.Top };
        for (int i = 0; i < hours.Count && grid.Children.Count < 8; i += 3)
        {
            var (hour, time) = hours[i];
            bool now = fromNow && i == 0;
            var cell = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var label = Words(now ? Loc.T("现在", "Now") : WeatherText.Hour(time.Hour), 10.5, 14, now ? Look.Primary : Look.Secondary, now ? FontWeights.SemiBold : null);
            label.TextAlignment = TextAlignment.Center;
            cell.Children.Add(label);
            if (hour.Code is { } code)
                cell.Children.Add(new WeatherIcon(WeatherIcons.For(code, Daytime(s, time)), Inks, 20) { Margin = new Thickness(0, 4, 0, 2), HorizontalAlignment = HorizontalAlignment.Center });
            var figure = Words(Degree(temperatures[i]), 13, 18, Look.Primary, FontWeights.SemiBold);
            figure.TextAlignment = TextAlignment.Center;
            cell.Children.Add(figure);
            if (chances)
            {
                var chance = Words(hour.RainProb >= 30 ? WeatherText.Percent(hour.RainProb.Value) : "", 10.5, 14, Look.Accent);
                chance.TextAlignment = TextAlignment.Center;
                cell.Children.Add(chance);
            }
            grid.Children.Add(cell);
        }
        return grid;
    }

    // Whether a time lies between its day's sunrise and sunset; without them, from 6:00 to 18:00.
    private static bool Daytime(WeatherSnapshot s, DateTime time)
    {
        var (rise, set) = Sun(s, time.Date);
        var middle = time.AddMinutes(30);
        return rise is { } r && set is { } t ? middle >= r && middle < t : time.Hour is >= 6 and < 18;
    }

    // ---- The chart ----

    private FrameworkElement Chart(WeatherSnapshot s, List<(HourPoint Hour, DateTime Time)> hours, double?[] temperatures, bool fromNow, int nowAt, DateTimeOffset now, double width, double height)
    {
        var canvas = new Canvas { Width = width, Height = height, Background = Brushes.Transparent, ClipToBounds = false, VerticalAlignment = VerticalAlignment.Top };
        double slot = width / Shown;
        double X(double index) => (index + .5) * slot;
        bool small = height < 170;
        double icon = small ? 18 : 20;
        double bandTop = icon + (small ? 8 : 20), baseline = height - (small ? 36 : 40);
        double band = Math.Max(0, baseline - bandTop);
        var start = hours[0].Time;
        double At(DateTime time) => X((time - start).TotalHours);
        // The hours before now are faded: their curve, dots, figures, icons and bars.
        bool Past(int i) => i < nowAt;
        const double faded = .45;

        // The daytime, a little lighter: from each sunrise to its sunset.
        var light = UI.Brush(AgendaDraw.Tint(Look.Primary, .045));
        var end = start.AddHours(hours.Count);
        for (var date = start.Date.AddDays(-1); date <= end.Date; date = date.AddDays(1))
        {
            var (rise, set) = Sun(s, date);
            if (rise is not { } r || set is not { } t) continue;
            double left = Math.Max(0, r <= start ? 0 : At(r)), right = Math.Min(width, t >= end ? width : At(t));
            if (right <= left) continue;
            Add(canvas, new Rectangle { Width = right - left, Height = band, Fill = light }, left, bandTop);
        }
        // The day changes at midnight: a faint line from the top of the band.
        var lines = new List<(double X, string Text, bool Day)>();
        for (int i = 1; i < hours.Count; i++)
            if (hours[i].Time.Hour == 0)
            {
                double x = i * slot;
                Add(canvas, new Rectangle { Width = 1, Height = band, Fill = UI.Brush(AgendaDraw.Tint(Look.Primary, .12)) }, x - .5, bandTop);
                lines.Add((x, WeatherText.Weekday(hours[i].Time.DayOfWeek), true));
            }
        for (var date = start.Date; date <= end.Date; date = date.AddDays(1))
        {
            var (rise, set) = Sun(s, date);
            if (set is { } t && t > start && t < end) lines.Add((At(t), Loc.T("日落 ", "Sunset ") + WeatherText.Clock(t), false));
            if (rise is { } r && r > start && r < end) lines.Add((At(r), Loc.T("日出 ", "Sunrise ") + WeatherText.Clock(r), false));
        }
        Add(canvas, new Rectangle { Width = width, Height = 1, Fill = UI.Brush(AgendaDraw.Tint(Look.Primary, .16)) }, 0, baseline - .5);

        // The chance of precipitation: one bar an hour, the highest with its figure.
        double barMax = Math.Min(36, band * .25);
        var chances = hours.Select(item => item.Hour.RainProb).ToArray();
        int best = -1;
        for (int i = 0; i < chances.Length; i++)
        {
            if (chances[i] is not { } p || p <= 0) continue;
            double h = Math.Max(2, Math.Round(barMax * Math.Min(100, p) / 100));
            var bar = new Border { Width = Math.Max(2, slot - 8), Height = h, Background = UI.Brush(Look.Accent), CornerRadius = new CornerRadius(1.5, 1.5, 0, 0), Opacity = Past(i) ? faded : 1 };
            Add(canvas, bar, X(i) - bar.Width / 2, baseline - h);
            if (best < 0 || p > chances[best]) best = i;
        }
        // The temperature's band: above the bars and the figure of the highest one.
        // Without the chance of precipitation from the source, the temperature takes the room the bars would have.
        double reserve = chances.Any(chance => chance is not null) ? Math.Min(62, band * .42) : Math.Min(12, band * .1);
        double top = bandTop + 14, bottom = Math.Max(top + 8, baseline - reserve);
        if (best >= 0)
        {
            double h = Math.Max(2, Math.Round(barMax * Math.Min(100, chances[best]!.Value) / 100));
            var figure = Words(WeatherText.Percent(chances[best]!.Value), 10.5, 14, Look.Accent);
            figure.Width = 40; figure.TextAlignment = TextAlignment.Center;
            Add(canvas, figure, Math.Clamp(X(best) - 20, 0, width - 40), baseline - h - 16);
        }
        else if (chances.Any(chance => chance is not null) && reserve >= 40 && !hours.Any(item => WeatherSummary.Wet(item.Hour)))
        {
            string words = fromNow && hours.Count >= 24 ? Loc.T("24 小时内无降水", "No rain in the next 24 hours")
                : !fromNow && start == now.Date && hours.Count >= 24 ? Loc.T("今天没有降水", "No rain today") : Loc.T("这段时间内无降水", "No rain in this time");
            var none = Words(words, 11, 14, Look.Tertiary);
            none.Width = width; none.TextAlignment = TextAlignment.Center;
            Add(canvas, none, 0, baseline - 26);
        }

        // The temperature: smoothed first where the source gives whole degrees only.
        var points = Smooth(temperatures);
        var known = points.Where(value => value is not null).Select(value => value!.Value).ToArray();
        double high = known.Length > 0 ? known.Max() : 0, low = known.Length > 0 ? known.Min() : 0;
        double Y(double value) => high - low < .01 ? (top + bottom) / 2 : top + (high - value) / (high - low) * (bottom - top);
        double ringY(int index) => points[index] is { } value ? Y(value) : double.NaN;
        // The curve before now at 40 % and without the fill under it; from now on with it.
        var primary = (Color)ColorConverter.ConvertFromString(Look.Primary);
        List<Point> Curve(Func<int, bool> take) { var list = new List<Point>(); for (int i = 0; i < points.Length; i++) if (take(i) && points[i] is { } value) list.Add(new Point(X(i), Y(value))); return list; }
        var before = Curve(i => i <= nowAt);
        if (before.Count >= 2)
            canvas.Children.Add(new Path { Data = SmoothPath(before), Stroke = UI.Brush(Look.Primary), StrokeThickness = 1.75, StrokeLineJoin = PenLineJoin.Round, Opacity = .4, IsHitTestVisible = false });
        var curve = Curve(i => i >= nowAt);
        if (curve.Count >= 2)
        {
            var line = SmoothPath(curve);
            var area = line.Clone();
            var figure = area.Figures[0];
            figure.Segments.Add(new LineSegment(new Point(curve[^1].X, bottom + 18), false));
            figure.Segments.Add(new LineSegment(new Point(curve[0].X, bottom + 18), false));
            figure.IsClosed = true;
            var fill = new LinearGradientBrush(Color.FromArgb((byte)(primary.A * .16), primary.R, primary.G, primary.B), Color.FromArgb(0, primary.R, primary.G, primary.B), 90);
            fill.MappingMode = BrushMappingMode.RelativeToBoundingBox;
            canvas.Children.Add(new Path { Data = area, Fill = fill, IsHitTestVisible = false });
            canvas.Children.Add(new Path { Data = line, Stroke = UI.Brush(Look.Primary), StrokeThickness = 1.75, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false });
        }
        // Away from now, a line at now with "现在" over it.
        if (!fromNow && nowAt >= 0 && nowAt < hours.Count)
        {
            double x = At(now.DateTime);
            Add(canvas, new Rectangle { Width = 1, Height = band, Fill = UI.Brush(AgendaDraw.Tint(Look.Primary, .5)) }, x - .5, bandTop);
            var label = Words(Loc.T("现在", "Now"), 11.5, 16, Look.Primary, FontWeights.SemiBold);
            label.Width = 60; label.TextAlignment = TextAlignment.Center;
            Add(canvas, label, Math.Clamp(x - 30, -12, width - 48), bandTop - 18);
        }
        var surface = UI.Brush(Look.Hex("surface"));
        for (int i = 0; i < hours.Count; i += 3)
        {
            if (temperatures[i] is { } value && !double.IsNaN(ringY(i)))
            {
                double y = ringY(i);
                var dot = new Ellipse { Width = small ? 6 : 6.5, Height = small ? 6 : 6.5, Fill = UI.Brush(Past(i) ? Look.Secondary : Look.Primary), Stroke = surface, StrokeThickness = 1.5 };
                Add(canvas, dot, X(i) - dot.Width / 2, y - dot.Height / 2);
                var degree = Words(Degree(value), small ? 11.5 : 12, 16, Past(i) ? Look.Tertiary : Look.Primary);
                degree.Width = 48; degree.TextAlignment = TextAlignment.Center;
                Add(canvas, degree, Math.Clamp(X(i) - 24, -10, width - 38), y - 23);
            }
            if (hours[i].Hour.Code is { } code)
                Add(canvas, new WeatherIcon(WeatherIcons.For(code, Daytime(s, hours[i].Time)), Inks, icon) { Opacity = Past(i) ? faded : 1 }, X(i) - icon / 2, 0);
            bool atNow = fromNow && i == 0;
            var label = Words(atNow ? Loc.T("现在", "Now") : WeatherText.Hour(hours[i].Time.Hour), 10.5, 14, atNow ? Look.Primary : Look.Secondary, atNow ? FontWeights.SemiBold : null);
            label.Width = 44; label.TextAlignment = TextAlignment.Center;
            Add(canvas, label, Math.Clamp(X(i) - 22, -12, width - 32), baseline + (small ? 4 : 6));
        }
        // The marks under the hours: the sunset and sunrise in the third color, the day in the second, each after a short line.
        double markTop = baseline + (small ? 20 : 24);
        var tick = UI.Brush(AgendaDraw.Tint(Look.Primary, .4));
        foreach (var (x, text, day) in lines.OrderBy(line => line.X))
        {
            Add(canvas, new Rectangle { Width = 1, Height = 4, Fill = UI.Brush(Look.Tertiary) }, x - .5, baseline);
            var mark = new Border { BorderBrush = tick, BorderThickness = new Thickness(1, 0, 0, 0), Height = 14, Padding = new Thickness(5, 0, 0, 0),
                Child = Words(text, 10.5, 14, day ? Look.Secondary : Look.Tertiary) };
            Add(canvas, mark, x - .5, markTop);
        }

        // The hour under the pointer.
        var hover = _hover = new Canvas { IsHitTestVisible = false, Width = width, Height = height };
        canvas.Children.Add(hover);
        canvas.MouseMove += (_, e) => Point(Math.Clamp((int)(e.GetPosition(canvas).X / slot), 0, hours.Count - 1));
        HoverHour = Point;
        void Point(int i)
        {
            if (hover.Tag is int shown && shown == i) return;
            hover.Tag = i;
            hover.Children.Clear();
            double x = X(i);
            Add(hover, new Rectangle { Width = 1, Height = Math.Max(0, baseline - bandTop - 8), Fill = UI.Brush(AgendaDraw.Tint(Look.Primary, .4)) }, x - .5, bandTop + 8);
            if (!double.IsNaN(ringY(i)))
            {
                var ring = new Ellipse { Width = 9, Height = 9, Fill = surface, Stroke = UI.Brush(Look.Primary), StrokeThickness = 2 };
                Add(hover, ring, x - 4.5, ringY(i) - 4.5);
            }
            var tip = HourTip(s, hours[i].Hour, hours[i].Time, temperatures[i], width);
            tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Add(hover, tip, Math.Clamp(x + 8.5, 0, Math.Max(0, width - tip.DesiredSize.Width)), icon + 6);
        }
        canvas.MouseLeave += (_, _) => { hover.Children.Clear(); hover.Tag = null; };
        System.Windows.Automation.AutomationProperties.SetName(canvas, Loc.T("未来 24 小时的气温与降水概率", "Temperature and chance of precipitation in the next 24 hours"));
        return canvas;
    }

    private static void Add(Canvas canvas, UIElement element, double x, double y)
    {
        Canvas.SetLeft(element, x); Canvas.SetTop(element, y);
        canvas.Children.Add(element);
    }

    // Whole degrees from the source make steps; a light average of each hour with its neighbours rounds them off.
    private static double?[] Smooth(double?[] values)
    {
        var known = values.Where(value => value is not null).Select(value => value!.Value).ToArray();
        if (known.Length < 3 || known.Any(value => Math.Abs(value - Math.Round(value)) > .001)) return values;
        var smooth = new double?[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            if (values[i] is not { } value) continue;
            double before = i > 0 && values[i - 1] is { } b ? b : value, after = i + 1 < values.Length && values[i + 1] is { } a ? a : value;
            smooth[i] = i == 0 ? value : (before + 2 * value + after) / 4;
        }
        return smooth;
    }

    // A smooth line through the points (a monotone cubic: no overshoot between two hours).
    private static PathGeometry SmoothPath(List<Point> points)
    {
        int n = points.Count;
        var slopes = new double[n];
        var d = new double[n - 1];
        for (int i = 0; i < n - 1; i++) d[i] = (points[i + 1].Y - points[i].Y) / (points[i + 1].X - points[i].X);
        slopes[0] = d[0]; slopes[n - 1] = d[n - 2];
        for (int i = 1; i < n - 1; i++) slopes[i] = d[i - 1] * d[i] <= 0 ? 0 : (d[i - 1] + d[i]) / 2;
        for (int i = 0; i < n - 1; i++)
        {
            if (Math.Abs(d[i]) < 1e-9) { slopes[i] = slopes[i + 1] = 0; continue; }
            double a = slopes[i] / d[i], b = slopes[i + 1] / d[i], h = a * a + b * b;
            if (h > 9) { double t = 3 / Math.Sqrt(h); slopes[i] = t * a * d[i]; slopes[i + 1] = t * b * d[i]; }
        }
        var figure = new PathFigure { StartPoint = points[0], IsFilled = true };
        for (int i = 0; i < n - 1; i++)
        {
            double dx = (points[i + 1].X - points[i].X) / 3;
            figure.Segments.Add(new BezierSegment(new Point(points[i].X + dx, points[i].Y + slopes[i] * dx), new Point(points[i + 1].X - dx, points[i + 1].Y - slopes[i + 1] * dx), points[i + 1], true));
        }
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return geometry;
    }

    // The tip of an hour: "16时  小雨 11°C  降水 80%  东北风 4 级  空气 优", and the humidity and amount where the source gives them.
    private FrameworkElement HourTip(WeatherSnapshot s, HourPoint hour, DateTime time, double? temperature, double room)
    {
        var line = new TextBlock { FontFamily = UI.PanelFont, FontSize = 11.5, LineHeight = 17, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Foreground = UI.Brush(Look.Primary), TextWrapping = TextWrapping.NoWrap };
        Typography.SetNumeralAlignment(line, FontNumeralAlignment.Tabular);
        line.Inlines.Add(new System.Windows.Documents.Run(WeatherText.Hour(time.Hour)) { FontWeight = FontWeights.SemiBold });
        var main = new List<string>();
        if (hour.Code is { } code) main.Add(WeatherText.Condition(code, Daytime(s, time)));
        if (temperature is not null) main.Add(Degree(temperature));
        if (main.Count > 0) line.Inlines.Add(new System.Windows.Documents.Run("　" + string.Join(" ", main)));
        var rest = new List<string>();
        if (hour.RainProb is { } chance) rest.Add(Loc.T("降水 ", "Precipitation ") + WeatherText.Percent(chance));
        if (WeatherText.Wind(hour.WindKmh, null, hour.WindDirDeg, null, Prefs.Wind, wind: true) is { } wind) rest.Add(wind);
        if (hour.Aqi is { } aqi) rest.Add(Loc.T("空气 ", "Air ") + WeatherText.AirLevel(aqi));
        if (hour.Humidity is { } humidity) rest.Add(Loc.T("湿度 ", "Humidity ") + WeatherText.Percent(humidity));
        if (hour.PrecipMm is { } amount && amount > 0) rest.Add(amount.ToString("0.#", CultureInfo.InvariantCulture) + " mm");
        // Readings that would not fit in the chart's width are left out from the end.
        var tip = new Border { Background = UI.Brush(Look.Hex("tooltip")), BorderBrush = UI.Brush(Look.Hex("tooltipBorder")), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(Look.Corner(6)), Padding = new Thickness(8, 3, 8, 3), Child = line };
        System.Windows.Documents.Run? extra = null;
        while (true)
        {
            if (extra is not null) line.Inlines.Remove(extra);
            extra = rest.Count > 0 ? new System.Windows.Documents.Run("　" + string.Join("　", rest)) { Foreground = UI.Brush(Look.Secondary) } : null;
            if (extra is not null) line.Inlines.Add(extra);
            tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (tip.DesiredSize.Width <= room || rest.Count == 0) break;
            rest.RemoveAt(rest.Count - 1);
        }
        return tip;
    }
}
