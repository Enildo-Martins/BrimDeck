using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using BrimDeck.Core;
namespace BrimDeck;

// "天气" (WeatherSettingsPage): the place (the current location and the saved cities, with the window that adds one), the units,
// the collapsed part, the two alerts and the source. Whether the weather page shows and its size are under 展开外观.
public sealed partial class SettingsWindow
{
    internal const int WeatherSettingsPage = 24;
    // The add-city window is asked for before the page is built (the weather page's "选择城市"): it opens once the page shows.
    private bool _weatherAddCityPending;
    private Window? _addCity;

    internal void OpenWeatherAddCity()
    {
        if (_page == WeatherSettingsPage && IsLoaded) { Dispatcher.BeginInvoke(ShowAddCity, System.Windows.Threading.DispatcherPriority.Loaded); return; }
        _weatherAddCityPending = true;
    }

    private void WeatherSettings()
    {
        var state = WeatherData.Load(() => S);
        var lifetime = new CancellationTokenSource();
        void Save() { try { _app.QueueSave(); } catch { } }
        void Notify() { foreach (var deck in _app.Decks) deck.WeatherSelectionChanged(); }

        // ---- 位置 ----
        SectionTitle(Loc.T("位置", "Location"));
        var located = TextLine("", 11.5, TextSecondary);
        located.TextWrapping = TextWrapping.Wrap;
        void ShowLocated()
        {
            var city = state.LocatedCity ?? (state.TrySnapshot(state.AutoKey, out var cached) ? new City(cached.Name, 0, 0) : null);
            if (city is null || City.FirstOf(city.Name) is "" or "当前位置") { located.Text = Loc.T("尚未定位", "Not located yet"); return; }
            var (name, parent) = WeatherView.PlaceNames(city.Name);
            string place = Loc.T(parent.Length > 0 ? parent + " " + name : name, parent.Length > 0 ? name + ", " + parent : name);
            located.Text = place + " · " + (WeatherData.LocatedByWindows ? Loc.T("由 Windows 定位确定", "Found by Windows location") : Loc.T("按网络地址估计", "Estimated from the network address"));
        }
        ShowLocated();
        var useLocation = SwitchRow(Loc.T("使用当前位置", "Use current location"), located, S.Weather.UseLocation, value =>
        {
            Change(s => { s.Weather.UseLocation = value; if (!value && s.WeatherSelected < 0 && s.WeatherCities.Count > 0) s.WeatherSelected = 0; });
            Notify();
        });
        var cityRows = new StackPanel();
        var add = ActionButton(Loc.T("添加城市", "Add city"), ShowAddCity);
        add.Style = (Style)FindResource("SettingsOutlineButton");
        add.HorizontalAlignment = HorizontalAlignment.Left;
        var addRow = new Border { Child = add, Padding = new Thickness(0, 10, 0, 10) };
        void FillCities()
        {
            cityRows.Children.Clear();
            var movable = new StackPanel();
            const double height = 45;
            foreach (var city in state.Cities.ToList())
            {
                var row = new Grid { Height = height, Background = Brushes.Transparent };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var grip = new GripHandle { Width = 22, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, HorizontalAlignment = HorizontalAlignment.Left, Child = Grip(TextTertiary) };
                row.Children.Add(grip);
                var levels = City.SplitLevels(city.Name);
                // The name and the levels above it, centred in the row by their ink.
                var words = new StackPanel { Orientation = Orientation.Horizontal };
                var named = new WeatherInkText(TextLine(levels.FirstOrDefault() ?? city.Name, 13, TextPrimary, FontWeights.SemiBold));
                words.Children.Add(named);
                string above = string.Join(" · ", levels.Skip(1).Take(Math.Max(0, levels.Length - 2)));
                if (above.Length > 0)
                {
                    // The levels above, smaller, on the name's baseline.
                    var parent = TextLine(above, 12, TextSecondary); parent.TextTrimming = TextTrimming.CharacterEllipsis;
                    words.Children.Add(new WeatherInkText(parent) { Margin = new Thickness(12, 0, 0, 0), BaselineWith = named });
                }
                Grid.SetColumn(words, 1); row.Children.Add(words);
                var remove = new Button { Style = (Style)FindResource("SettingsGlyphButton"), ToolTip = Loc.T("删除城市", "Remove city"), Width = 28, Height = 28, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
                var cross = Stroke("M 0,0 L 9,9 M 9,0 L 0,9", 9, 9, TextSecondary);
                cross.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
                remove.Content = cross;
                AutomationProperties.SetName(remove, Loc.T("删除 ", "Remove ") + city.Name);
                remove.Click += (_, _) =>
                {
                    int at = state.Cities.IndexOf(city);
                    if (at < 0) return;
                    state.Cities.RemoveAt(at);
                    if (state.Selected == at) state.Selected = S.Weather.UseLocation || state.Cities.Count == 0 ? -1 : 0;
                    else if (state.Selected > at) state.Selected--;
                    Save(); Notify(); FillCities();
                };
                Grid.SetColumn(remove, 2); row.Children.Add(remove);
                var frame = new Border { Child = row, Height = height, Tag = city, RenderTransform = new TranslateTransform(), BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 1, 0, 0), Background = Brushes.Transparent };
                movable.Children.Add(frame);
                AttachDrag(grip, city.Name, () => movable, height, list =>
                {
                    var current = state.Selected >= 0 && state.Selected < state.Cities.Count ? state.Cities[state.Selected] : null;
                    state.Cities = list.Children.OfType<Border>().Select(item => (City)item.Tag).ToList();
                    state.Selected = current is null ? -1 : state.Cities.IndexOf(current);
                    Save(); Notify();
                });
            }
            cityRows.Children.Add(movable);
            add.IsEnabled = state.Cities.Count < DeckSettings.MaxWeatherCities;
            ToolTipService.SetShowOnDisabled(add, true);
            add.ToolTip = add.IsEnabled ? null : Loc.T($"最多保存 {DeckSettings.MaxWeatherCities} 个城市，请先删除一个。", $"At most {DeckSettings.MaxWeatherCities} cities can be saved. Remove one first.");
            addRow.BorderBrush = UI.Brush(_palette.RowDivider); addRow.BorderThickness = new Thickness(0, state.Cities.Count > 0 ? 1 : 0, 0, 0);
        }
        _fillWeatherCities = FillCities;
        FillCities();
        var group = new StackPanel();
        group.Children.Add(useLocation);
        group.Children.Add(cityRows);
        group.Children.Add(addRow);
        Target.Children.Add(new Border { Child = group, BorderBrush = UI.Brush(Divider), BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 0, 0, 28) });

        var preview = new Border { Height = 64, CornerRadius = new CornerRadius(8), Background = UI.Brush(_palette.Inset), Margin = new Thickness(0, 0, 0, 8), IsHitTestVisible = false };

        // ---- 显示 ----
        SectionTitle(Loc.T("显示", "Display"));
        Group(Row(Loc.T("温度单位", "Temperature unit"), ProfileCombo(Loc.T("温度单位", "Temperature unit"), [Loc.T("摄氏度 °C", "Celsius °C"), Loc.T("华氏度 °F", "Fahrenheit °F")],
                (int)S.Weather.Temperature, index => { Change(s => s.Weather.Temperature = (TemperatureUnit)index); FillPreview(); }, 160)),
            Row(Loc.T("风速单位", "Wind speed unit"), ProfileCombo(Loc.T("风速单位", "Wind speed unit"), [Loc.T("风力等级", "Beaufort scale"), "km/h", "m/s", "mph"],
                (int)S.Weather.Wind, index => Change(s => s.Weather.Wind = (WindUnit)index), 160)));

        // ---- 收起时 ----
        SectionTitle(Loc.T("收起时", "When collapsed"), ActionButton(Loc.T("在“收起外观”中添加天气", "Add weather in Collapsed view"), () => ShowPage(1)));
        AutomationProperties.SetName(preview, Loc.T("收起时的预览", "Preview of the island"));
        // A still preview with invented weather: what the choices below make of the collapsed part.
        void FillPreview()
        {
            var look = PanelTheme.Main;
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var clock = UI.Centered(DateTime.Now.ToString("HH:mm"), 12.5, look.Secondary);
            row.Children.Add(new WeatherInkText(clock) { Height = 16 });
            var badge = CompactWeatherBadge.Build(Loc.T("五常街道 · 余杭区", "San Francisco · California"), 13, 12, 2, true, S.Weather, 1, look.Primary, look.Secondary, new WeatherInks(look),
                VisualTreeHelper.GetDpi(preview).DpiScaleX);
            badge.Margin = new Thickness(14, 0, 0, 0);
            row.Children.Add(badge);
            preview.Child = new Border
            {
                Background = UI.Brush(look.Hex("surface")), CornerRadius = new CornerRadius(16), Height = 32, Padding = new Thickness(14, 0, 14, 0),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = row
            };
        }
        FillPreview();
        Target.Children.Add(preview);
        Group(Toggle(Loc.T("位置名称", "Place name"), S.Weather.CompactCity, value => { Change(s => s.Weather.CompactCity = value); FillPreview(); }),
            Toggle(Loc.T("天气名称", "Condition"), S.Weather.CompactCondition, value => { Change(s => s.Weather.CompactCondition = value); FillPreview(); }),
            Row(Loc.T("温度", "Temperature"), ProfileCombo(Loc.T("温度", "Temperature"), [Loc.T("实际温度", "Actual"), Loc.T("体感温度", "Feels like")],
                S.Weather.CompactFeelsLike ? 1 : 0, index => { Change(s => s.Weather.CompactFeelsLike = index == 1); FillPreview(); }, 160)));

        // ---- 提醒 ----
        SectionTitle(Loc.T("提醒", "Alerts"));
        Group(SwitchRow(Loc.T("气象预警", "Weather warnings"), Note(Loc.T("面板上显示的位置发布新的预警时提醒。", "When a new warning is issued for the place the panel shows.")),
                S.Weather.Warnings, value => { Change(s => s.Weather.Warnings = value); Notify(); }),
            SwitchRow(Loc.T("降雨提醒", "Rain alerts"), Note(Loc.T("两小时内将要下雨或下雪时提醒一次。", "Once when rain or snow is to start within two hours.")),
                S.Weather.RainAlerts, value => { Change(s => s.Weather.RainAlerts = value); Notify(); }));

        // ---- 数据来源 ----
        SectionTitle(Loc.T("数据来源", "Data source"));
        string[] sources = [BrimDeck.Core.WeatherSettings.AutoSource, HeFengSource.Id, "openmeteo"];
        var source = Row(Loc.T("来源", "Source"), ProfileCombo(Loc.T("来源", "Source"), [Loc.T("自动", "Automatic"), WeatherSources.Name(HeFengSource.Id), "Open-Meteo"],
                Math.Max(0, Array.IndexOf(sources, S.Weather.Source)), index => { Change(s => s.Weather.Source = sources[index]); Notify(); }, 160),
            Note(Loc.T("选“自动”时，设置了和风天气就用和风天气，否则用 Open-Meteo。", "With Automatic, QWeather is used once it is set up, otherwise Open-Meteo.")));
        var dot = new Ellipse { Width = 7, Height = 7, StrokeThickness = 1.5, VerticalAlignment = VerticalAlignment.Center };
        var status = TextLine("", 11.5, TextSecondary);
        var statusText = new WeatherInkText(status) { Height = 28, Margin = new Thickness(6, 0, 16, 0) };
        void ShowStatus()
        {
            var check = HeFengMonitor.Current;
            var (text, color, filled) = !S.Weather.HeFengReady ? (Loc.T("未设置", "Not set up"), TextTertiary, false)
                : check.State switch
                {
                    HeFengState.Connected => (Loc.T("连接正常", "Connected"), _palette.Positive, true),
                    HeFengState.Failed => (Loc.T("连接失败", "Connection failed"), _palette.Negative, true),
                    _ => (Loc.T("已设置", "Set up"), TextSecondary, true)
                };
            status.Text = text; status.Foreground = UI.Brush(TextSecondary);
            dot.Stroke = UI.Brush(color); dot.Fill = filled ? UI.Brush(color) : Brushes.Transparent;
            status.ToolTip = check.State is HeFengState.Failed or HeFengState.NotSent ? check.Detail : null;
        }
        void OnStatus(HeFengCheck _) { if (!Dispatcher.CheckAccess()) Dispatcher.BeginInvoke(ShowStatus); else ShowStatus(); }
        ShowStatus();
        var fill = ActionButton(Loc.T("设置", "Set up"), () => { ShowHeFengDialog(); ShowStatus(); });
        fill.Style = (Style)FindResource("SettingsOutlineButton");
        var hefengControls = new StackPanel { Orientation = Orientation.Horizontal };
        hefengControls.Children.Add(dot); hefengControls.Children.Add(statusText); hefengControls.Children.Add(fill);
        var hefeng = Row(WeatherSources.Name(HeFengSource.Id), hefengControls,
            Note(Loc.T("可选。需要你自己在和风天气申请的 API Host 与 API Key，能提供气象预警、分钟降水和生活指数。", "Optional. Needs your own QWeather API host and API key, and adds weather warnings, minute-by-minute precipitation and lifestyle indices.")));
        Group(source, hefeng);

        // The place found as the page opens: the row under "使用当前位置" says where and how.
        async Task LocateAsync()
        {
            try
            {
                var city = await WeatherData.LocateAsync(S.Weather, lifetime.Token);
                if (city is null || lifetime.IsCancellationRequested) return;
                state.LocatedCity = city;
                WeatherLive.Located(city);
                ShowLocated();
            }
            catch { }
        }
        if (S.Weather.UseLocation) _ = LocateAsync();
        HeFengMonitor.Changed += OnStatus;
        cityRows.Unloaded += (_, _) => { HeFengMonitor.Changed -= OnStatus; lifetime.Cancel(); lifetime.Dispose(); _fillWeatherCities = null; };
        if (_weatherAddCityPending)
        {
            _weatherAddCityPending = false;
            Dispatcher.BeginInvoke(ShowAddCity, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    // The saved cities' rows of the page on screen, filled again after a city is added.
    private Action? _fillWeatherCities;

    private TextBlock Note(string text)
    {
        var note = TextLine(text, 11.5, TextSecondary);
        note.TextWrapping = TextWrapping.Wrap;
        return note;
    }

    // A switch with its title and a line under it, as the rows with a description are.
    private Grid SwitchRow(string title, TextBlock note, bool value, Action<bool> changed)
    {
        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = value, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, title);
        toggle.Checked += (_, _) => changed(true); toggle.Unchecked += (_, _) => changed(false);
        return Row(title, toggle, note);
    }

    // ---- The window that adds a city ----

    // The close button at the top right, the search box, the results (the name and the levels above it; a click adds the place),
    // and at the foot what to do when nothing is found.
    private void ShowAddCity()
    {
        if (_addCity is { IsVisible: true } open) { open.Activate(); return; }
        var shell = SyncDialog(Loc.T("添加城市", "Add city"), 520);
        _addCity = shell.Window;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_app.Lifetime.Token);
        shell.Window.Closed += (_, _) => { stop.Cancel(); _addCity = null; };
        var box = FillAddCity(shell.Body, shell.Window.Close, stop.Token);
        shell.Window.Loaded += (_, _) => box.Focus();
        shell.Window.ShowDialog();
    }

    // The window's body: the search box, the places found and, under a line, the next level of the first in three columns. The first
    // place starts chosen, marked by the hover fill and an Enter key: Enter or a click adds the chosen one, the arrow keys move the
    // choice. Each place shows its full name, the levels above it and what it is (城市, 区县, 街道, 乡镇, 村, or abroad its country);
    // one saved already says so and cannot be chosen. No words besides. query and found: words already typed with their results
    // (the README renderer's), searched for nothing.
    private TextBox FillAddCity(StackPanel body, Action close, CancellationToken stop, string query = "", PlaceResults? found = null)
    {
        var box = new TextBox { Style = (Style)FindResource("SettingsField"), Height = 36, Padding = new Thickness(30, 0, 30, 0), VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, Loc.T("搜索城市", "Search for a city"));
        var glass = new Grid { Width = 15, Height = 15, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11, 0, 0, 0), IsHitTestVisible = false };
        glass.Children.Add(new Ellipse { Width = 10, Height = 10, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Stroke = UI.Brush(TextSecondary), StrokeThickness = 1.3 });
        glass.Children.Add(new Line { X1 = 8, Y1 = 8, X2 = 13, Y2 = 13, Stroke = UI.Brush(TextSecondary), StrokeThickness = 1.3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        var turn = new RotateTransform();
        var spinner = new Path { Data = Geometry.Parse("M 8,1.6 A 6.4,6.4 0 1 1 1.6,8"), Stroke = (Brush)FindResource("SettingsAccent"), StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round,
            Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
            IsHitTestVisible = false, Visibility = Visibility.Collapsed, RenderTransformOrigin = new Point(.5, .5), RenderTransform = turn };
        var field = new Grid { Children = { box, glass, spinner } };
        body.Children.Add(field);
        // The rows reach 8 past the field on each side, their words 8 in from their rounded fill: the list itself is wider, not its
        // rows, which the list's viewport would cut at its edges. It scrolls inside the window, its foot fading.
        var list = new StackPanel();
        var results = new ScrollViewer { Style = (Style)FindResource("SettingsScrollViewer"), Content = list, Height = 6 * 50, Focusable = false, Margin = new Thickness(-8, 10, -8, 0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        void Fade()
        {
            bool more = results.ScrollableHeight > 0 && results.VerticalOffset < results.ScrollableHeight - .5;
            if (!more) { results.OpacityMask = null; return; }
            var mask = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            mask.GradientStops.Add(new GradientStop(Colors.Black, 0));
            mask.GradientStops.Add(new GradientStop(Colors.Black, Math.Max(0, 1 - 20 / Math.Max(1, results.ActualHeight))));
            mask.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
            results.OpacityMask = mask;
        }
        results.ScrollChanged += (_, _) => Fade(); results.SizeChanged += (_, _) => Fade();
        body.Children.Add(results);
        var state = WeatherData.Load(() => S);
        CancellationTokenSource? pending = null;
        void Searching(bool on)
        {
            spinner.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on && Soft.Enabled) turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(750)) { RepeatBehavior = RepeatBehavior.Forever });
            else { turn.BeginAnimation(RotateTransform.AngleProperty, null); turn.Angle = 0; }
        }
        // The places that can be chosen, in the order the arrow keys go through them, and the one chosen.
        var choices = new List<(Border Face, Place Place)>();
        int chosen = -1;
        void Choose(int index)
        {
            for (int i = 0; i < choices.Count; i++) choices[i].Face.Background = i == index ? (Brush)FindResource("SettingsFillHover") : Brushes.Transparent;
            foreach (var (face, _) in choices) if (face.Tag is FrameworkElement key) key.Visibility = Visibility.Collapsed;
            chosen = index;
            if (index < 0 || index >= choices.Count) return;
            if (choices[index].Face.Tag is FrameworkElement mark) mark.Visibility = Visibility.Visible;
            choices[index].Face.BringIntoView();
        }
        void Message(string text)
        {
            list.Children.Clear(); choices.Clear(); chosen = -1;
            var words = TextLine(text, 12, TextSecondary); words.Margin = new Thickness(8, 8, 8, 0); words.TextWrapping = TextWrapping.Wrap;
            list.Children.Add(words);
        }
        string Kind(Place place) => place.Kind switch
        {
            PlaceKind.City => Loc.T("城市", "City"), PlaceKind.County => Loc.T("区县", "District"), PlaceKind.Street => Loc.T("街道", "Subdistrict"),
            PlaceKind.Town => Loc.T("乡镇", "Town"), PlaceKind.Village => Loc.T("村", "Village"), _ => place.Country
        };
        // The levels above, from the largest in Chinese ("浙江省 · 杭州市 · 余杭区") and from the smallest in English, with commas.
        string Above(Place place) => Loc.IsEnglish ? string.Join(", ", place.Above.Reverse()) : string.Join(" · ", place.Above);
        bool Saved(Place place) => state.Cities.Any(city => city.Name == place.ToCity().Name);
        void Add(Place place)
        {
            var city = place.ToCity();
            if (Saved(place) || state.Cities.Count >= DeckSettings.MaxWeatherCities) return;
            state.Cities.Add(city);
            _app.QueueSave();
            foreach (var deck in _app.Decks) deck.WeatherSelectionChanged();
            _fillWeatherCities?.Invoke();
            close();
        }
        // A face that lights under the pointer as the chosen one does, and adds its place on a click.
        Border Face(FrameworkElement content, Place place, double height, FrameworkElement? mark = null)
        {
            var face = new Border { Child = content, Height = height, Padding = new Thickness(8, 0, 8, 0), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent, Tag = mark };
            AutomationProperties.SetName(face, (Saved(place) ? Loc.T("已添加 ", "Added ") : Loc.T("添加 ", "Add ")) + place.ToCity().Name);
            if (Saved(place)) return face;
            if (state.Cities.Count >= DeckSettings.MaxWeatherCities)
            {
                face.Opacity = .5;
                face.ToolTip = Loc.T($"最多保存 {DeckSettings.MaxWeatherCities} 个城市，请先删除一个。", $"At most {DeckSettings.MaxWeatherCities} cities can be saved. Remove one first.");
                return face;
            }
            int index = choices.Count;
            choices.Add((face, place));
            face.Cursor = Cursors.Hand;
            face.MouseEnter += (_, _) => Choose(index);
            face.MouseLeftButtonUp += (_, _) => Add(place);
            return face;
        }
        void Show(PlaceResults found)
        {
            list.Children.Clear(); choices.Clear(); chosen = -1;
            if (found.Places.Count == 0 && found.Below.Count == 0) { Message(Loc.T("没有找到这个地点。", "No place of this name was found.")); return; }
            foreach (var place in found.Places)
            {
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var name = TextLine(place.Name, 13, TextPrimary, FontWeights.SemiBold); name.TextTrimming = TextTrimming.CharacterEllipsis;
                words.Children.Add(name);
                if (Above(place) is { Length: > 0 } above) { var line = TextLine(above, 12, TextSecondary); line.TextTrimming = TextTrimming.CharacterEllipsis; words.Children.Add(line); }
                grid.Children.Add(words);
                bool saved = Saved(place);
                var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
                right.Children.Add(TextLine(saved ? Loc.T("已添加", "Added") : Kind(place), 12, TextTertiary));
                // The Enter key on the chosen row.
                var keyWord = TextLine("Enter", 10.5, TextSecondary); keyWord.VerticalAlignment = VerticalAlignment.Center;
                var key = new Border { BorderBrush = (Brush)FindResource("SettingsBorder"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 0, 5, 0),
                    Height = 18, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, Child = keyWord };
                right.Children.Add(key);
                Grid.SetColumn(right, 1); grid.Children.Add(right);
                list.Children.Add(Face(grid, place, 50, key));
            }
            if (found.Below.Count > 0)
            {
                // The next level under a line, three to a row, 30 high, the names alone (their own suffixes say what they are).
                list.Children.Add(new Border { Height = 1, Background = (Brush)FindResource("SettingsBorder"), Margin = new Thickness(8, 6, 8, 6) });
                var cells = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
                foreach (var place in found.Below)
                {
                    var name = TextLine(place.Name, 12.5, Saved(place) ? TextTertiary : TextPrimary); name.VerticalAlignment = VerticalAlignment.Center; name.TextTrimming = TextTrimming.CharacterEllipsis;
                    cells.Children.Add(Face(name, place, 30));
                }
                list.Children.Add(cells);
            }
            results.ScrollToTop();
            Choose(choices.Count > 0 ? 0 : -1);
        }
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Down && choices.Count > 0) { Choose(Math.Min(choices.Count - 1, chosen + 1)); e.Handled = true; }
            else if (e.Key == Key.Up && choices.Count > 0) { Choose(Math.Max(0, chosen - 1)); e.Handled = true; }
            else if (e.Key == Key.Enter && chosen >= 0 && chosen < choices.Count) { Add(choices[chosen].Place); e.Handled = true; }
        };
        if (found is not null) { box.Text = query; Show(found); return box; }
        box.TextChanged += async (_, _) =>
        {
            pending?.Cancel(); pending?.Dispose();
            pending = CancellationTokenSource.CreateLinkedTokenSource(stop);
            var token = pending.Token;
            string words = box.Text.Trim();
            if (words.Length == 0) { list.Children.Clear(); choices.Clear(); chosen = -1; Searching(false); return; }
            Searching(true);
            try
            {
                // 400 after the last key; a newer search cancels this one, the same words come from the cache.
                await Task.Delay(400, token);
                var places = await WeatherData.SearchPlaces(words, token);
                if (token.IsCancellationRequested) return;
                Show(places);
            }
            catch (OperationCanceledException) { return; }
            catch (WeatherData.SearchUnavailable) { if (!token.IsCancellationRequested) Message(Loc.T("搜索暂时不可用，请稍后再试。", "The search is unavailable for now. Try again later.")); }
            catch { if (!token.IsCancellationRequested) Message(Loc.T("搜索失败，请稍后重试。", "The search failed. Try again later.")); }
            finally { if (!token.IsCancellationRequested) Searching(false); }
        };
        return box;
    }


    // ---- QWeather ----

    // The window for QWeather's API host and key, with the test of the connection.
    private void ShowHeFengDialog()
    {
        var shell = SyncDialog(WeatherSources.Name(HeFengSource.Id), 460);
        // The steps in the console, by the names QWeather's own documents give its pages.
        string[] steps = Loc.IsEnglish
            ? ["Sign in to the QWeather console (console.qweather.com). Under Project Management, open a project (create one if there is none), choose Create credential in its credentials, pick API KEY as the authentication method and create it. Copy the API key it shows.",
               "On the console's Settings page, copy your API host. It looks like h2a9cf3mhs.xy.qweatherapi.com.",
               "Paste both below. They are saved when this window closes; the key is stored encrypted on this PC."]
            : ["登录和风天气控制台（console.qweather.com），在“项目管理”中打开一个项目（没有时先创建），在凭据设置区域点“创建凭据”，身份认证方式选“API KEY”后创建，复制显示的 API KEY。",
               "在控制台的“设置”页复制 API Host，形如 h2a9cf3mhs.xy.qweatherapi.com。",
               "把两项粘贴到下面。关闭窗口时保存，密钥加密保存在本机。"];
        var list = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        for (int i = 0; i < steps.Length; i++)
        {
            var step = new Grid { Margin = new Thickness(0, i > 0 ? 6 : 0, 0, 0) };
            step.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            step.ColumnDefinitions.Add(new ColumnDefinition());
            step.Children.Add(TextLine((i + 1) + ".", 12, TextSecondary));
            var words = TextLine(steps[i], 12, TextSecondary); words.TextWrapping = TextWrapping.Wrap;
            Grid.SetColumn(words, 1); step.Children.Add(words);
            list.Children.Add(step);
        }
        shell.Body.Children.Add(list);
        FrameworkElement Field(string label, Control input)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            var caption = TextLine(label, 12, TextSecondary); caption.Margin = new Thickness(0, 0, 0, 6);
            cell.Children.Add(caption); cell.Children.Add(input);
            return cell;
        }
        var host = new TextBox { Style = (Style)FindResource("SettingsField"), Text = S.Weather.HeFengHost };
        shell.Body.Children.Add(Field("API Host", host));
        var key = new PasswordBox { Style = (Style)FindResource("SettingsPassword"), MaxLength = 4096 };
        string saved = "";
        try { saved = WeatherSecrets.Key; key.Password = saved; }
        catch
        {
            key.IsEnabled = false;
            shell.Body.Children.Add(TextLine(Loc.T("无法读取已保存的密钥。请检查密钥文件后重新打开设置。", "The saved key cannot be read. Check the key file, then open the settings again."), 11, TextSecondary));
        }
        // Saved once, when the window closes or before a test, and only what changed; the panels read again then.
        bool Save()
        {
            bool changed = false;
            if (host.Text.Trim() != S.Weather.HeFengHost) { S.Weather.HeFengHost = host.Text.Trim(); changed = true; }
            if (key.IsEnabled && key.Password != saved)
            {
                try { WeatherSecrets.Write(key.Password); saved = key.Password; changed = true; }
                catch { MessageBox.Show(shell.Window, Loc.T("密钥保存失败。请检查写入权限后重试。", "The key could not be saved. Check the write permissions and try again.")); }
            }
            if (!changed) return false;
            _app.QueueSave(); HeFengMonitor.Invalidate();
            foreach (var deck in _app.Decks) deck.WeatherSelectionChanged();
            return true;
        }
        shell.Window.Closed += (_, _) => Save();
        shell.Body.Children.Add(Field("API Key", key));
        var result = TextLine("", 11.5, TextSecondary); result.TextWrapping = TextWrapping.Wrap; result.VerticalAlignment = VerticalAlignment.Center; result.Margin = new Thickness(12, 0, 0, 0);
        var test = ActionButton(Loc.T("测试连接", "Test connection"), () => { });
        test.Style = (Style)FindResource("SettingsOutlineButton");
        test.Click += async (_, _) =>
        {
            Save();
            test.IsEnabled = false; result.Text = Loc.T("正在测试…", "Testing…"); result.Foreground = UI.Brush(TextSecondary);
            HeFengCheck check;
            try { check = await HeFengSource.ProbeAsync(S.Weather, _app.Lifetime.Token); }
            catch { check = new(HeFengState.Failed, Loc.T("无法完成测试", "The test could not complete"), default); }
            test.IsEnabled = true;
            (result.Text, result.Foreground) = check.State == HeFengState.Connected
                ? (Loc.T("连接正常", "Connected"), UI.Brush(_palette.Positive))
                : (check.Detail, UI.Brush(check.State == HeFengState.Failed ? _palette.Negative : TextSecondary));
        };
        var testRow = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(test, Dock.Left); testRow.Children.Add(test); testRow.Children.Add(result);
        shell.Body.Children.Add(testRow);
        shell.Window.ShowDialog();
    }

    private void WeatherSizeControls()
    {
        var dimensions = new Grid { Margin = new Thickness(0, 8, 0, 0) }; dimensions.ColumnDefinitions.Add(new()); dimensions.ColumnDefinitions.Add(new());
        var width = Dimension(Loc.T("宽度", "Width"), S.WeatherWidth, 440, 1200, value => Resize(s => s.WeatherWidth = value, DeckPage.Weather)); width.Margin = new Thickness(0, 0, 20, 0); dimensions.Children.Add(width);
        var height = Dimension(Loc.T("高度", "Height"), S.WeatherHeight, 140, 400, value => Resize(s => s.WeatherHeight = value, DeckPage.Weather)); height.Margin = new Thickness(20, 0, 0, 0); Grid.SetColumn(height, 1); dimensions.Children.Add(height);
        Target.Children.Add(dimensions);
    }
}
