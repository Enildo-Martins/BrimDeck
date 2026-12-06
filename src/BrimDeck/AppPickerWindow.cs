using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BrimDeck.Core;
using Microsoft.Win32;

namespace BrimDeck;

// Chooses apps to add to the apps page: every app of the Start menu (Windows' own list, shell:AppsFolder), Store apps such as
// Teams included, with a search; or any file. Several can be ticked; they are added at the end, or at the start when asked.
internal sealed class AppPickerWindow : Window
{
    private readonly record struct Installed(string Name, string Path);

    private static AppPickerWindow? _open;
    private readonly Action<List<AppShortcut>, bool> _done;
    private readonly HashSet<string> _have;
    private readonly HashSet<string> _picked = new(StringComparer.OrdinalIgnoreCase);
    private readonly StackPanel _list = new();
    private readonly TextBox _search;
    private readonly TextBlock _count;
    private readonly CheckBox _atStart;
    private readonly List<(Image Image, string Path)> _icons = [];
    private List<Installed> _apps = [];

    private static readonly Brush Surface = Frozen("#F01C1C1E"), Line = Frozen("#22FFFFFF"), Text = Frozen("#FFF2F2F2"), Soft = Frozen("#FF9A9AA0"),
        Hover = Frozen("#14FFFFFF"), Chosen = Frozen("#2E5B8CFF"), Accent = Frozen("#FF5B8CFF"), Field = Frozen("#FF2A2A2D");
    private static Brush Frozen(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }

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
        _have = new HashSet<string>(have.Select(s => s.Path), StringComparer.OrdinalIgnoreCase);
        Title = Loc.T("添加应用", "Add apps");
        Width = 460; Height = 600; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
        Topmost = true; ShowInTaskbar = true;
        FontFamily = (FontFamily)Application.Current.FindResource("FontPanel");

        var frame = new Border { Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 12, 16, 14) };
        var root = new Grid();
        foreach (var height in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            root.RowDefinitions.Add(new RowDefinition { Height = height });

        // The title row, which also moves the window.
        var head = new Grid { Background = Brushes.Transparent, Margin = new Thickness(0, 0, 0, 10) };
        head.ColumnDefinitions.Add(new ColumnDefinition()); head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(new TextBlock { Text = Loc.T("添加应用", "Add apps"), FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Text, VerticalAlignment = VerticalAlignment.Center });
        var close = IconButton("", Loc.T("关闭", "Close"));
        close.MouseLeftButtonUp += (_, _) => Close();
        Grid.SetColumn(close, 1); head.Children.Add(close);
        head.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        root.Children.Add(head);

        var searchBox = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        _search = new TextBox
        {
            Background = Field, Foreground = Text, CaretBrush = Text, BorderThickness = new Thickness(0), Padding = new Thickness(34, 8, 10, 8), FontSize = 13,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        var round = new Border { CornerRadius = new CornerRadius(8), Background = Field, Child = _search, ClipToBounds = true };
        searchBox.Children.Add(round);
        var glass = new TextBlock { Text = "", FontSize = 13, Foreground = Soft, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
            FontFamily = (FontFamily)Application.Current.FindResource("FontIcon") };
        searchBox.Children.Add(glass);
        var hint = new TextBlock { Text = Loc.T("搜索应用", "Search apps"), FontSize = 13, Foreground = Soft, Margin = new Thickness(36, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        searchBox.Children.Add(hint);
        _search.TextChanged += (_, _) => { hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Fill(); };
        Grid.SetRow(searchBox, 1); root.Children.Add(searchBox);

        var scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        _list.Children.Add(new TextBlock { Text = Loc.T("正在读取应用…", "Reading apps…"), Foreground = Soft, Margin = new Thickness(4, 20, 0, 0) });
        Grid.SetRow(scroll, 2); root.Children.Add(scroll);

        var foot = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foot.ColumnDefinitions.Add(new ColumnDefinition());
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var browse = TextButton(Loc.T("选择文件…", "Choose a file…"), primary: false);
        browse.MouseLeftButtonUp += (_, _) => Browse();
        foot.Children.Add(browse);
        var middle = new StackPanel { Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        _atStart = new CheckBox { Content = Loc.T("放在最前面", "Put them first"), Foreground = Text, FontSize = 12 };
        _count = new TextBlock { FontSize = 11.5, Foreground = Soft, Margin = new Thickness(0, 2, 0, 0) };
        middle.Children.Add(_atStart); middle.Children.Add(_count);
        Grid.SetColumn(middle, 1); foot.Children.Add(middle);
        var cancel = TextButton(Loc.T("取消", "Cancel"), primary: false);
        cancel.MouseLeftButtonUp += (_, _) => Close();
        Grid.SetColumn(cancel, 2); foot.Children.Add(cancel);
        var add = TextButton(Loc.T("添加", "Add"), primary: true);
        add.Margin = new Thickness(8, 0, 0, 0);
        add.MouseLeftButtonUp += (_, _) => Finish();
        Grid.SetColumn(add, 3); foot.Children.Add(add);
        Grid.SetRow(foot, 3); root.Children.Add(foot);

        frame.Child = root;
        Content = frame;
        UpdateCount();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); else if (e.Key == Key.Enter) Finish(); };
        Loaded += async (_, _) =>
        {
            _search.Focus();
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
            _apps = await Task.Run(ReadInstalled);
            Fill();
        };
        ShelfFiles.Changed += FillIcons;
        Closed += (_, _) => ShelfFiles.Changed -= FillIcons;
    }

    // Windows' own list of apps: what the Start menu shows under All apps, desktop and Store apps alike. Read on a thread of its own
    // in a single-threaded apartment, as the shell asks.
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
                    apps.Add(new Installed(name, "shell:AppsFolder\\" + path));
                }
            }
            catch (Exception) { }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(15));
        return [.. apps.DistinctBy(a => a.Path, StringComparer.OrdinalIgnoreCase).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private void Fill()
    {
        _list.Children.Clear(); _icons.Clear();
        var words = _search.Text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var shown = _apps.Where(a => words.All(w => a.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase))).Take(300).ToList();
        foreach (var app in shown) _list.Children.Add(Row(app));
        if (shown.Count == 0 && _apps.Count > 0)
            _list.Children.Add(new TextBlock { Text = Loc.T("没有匹配的应用", "No app matches"), Foreground = Soft, Margin = new Thickness(4, 20, 0, 0) });
    }

    private FrameworkElement Row(Installed app)
    {
        bool already = _have.Contains(app.Path);
        var row = new Grid { Height = 40, Background = _picked.Contains(app.Path) ? Chosen : Brushes.Transparent, Cursor = already ? Cursors.Arrow : Cursors.Hand };
        var border = new Border { CornerRadius = new CornerRadius(8), Child = row, Margin = new Thickness(0, 1, 4, 1), ClipToBounds = true };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        int pixels = (int)Math.Ceiling(24 * VisualTreeHelper.GetDpi(this).DpiScaleX);
        var image = new Image { Width = 24, Height = 24, Source = ShelfFiles.Large(app.Path, pixels), HorizontalAlignment = HorizontalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        _icons.Add((image, app.Path));
        row.Children.Add(image);
        var name = new TextBlock { Text = app.Name, FontSize = 13, Foreground = already ? Soft : Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(name, 1); row.Children.Add(name);
        var mark = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 12, 0), FontFamily = (FontFamily)Application.Current.FindResource("FontIcon") };
        void Mark()
        {
            bool on = _picked.Contains(app.Path);
            mark.Text = already ? "" : on ? "" : "";
            mark.Foreground = Accent;
            row.Background = on ? Chosen : Brushes.Transparent;
        }
        if (already)
        {
            var have = new TextBlock { Text = Loc.T("已添加", "Added"), FontSize = 11.5, Foreground = Soft, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 12, 0) };
            Grid.SetColumn(have, 2); row.Children.Add(have);
        }
        else
        {
            Grid.SetColumn(mark, 2); row.Children.Add(mark);
            row.MouseEnter += (_, _) => { if (!_picked.Contains(app.Path)) row.Background = Hover; };
            row.MouseLeave += (_, _) => Mark();
            row.MouseLeftButtonUp += (_, _) =>
            {
                if (!_picked.Add(app.Path)) _picked.Remove(app.Path);
                Mark(); UpdateCount();
            };
            // A double click adds this one at once.
            row.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) { _picked.Add(app.Path); Finish(); } };
            Mark();
        }
        return border;
    }

    private void FillIcons()
    {
        int pixels = (int)Math.Ceiling(24 * VisualTreeHelper.GetDpi(this).DpiScaleX);
        foreach (var (image, path) in _icons)
            if (image.Source is null && ShelfFiles.Large(path, pixels) is { } icon) image.Source = icon;
    }

    private void UpdateCount() => _count.Text = _picked.Count == 0 ? Loc.T("点击应用以选择，可多选", "Click apps to choose them; several can be chosen")
        : Loc.T($"已选择 {_picked.Count} 个", _picked.Count == 1 ? "1 chosen" : $"{_picked.Count} chosen");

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

    private List<AppShortcut> Picked() => [.. _apps.Where(a => _picked.Contains(a.Path)).Select(a => new AppShortcut { Name = a.Name, Path = a.Path })];

    private void Finish()
    {
        var chosen = Picked();
        if (chosen.Count > 0) _done(chosen, _atStart.IsChecked == true);
        Close();
    }

    private static Border IconButton(string glyph, string tip)
    {
        var text = new TextBlock { Text = glyph, FontSize = 11, Foreground = Soft, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            FontFamily = (FontFamily)Application.Current.FindResource("FontIcon") };
        var button = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(8), Child = text, Cursor = Cursors.Hand, ToolTip = tip, Background = Brushes.Transparent };
        button.MouseEnter += (_, _) => button.Background = Hover;
        button.MouseLeave += (_, _) => button.Background = Brushes.Transparent;
        return button;
    }

    private static Border TextButton(string label, bool primary)
    {
        var text = new TextBlock { Text = label, FontSize = 13, Foreground = primary ? Brushes.White : Text, VerticalAlignment = VerticalAlignment.Center };
        var rest = primary ? Accent : Field;
        var button = new Border { Padding = new Thickness(16, 7, 16, 7), CornerRadius = new CornerRadius(8), Child = text, Cursor = Cursors.Hand, Background = rest, VerticalAlignment = VerticalAlignment.Center };
        button.MouseEnter += (_, _) => button.Opacity = .85;
        button.MouseLeave += (_, _) => button.Opacity = 1;
        return button;
    }
}
