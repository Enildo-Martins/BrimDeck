using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BrimDeck.Core;
using Microsoft.Win32;

namespace BrimDeck;

// Chooses apps to add to the apps page: every app of the Start menu (Windows' own list, shell:AppsFolder), Store apps such as
// Teams and Steam games without a shortcut included, with a search; or any file. Several can be ticked; they are added at the
// end, or at the start when asked.
internal sealed class AppPickerWindow : Window
{
    private readonly record struct Installed(string Name, string Path, string Icon, bool Steam);

    private static AppPickerWindow? _open;
    private readonly Action<List<AppShortcut>, bool> _done;
    private readonly HashSet<string> _have;
    private readonly HashSet<int> _haveGames;
    private readonly HashSet<string> _picked = new(StringComparer.OrdinalIgnoreCase);
    private readonly StackPanel _list = new();
    private readonly ScrollViewer _scroll;
    private readonly TextBox _search;
    private readonly TextBlock _count;
    private readonly ToggleButton _atStart;
    private readonly Button _add;
    private readonly List<(Image Image, string Path)> _icons = [];
    private List<Installed> _apps = [];
    private bool _read;

    private static readonly Brush Surface = Frozen("#FF1C1C1E"), Line = Frozen("#26FFFFFF"), Text = Frozen("#FFF2F2F2"), Soft = Frozen("#FFA0A0A6"),
        Chosen = Frozen("#2E5B8CFF"), Accent = Frozen("#FF3F74F2"), Field = Frozen("#FF2C2C2F"), Box = Frozen("#FF6E6E74");
    private static Brush Frozen(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }

    // Real buttons, so that the keyboard reaches them and a press never falls through to the window behind, which moves with it.
    private static readonly Lazy<ControlTemplate> Rounded = new(() => (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ButtonBase">
          <Border x:Name="Face" Background="{TemplateBinding Background}" CornerRadius="8" SnapsToDevicePixels="True">
            <Border x:Name="Over" Background="Transparent" CornerRadius="8" BorderThickness="1.5" BorderBrush="Transparent">
              <ContentPresenter Margin="{TemplateBinding Padding}" HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" VerticalAlignment="Center"/>
            </Border>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Over" Property="Background" Value="#14FFFFFF"/></Trigger>
            <Trigger Property="IsPressed" Value="True"><Setter TargetName="Over" Property="Background" Value="#26FFFFFF"/></Trigger>
            <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Over" Property="BorderBrush" Value="#B05B8CFF"/></Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter TargetName="Face" Property="Opacity" Value="0.45"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """));

    public static void Show(Window? owner, IEnumerable<AppShortcut> have, Action<List<AppShortcut>, bool> done)
    {
        if (_open is not null) { _open.Activate(); return; }
        _open = new AppPickerWindow(have, done) { Owner = owner };
        _open.Closed += (_, _) => _open = null;
        _open.Show();
        _open.Activate();
    }

    private AppPickerWindow(IEnumerable<AppShortcut> have, Action<List<AppShortcut>, bool> done)
    {
        _done = done;
        var listed = have.Select(s => s.Path).ToList();
        _have = new HashSet<string>(listed, StringComparer.OrdinalIgnoreCase);
        _haveGames = [.. listed.Select(AppPresence.GameOf).OfType<int>()];
        Title = Loc.T("添加应用", "Add apps");
        Width = 500; Height = Math.Min(660, SystemParameters.WorkArea.Height - 40); WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
        Topmost = true; ShowInTaskbar = true; UseLayoutRounding = true;
        FontFamily = (FontFamily)Application.Current.FindResource("FontPanel");
        // The app's scroll bar takes its handle from the panel's theme, which may be a light one.
        Resources["PanelScrollThumb"] = Frozen("#FF8A8A90"); Resources["PanelScrollThumbRest"] = .75;

        var frame = new Border { Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14) };
        var root = new Grid();
        foreach (var height in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            root.RowDefinitions.Add(new RowDefinition { Height = height });

        // The title row, which also moves the window.
        var head = new Grid { Background = Brushes.Transparent };
        head.ColumnDefinitions.Add(new ColumnDefinition()); head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel { Margin = new Thickness(20, 16, 12, 14) };
        titles.Children.Add(new TextBlock { Text = Loc.T("添加应用", "Add apps"), FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Text });
        titles.Children.Add(new TextBlock { Text = Loc.T("选择要显示在应用页上的应用和游戏", "Choose the apps and games for the apps page"), FontSize = 12, Foreground = Soft, Margin = new Thickness(0, 3, 0, 0) });
        head.Children.Add(titles);
        var close = IconButton("\uE8BB", Loc.T("关闭", "Close"), 34);
        close.Margin = new Thickness(0, 12, 12, 0); close.VerticalAlignment = VerticalAlignment.Top;
        close.Click += (_, _) => Close();
        Grid.SetColumn(close, 1); head.Children.Add(close);
        head.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        root.Children.Add(head);

        var searchBox = new Grid { Margin = new Thickness(20, 0, 20, 10), Height = 38 };
        _search = new TextBox
        {
            Background = Brushes.Transparent, Foreground = Text, CaretBrush = Text, BorderThickness = new Thickness(0), Padding = new Thickness(0), FontSize = 13.5,
            Margin = new Thickness(36, 0, 36, 0), VerticalContentAlignment = VerticalAlignment.Center, FocusVisualStyle = null
        };
        string find = Loc.T("搜索应用", "Search apps");
        AutomationProperties.SetName(_search, find);
        var field = new Border { CornerRadius = new CornerRadius(8), Background = Field, BorderBrush = Line, BorderThickness = new Thickness(1), Cursor = Cursors.IBeam };
        field.MouseLeftButtonDown += (_, e) => { _search.Focus(); e.Handled = true; };
        searchBox.Children.Add(field);
        searchBox.Children.Add(new TextBlock { Text = "\uE721", FontSize = 13, Foreground = Soft, Margin = new Thickness(13, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, FontFamily = Icons });
        var hint = new TextBlock { Text = find, FontSize = 13.5, Foreground = Soft, Margin = new Thickness(38, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        searchBox.Children.Add(hint);
        searchBox.Children.Add(_search);
        var clear = IconButton("\uE894", Loc.T("清除", "Clear"), 28);
        clear.HorizontalAlignment = HorizontalAlignment.Right; clear.Margin = new Thickness(0, 0, 5, 0); clear.Visibility = Visibility.Collapsed;
        clear.Click += (_, _) => { _search.Clear(); _search.Focus(); };
        searchBox.Children.Add(clear);
        _search.TextChanged += (_, _) =>
        {
            bool empty = _search.Text.Length == 0;
            hint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed; clear.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            Fill();
        };
        Grid.SetRow(searchBox, 1); root.Children.Add(searchBox);

        _scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Margin = new Thickness(12, 0, 8, 0) };
        Say(Loc.T("正在读取应用…", "Reading apps…"));
        Grid.SetRow(_scroll, 2); root.Children.Add(_scroll);

        // Under a line: where they go and how many are chosen, then the buttons, each in a row of its own.
        var foot = new StackPanel();
        var options = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        options.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); options.ColumnDefinitions.Add(new ColumnDefinition());
        string first = Loc.T("放在最前面", "Put them first");
        var (tick, mark) = Tick();
        var place = new StackPanel { Orientation = Orientation.Horizontal };
        place.Children.Add(tick);
        place.Children.Add(new TextBlock { Text = first, FontSize = 12.5, Foreground = Text, Margin = new Thickness(9, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center });
        _atStart = new ToggleButton { Template = Rounded.Value, Background = Brushes.Transparent, Content = place, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(-7, 0, 0, 0), Cursor = Cursors.Hand, FocusVisualStyle = null };
        AutomationProperties.SetName(_atStart, first);
        _atStart.Checked += (_, _) => Ticked(tick, mark, true); _atStart.Unchecked += (_, _) => Ticked(tick, mark, false);
        options.Children.Add(_atStart);
        _count = new TextBlock { FontSize = 12, Foreground = Soft, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(_count, 1); options.Children.Add(_count);
        foot.Children.Add(options);
        var buttons = new Grid();
        foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto }) buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var browse = TextButton(Loc.T("选择文件…", "Choose a file…"), primary: false);
        browse.Click += (_, _) => Browse();
        buttons.Children.Add(browse);
        var cancel = TextButton(Loc.T("取消", "Cancel"), primary: false);
        cancel.Click += (_, _) => Close();
        Grid.SetColumn(cancel, 2); buttons.Children.Add(cancel);
        _add = TextButton("", primary: true);
        _add.Margin = new Thickness(8, 0, 0, 0); _add.MinWidth = 110;
        _add.Click += (_, _) => Finish();
        Grid.SetColumn(_add, 3); buttons.Children.Add(_add);
        foot.Children.Add(buttons);
        var bottom = new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(20, 12, 20, 16), Child = foot };
        Grid.SetRow(bottom, 3); root.Children.Add(bottom);

        frame.Child = root;
        Content = frame;
        UpdateCount();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; if (_search.Text.Length > 0) _search.Clear(); else Close(); }
            // On a button Enter is that button's.
            else if (e.Key == Key.Enter && Keyboard.FocusedElement is not Button) { e.Handled = true; if (_add.IsEnabled) Finish(); }
        };
        Loaded += async (_, _) =>
        {
            _search.Focus();
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
            _apps = await Task.Run(ReadInstalled);
            _read = true;
            Fill();
        };
        ShelfFiles.Changed += FillIcons;
        Closed += (_, _) => ShelfFiles.Changed -= FillIcons;
    }

    // Windows' own list of apps: what the Start menu shows under All apps, desktop and Store apps alike, and the Steam games that have
    // no shortcut there. Read on a thread of its own in a single-threaded apartment, as the shell asks.
    private static List<Installed> ReadInstalled()
    {
        var apps = new List<Installed>();
        var thread = new Thread(() =>
        {
            try
            {
                var type = Type.GetTypeFromProgID("Shell.Application");
                if (type is null) return;
                dynamic shell = Activator.CreateInstance(type)!;
                dynamic folder = shell.NameSpace("shell:AppsFolder");
                foreach (dynamic item in folder.Items())
                {
                    string name = item.Name, path = item.Path;
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path)) continue;
                    if (path.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.Contains("Uninstall", StringComparison.OrdinalIgnoreCase) || name.Contains("Desinstalar", StringComparison.OrdinalIgnoreCase)) continue;
                    var lower = path.ToLowerInvariant();
                    if (lower.EndsWith(".txt") || lower.EndsWith(".chm") || lower.EndsWith(".pdf") || lower.EndsWith(".html") || lower.EndsWith(".htm")) continue;
                    apps.Add(new Installed(name, "shell:AppsFolder\\" + path, "shell:AppsFolder\\" + path, SteamGames.IdIn(path) is not null));
                }
            }
            catch (Exception) { }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(15));
        if (AppPresence.Games() is { } games)
        {
            // A shortcut an uninstalled game left behind opens nothing.
            apps.RemoveAll(app => SteamGames.IdIn(app.Path) is { } id && games.All(game => game.Id != id));
            var listed = apps.Select(app => SteamGames.IdIn(app.Path)).OfType<int>().ToHashSet();
            foreach (var game in games)
                if (game.Installed && listed.Add(game.Id) && AppPresence.ShortcutTo(game) is var shortcut) apps.Add(new Installed(shortcut.Name, shortcut.Path, AppPresence.IconOf(shortcut), true));
        }
        return [.. apps.DistinctBy(a => a.Path, StringComparer.OrdinalIgnoreCase).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private void Say(string words)
    {
        _list.Children.Clear();
        _list.Children.Add(new TextBlock { Text = words, FontSize = 13, Foreground = Soft, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 60, 0, 0) });
    }

    private void Fill()
    {
        _icons.Clear();
        if (!_read) return;
        var words = _search.Text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var shown = _apps.Where(a => words.All(w => Holds(a.Name, w))).Take(300).ToList();
        if (shown.Count == 0) { Say(Loc.T("没有匹配的应用", "No app matches")); return; }
        _list.Children.Clear();
        foreach (var app in shown) _list.Children.Add(Row(app));
        _scroll.ScrollToTop();
    }
    // Found without its accents too.
    private static bool Holds(string name, string word) => System.Globalization.CultureInfo.CurrentCulture.CompareInfo
        .IndexOf(name, word, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0;

    private bool Listed(Installed app) => _have.Contains(app.Path) || SteamGames.IdIn(app.Path) is { } id && _haveGames.Contains(id);

    private FrameworkElement Row(Installed app)
    {
        bool already = Listed(app);
        var content = new Grid { Height = 36 };
        foreach (var width in new[] { new GridLength(30), new GridLength(38), new GridLength(1, GridUnitType.Star), GridLength.Auto }) content.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var (tick, mark) = Tick();
        tick.HorizontalAlignment = HorizontalAlignment.Left;
        content.Children.Add(tick);
        int pixels = IconPixels;
        var image = new Image { Width = 26, Height = 26, Source = ShelfFiles.Large(app.Icon, pixels), HorizontalAlignment = HorizontalAlignment.Left, Opacity = already ? .5 : 1 };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        _icons.Add((image, app.Icon));
        Grid.SetColumn(image, 1); content.Children.Add(image);
        var name = new TextBlock { Text = app.Name, FontSize = 13.5, Foreground = already ? Soft : Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(name, 2); content.Children.Add(name);
        string note = already ? Loc.T("已添加", "Added") : app.Steam ? "Steam" : "";
        var tag = new TextBlock { Text = note, FontSize = 11.5, Foreground = Soft, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        Grid.SetColumn(tag, 3); content.Children.Add(tag);

        var row = new ToggleButton
        {
            Template = Rounded.Value, Content = content, Padding = new Thickness(8, 2, 10, 2), Margin = new Thickness(0, 1, 4, 1), HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Cursor = already ? Cursors.Arrow : Cursors.Hand, IsHitTestVisible = !already, Focusable = !already, FocusVisualStyle = null, IsChecked = _picked.Contains(app.Path)
        };
        AutomationProperties.SetName(row, already ? app.Name + ", " + note : app.Name);
        void Show()
        {
            bool on = _picked.Contains(app.Path);
            Ticked(tick, mark, on || already); tick.Opacity = already ? .4 : 1;
            row.Background = on ? Chosen : Brushes.Transparent;
        }
        row.Click += (_, _) =>
        {
            if (row.IsChecked == true) _picked.Add(app.Path); else _picked.Remove(app.Path);
            Show(); UpdateCount();
        };
        Show();
        return row;
    }

    private int IconPixels => (int)Math.Ceiling(26 * VisualTreeHelper.GetDpi(this).DpiScaleX);
    private void FillIcons()
    {
        int pixels = IconPixels;
        foreach (var (image, path) in _icons)
            if (image.Source is null && ShelfFiles.Large(path, pixels) is { } icon) image.Source = icon;
    }

    private void UpdateCount()
    {
        int n = _picked.Count;
        _count.Text = n == 0 ? Loc.T("点击应用以选择，可多选", "Click apps to choose them; several can be chosen") : Loc.T($"已选择 {n} 个", n == 1 ? "1 chosen" : $"{n} chosen");
        string add = Loc.T("添加", "Add") + (n == 0 ? "" : $" ({n})");
        ((TextBlock)_add.Content).Text = add; AutomationProperties.SetName(_add, add);
        _add.IsEnabled = n > 0;
    }

    private void Browse()
    {
        var dialog = new OpenFileDialog
        {
            Title = Loc.T("选择应用或游戏", "Choose an app or game"),
            Filter = Loc.T("应用与快捷方式|*.exe;*.lnk;*.url|所有文件|*.*", "Apps and shortcuts|*.exe;*.lnk;*.url|All files|*.*"),
            CheckFileExists = true, DereferenceLinks = false, Multiselect = true
        };
        if (dialog.ShowDialog(this) != true) return;
        var chosen = dialog.FileNames.Select(AppShortcutDefaults.From).ToList();
        chosen.AddRange(Picked());
        _done(chosen, _atStart.IsChecked == true);
        Close();
    }

    private List<AppShortcut> Picked() => [.. _apps.Where(a => _picked.Contains(a.Path)).Select(a => new AppShortcut { Name = a.Name, Path = a.Path, Icon = a.Icon == a.Path ? "" : a.Icon })];

    private void Finish()
    {
        var chosen = Picked();
        if (chosen.Count > 0) _done(chosen, _atStart.IsChecked == true);
        Close();
    }

    private static FontFamily Icons => (FontFamily)Application.Current.FindResource("FontIcon");

    private static (Border Box, TextBlock Mark) Tick()
    {
        var mark = new TextBlock { Text = "\uE73E", FontSize = 11, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontFamily = Icons, Visibility = Visibility.Hidden };
        return (new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1.5), BorderBrush = Box, Child = mark, VerticalAlignment = VerticalAlignment.Center }, mark);
    }
    private static void Ticked(Border box, TextBlock mark, bool on)
    {
        box.Background = on ? Accent : Brushes.Transparent; box.BorderBrush = on ? Accent : Box;
        mark.Visibility = on ? Visibility.Visible : Visibility.Hidden;
    }

    private static Button IconButton(string glyph, string tip, double size)
    {
        var button = new Button
        {
            Template = Rounded.Value, Width = size, Height = size, Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = tip, FocusVisualStyle = null, HorizontalContentAlignment = HorizontalAlignment.Center,
            Content = new TextBlock { Text = glyph, FontSize = 12, Foreground = Text, FontFamily = Icons }
        };
        AutomationProperties.SetName(button, tip);
        return button;
    }

    private static Button TextButton(string label, bool primary) => new()
    {
        Template = Rounded.Value, Height = 36, Padding = new Thickness(16, 0, 16, 0), Background = primary ? Accent : Field, Cursor = Cursors.Hand, FocusVisualStyle = null, HorizontalContentAlignment = HorizontalAlignment.Center,
        Content = new TextBlock { Text = label, FontSize = 13, FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal, Foreground = primary ? Brushes.White : Text }
    };
}
