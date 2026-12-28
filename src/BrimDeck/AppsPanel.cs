using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using BrimDeck.Core;
using Microsoft.Win32;
using NAudio.CoreAudioApi;

namespace BrimDeck;

// The apps page: a tile per shortcut the user chose (DeckSettings.AppShortcuts), opened with one click and moved by dragging,
// and under them the system volume, which opens the volume of each app that plays sound (AppMixer). The tiles are built once per
// list, size, theme and language; the icons arrive from the shell's reader (ShelfFiles.Large) and fill in where they were missing.
public partial class MainWindow
{
    private bool _appsBuilt, _appsIconsHooked, _mixerOpen;
    private string _appsKey = "";
    private VolumeBar? _volumeBar;
    private AppMixer? _mixer;
    private WrapPanel? _tilesPanel;
    private FrameworkElement? _tilesHost;
    private readonly List<(Image Image, string Path)> _appsIcons = [];

    private const double AppTileWidth = 78, AppTileHeight = 74, AppIconSize = 34;

    private string AppsKey(IEnumerable<AppShortcut> shortcuts) => string.Join("|", string.Join(";", shortcuts.Select(s => s.Name + ">" + s.Path)),
        ContentCanvas.Width, ContentCanvas.Height, Look.Generation, Loc.Language, _header.ContentSide);

    private void RenderApps()
    {
        if (!Settings.AppShortcutsSeeded)
        {
            var seeded = Settings.Copy();
            AppShortcutDefaults.Seed(seeded);
            _app.UpdateSettingsFor(Profile, seeded);
            return;
        }
        RefreshStatus();
        ShowPageContent(DeckPage.Apps);
        ModelToolbar.Visibility = Visibility.Collapsed; ApplicationPages.Visibility = Visibility.Collapsed; ClockLabel.Visibility = Visibility.Visible;
        double width = ContentCanvas.Width, height = ContentCanvas.Height;
        if (!double.IsFinite(width) || !double.IsFinite(height)) return;
        ApplyPageHeader(PanelHeader.ForPanel(height));
        AppsContent.Margin = new Thickness(_header.ContentSide, 0, _header.ContentSide, MonitorBottom(height));
        if (!_appsIconsHooked)
        {
            _appsIconsHooked = true;
            ShelfFiles.Changed += AppsIconsChanged;
            Closed += (_, _) => { ShelfFiles.Changed -= AppsIconsChanged; _mixer?.Dispose(); _volumeBar?.Dispose(); };
        }
        LookForApps();
        var shortcuts = ShownShortcuts;
        var key = AppsKey(shortcuts);
        if (_appsBuilt && key == _appsKey && AppsContent.Children.Count > 0) { _volumeBar?.Refresh(); if (_mixerOpen) _mixer?.Rebuild(); return; }
        _appsKey = key; _appsBuilt = true;
        _appsIcons.Clear();
        _mixer?.Dispose(); _mixer = null;
        _volumeBar?.Dispose();

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var area = new Grid();
        _tilesPanel = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var shortcut in shortcuts) _tilesPanel.Children.Add(AppTile(shortcut));
        _tilesPanel.Children.Add(AddTile());
        var scroll = WheelScroll(_tilesPanel);
        _tilesHost = scroll;
        area.Children.Add(scroll);
        _volumeBar = new VolumeBar(Look);
        _mixer = new AppMixer(Look, () => _volumeBar?.Device, () => AppIconPixels(18));
        var mixerScroll = WheelScroll(_mixer);
        mixerScroll.Visibility = Visibility.Collapsed;
        area.Children.Add(mixerScroll);
        root.Children.Add(area);

        // The volume row: the system volume, and the button that swaps the tiles for each app's volume.
        var bottom = new Grid { Margin = new Thickness(8, 6, 4, 0) };
        bottom.ColumnDefinitions.Add(new ColumnDefinition());
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bottom.Children.Add(_volumeBar);
        var toggle = MixerToggle();
        Grid.SetColumn(toggle, 1); bottom.Children.Add(toggle);
        Grid.SetRow(bottom, 1);
        root.Children.Add(bottom);

        void ShowMixer(bool open)
        {
            _mixerOpen = open;
            var (show, hide) = open ? ((FrameworkElement)mixerScroll, (FrameworkElement)scroll) : (scroll, mixerScroll);
            if (open) _mixer!.Rebuild(); else _mixer!.Pause();
            hide.Visibility = Visibility.Collapsed; show.Visibility = Visibility.Visible;
            if (Animates) show.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            UpdateMixerToggle(toggle, open);
        }
        toggle.MouseLeftButtonUp += (_, e) => { e.Handled = true; ShowMixer(!_mixerOpen); };
        if (_mixerOpen) ShowMixer(true); else UpdateMixerToggle(toggle, false);

        AppsContent.Children.Clear();
        AppsContent.Children.Add(root);
        if (Animates)
        {
            root.Opacity = 0;
            root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
    }

    // The shortcuts the page shows: those to what is no longer installed are left out (AppPresence).
    private List<AppShortcut> ShownShortcuts => [.. Settings.AppShortcuts.Where(shortcut => !Settings.AppsHideMissing || !AppPresence.Gone(shortcut))];

    // Looks at what is installed when the page is drawn, at most every few seconds, and draws it again where that changed: apps that
    // are gone leave the page, and games Steam has finished downloading since the last look join it at the end.
    private long _appsLooked = -1;
    private async void LookForApps()
    {
        if (!Settings.AppsHideMissing && !Settings.AppsAddSteamGames) return;
        long now = Environment.TickCount64;
        if (_appsLooked >= 0 && now - _appsLooked < 5000) return;
        _appsLooked = now;
        try
        {
            string before = AppsKey(ShownShortcuts);
            var look = await AppPresence.Read([.. Settings.AppShortcuts.Select(shortcut => shortcut.Copy())]);
            if (_app.Dispatcher.HasShutdownStarted) return;
            if (look.Games is { } games)
            {
                var (add, known) = SteamGames.News(games, Settings.AppsSteamKnown, look.Shown, Settings.AppsAddSteamGames);
                if (add.Count > 0 || Settings.AppsSteamKnown is null || !known.SequenceEqual(Settings.AppsSteamKnown))
                {
                    var added = add.Count == 0 ? [] : await Task.Run(() => add.Select(AppPresence.ShortcutTo).ToList());
                    var settings = Settings.Copy();
                    settings.AppsSteamKnown = known;
                    settings.AppShortcuts.AddRange(added.Where(game => settings.AppShortcuts.All(entry => entry.Path != game.Path)));
                    _app.UpdateSettingsFor(Profile, settings);
                }
            }
            if (CurrentPage == DeckPage.Apps && AppsKey(ShownShortcuts) != before) RenderApps();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException) { }
    }

    private static ScrollViewer WheelScroll(UIElement content)
    {
        var scroll = new ScrollViewer
        {
            Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false, Padding = new Thickness(0, 2, 0, 2)
        };
        // The wheel scrolls the content when it overflows; otherwise it goes on to the panel (page switch or volume).
        scroll.PreviewMouseWheel += (_, e) =>
        {
            if (e.Handled || scroll.ScrollableHeight <= 0) return;
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset - e.Delta / 2.0);
            e.Handled = true;
        };
        return scroll;
    }

    private Border MixerToggle()
    {
        var text = new TextBlock { FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
        text.SetResourceReference(TextBlock.FontFamilyProperty, "FontPanel");
        var chevron = new TextBlock { FontSize = 9, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 1, 0, 0) };
        chevron.SetResourceReference(TextBlock.FontFamilyProperty, "FontIcon");
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(text); content.Children.Add(chevron);
        var toggle = new SmoothBorder { Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(10, 0, 0, 0), CornerRadius = new CornerRadius(Look.Corner(8)), Cursor = Cursors.Hand,
            Child = content, VerticalAlignment = VerticalAlignment.Center, ToolTip = Loc.T("分别调节每个应用的音量", "Set each app's volume separately") };
        toggle.MouseEnter += (_, _) => toggle.Background = UI.Brush(Look.Primary) is SolidColorBrush b ? new SolidColorBrush(b.Color) { Opacity = .12 } : null;
        toggle.MouseLeave += (_, _) => toggle.Background = _mixerOpen ? new SolidColorBrush(((SolidColorBrush)UI.Brush(Look.Primary)).Color) { Opacity = .08 } : null;
        toggle.MouseLeftButtonDown += (_, e) => e.Handled = true;
        return toggle;
    }

    private void UpdateMixerToggle(Border toggle, bool open)
    {
        var content = (StackPanel)toggle.Child;
        ((TextBlock)content.Children[0]).Text = open ? Loc.T("快捷方式", "Shortcuts") : Loc.T("各应用", "Per app");
        ((TextBlock)content.Children[1]).Text = open ? "" : "";
        foreach (TextBlock text in content.Children) text.Foreground = UI.Brush(Look.Secondary);
        toggle.Background = open ? new SolidColorBrush(((SolidColorBrush)UI.Brush(Look.Primary)).Color) { Opacity = .08 } : null;
    }

    private void AppsIconsChanged()
    {
        _mixer?.FillIcons();
        if (_appsIcons.Count == 0) return;
        int pixels = AppIconPixels();
        foreach (var (image, path) in _appsIcons)
            if (image.Source is null && (ShelfFiles.Large(path, pixels) ?? ShelfFiles.Icon(path)) is { } icon) image.Source = icon;
    }

    private int AppIconPixels(double size = AppIconSize) => (int)Math.Ceiling(size * VisualTreeHelper.GetDpi(this).DpiScaleX * _scale);

    private FrameworkElement AppTile(AppShortcut shortcut)
    {
        var image = new Image { Width = AppIconSize, Height = AppIconSize, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 6) };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        string icon = AppPresence.IconOf(shortcut);
        image.Source = ShelfFiles.Large(icon, AppIconPixels()) ?? ShelfFiles.Icon(icon);
        _appsIcons.Add((image, icon));
        var label = new TextBlock
        {
            Text = shortcut.Name, FontSize = 11, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(4, 0, 4, 0), Foreground = UI.Brush(Look.Secondary)
        };
        label.SetResourceReference(TextBlock.FontFamilyProperty, "FontPanel");
        var stack = new StackPanel();
        stack.Children.Add(image); stack.Children.Add(label);
        var tile = Tile(stack, shortcut.Name);
        tile.Tag = shortcut;
        Draggable(tile, () => LaunchShortcut(shortcut));

        // The island's own menu: it holds the panel open while it shows, and closes with it (MainWindow.ShelfDetail.cs).
        tile.MouseRightButtonUp += (_, e) => { e.Handled = true; OpenMenu(TileMenu(shortcut), tile, atPointer: true); };
        return tile;
    }

    private FrameworkElement AddTile()
    {
        var plus = new TextBlock
        {
            Text = "", FontSize = 18, Width = AppIconSize, Height = AppIconSize, TextAlignment = TextAlignment.Center, Padding = new Thickness(0, 8, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 6), Foreground = UI.Brush(Look.Tertiary)
        };
        plus.SetResourceReference(TextBlock.FontFamilyProperty, "FontIcon");
        var label = new TextBlock { Text = Loc.T("添加", "Add"), FontSize = 11, TextAlignment = TextAlignment.Center, Foreground = UI.Brush(Look.Tertiary) };
        label.SetResourceReference(TextBlock.FontFamilyProperty, "FontPanel");
        var stack = new StackPanel();
        stack.Children.Add(plus); stack.Children.Add(label);
        var tile = Tile(stack, Loc.T("添加应用或游戏的快捷方式", "Add a shortcut to an app or game"));
        tile.MouseLeftButtonUp += (_, e) => { e.Handled = true; PickShortcuts(); };
        return tile;
    }

    // A tile's frame: a rounded fill that fades in under the pointer, a slight press, and the offset it moves by while dragged.
    private Border Tile(UIElement content, string tip)
    {
        var hover = UI.Brush(Look.Primary).Clone();
        hover.Opacity = 0;
        var scale = new ScaleTransform(1, 1);
        var shift = new TranslateTransform();
        var group = new TransformGroup(); group.Children.Add(scale); group.Children.Add(shift);
        var tile = new SmoothBorder
        {
            Width = AppTileWidth, Height = AppTileHeight, Margin = new Thickness(3), CornerRadius = new CornerRadius(Look.Corner(10)), Background = hover,
            Child = content, Cursor = Cursors.Hand, ToolTip = tip, RenderTransformOrigin = new Point(.5, .5), RenderTransform = group
        };
        ToolTipService.SetInitialShowDelay(tile, 700);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        void Fade(double to) => hover.BeginAnimation(Brush.OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(Animates ? 140 : 0)) { EasingFunction = ease });
        tile.MouseEnter += (_, _) => Fade(.10);
        tile.MouseLeave += (_, _) => { if (_dragTile != tile) { Fade(0); TileScale(tile, 1); } };
        tile.MouseLeftButtonDown += (_, e) => { TileScale(tile, .93); e.Handled = true; };
        tile.MouseLeftButtonUp += (_, _) => { if (_dragTile != tile) TileScale(tile, 1); };
        return tile;
    }

    private static ScaleTransform TileScaleOf(Border tile) => (ScaleTransform)((TransformGroup)tile.RenderTransform).Children[0];
    private static TranslateTransform TileShift(FrameworkElement tile) => (TranslateTransform)((TransformGroup)tile.RenderTransform).Children[1];
    private void TileScale(Border tile, double to)
    {
        var animation = new DoubleAnimation(to, TimeSpan.FromMilliseconds(Animates ? 120 : 0)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        var scale = TileScaleOf(tile);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation); scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    // ---- Dragging a tile to another place ----
    // A press that moves more than a few pixels lifts the tile: it follows the pointer, the others make way with a glide, and the
    // order is saved when it is let go. A press that does not move opens the app.
    private Border? _dragTile, _pressTile;
    private Point _pressAt, _grab;
    private bool _tileDragging;

    private void Draggable(Border tile, Action click)
    {
        tile.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (_tilesPanel is null) return;
            _pressTile = tile; _tileDragging = false;
            _pressAt = e.GetPosition(_tilesPanel);
            var slot = LayoutInformation.GetLayoutSlot(tile);
            _grab = new Point(_pressAt.X - slot.X, _pressAt.Y - slot.Y);
        };
        tile.MouseMove += (_, e) =>
        {
            if (_pressTile != tile || _tilesPanel is null || e.LeftButton != MouseButtonState.Pressed) return;
            var at = e.GetPosition(_tilesPanel);
            if (!_tileDragging)
            {
                if (Math.Abs(at.X - _pressAt.X) < 6 && Math.Abs(at.Y - _pressAt.Y) < 6) return;
                _tileDragging = true; _dragTile = tile;
                tile.CaptureMouse();
                Panel.SetZIndex(tile, 10);
                TileScale(tile, 1.08);
                tile.Opacity = .92;
                tile.ToolTip = null;
            }
            FollowPointer(tile, at);
            // The tile under the pointer gives its place to the dragged one.
            int from = _tilesPanel.Children.IndexOf(tile);
            for (int i = 0; i < _tilesPanel.Children.Count; i++)
            {
                if (_tilesPanel.Children[i] is not Border other || other == tile || other.Tag is not AppShortcut) continue;
                if (!LayoutInformation.GetLayoutSlot(other).Contains(at)) continue;
                if (i != from) { MoveTile(tile, i); FollowPointer(tile, at); }
                break;
            }
        };
        tile.MouseLeftButtonUp += (_, e) =>
        {
            bool dragged = _tileDragging && _dragTile == tile;
            _pressTile = null;
            if (!dragged) { if (tile.IsMouseOver) { e.Handled = true; click(); } return; }
            e.Handled = true;
            _tileDragging = false; _dragTile = null;
            tile.ReleaseMouseCapture();
            tile.Opacity = 1; tile.ToolTip = (tile.Tag as AppShortcut)?.Name;
            TileScale(tile, 1);
            var shift = TileShift(tile);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var x = new DoubleAnimation(shift.X, 0, TimeSpan.FromMilliseconds(Animates ? 180 : 0)) { EasingFunction = ease };
            var y = new DoubleAnimation(shift.Y, 0, TimeSpan.FromMilliseconds(Animates ? 180 : 0)) { EasingFunction = ease };
            x.Completed += (_, _) => Panel.SetZIndex(tile, 0);
            shift.BeginAnimation(TranslateTransform.XProperty, x); shift.BeginAnimation(TranslateTransform.YProperty, y);
            SaveTileOrder();
        };
        tile.LostMouseCapture += (_, _) =>
        {
            if (_dragTile != tile || Mouse.LeftButton == MouseButtonState.Pressed) return;
        };
    }

    private void FollowPointer(Border tile, Point at)
    {
        var slot = LayoutInformation.GetLayoutSlot(tile);
        var shift = TileShift(tile);
        shift.BeginAnimation(TranslateTransform.XProperty, null); shift.BeginAnimation(TranslateTransform.YProperty, null);
        shift.X = at.X - _grab.X - slot.X; shift.Y = at.Y - _grab.Y - slot.Y;
    }

    // Moves the dragged tile to a new place; the tiles that shift glide from where they were (their old place, as an offset).
    private void MoveTile(Border tile, int to)
    {
        var panel = _tilesPanel!;
        var before = panel.Children.OfType<FrameworkElement>().Where(child => child != tile).ToDictionary(child => child, child => LayoutInformation.GetLayoutSlot(child).TopLeft);
        panel.Children.Remove(tile);
        panel.Children.Insert(to, tile);
        panel.UpdateLayout();
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        foreach (var (child, old) in before)
        {
            var now = LayoutInformation.GetLayoutSlot(child).TopLeft;
            double dx = old.X - now.X, dy = old.Y - now.Y;
            if (Math.Abs(dx) < .5 && Math.Abs(dy) < .5) continue;
            var shift = TileShift(child);
            dx += shift.X; dy += shift.Y;
            var time = TimeSpan.FromMilliseconds(Animates ? 200 : 0);
            shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx, 0, time) { EasingFunction = ease });
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0, time) { EasingFunction = ease });
        }
    }

    // The order the tiles stand in becomes the saved order; the page is not built again for it.
    private void SaveTileOrder()
    {
        if (_tilesPanel is null) return;
        var order = _tilesPanel.Children.OfType<FrameworkElement>().Select(child => child.Tag).OfType<AppShortcut>().ToList();
        if (order.Select(s => s.Path + ">" + s.Name).SequenceEqual(ShownShortcuts.Select(s => s.Path + ">" + s.Name))) return;
        _appsKey = AppsKey(order);
        var settings = Settings.Copy();
        settings.AppShortcuts = AppShortcut.Reordered(settings.AppShortcuts, order);
        _app.UpdateSettingsFor(Profile, settings);
    }

    private void LaunchShortcut(AppShortcut shortcut)
    {
        try
        {
            var start = new ProcessStartInfo(shortcut.Path) { UseShellExecute = true };
            if (File.Exists(shortcut.Path) && Path.GetDirectoryName(shortcut.Path) is { Length: > 0 } dir && shortcut.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                start.WorkingDirectory = dir;
            Process.Start(start);
            SetExpanded(false);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            MessageBox.Show(Loc.T($"无法打开“{shortcut.Name}”：{ex.Message}", $"Could not open \"{shortcut.Name}\": {ex.Message}"), "BrimDeck", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // The list of installed apps, with a search; what is chosen is added at the end (or the start, when asked).
    private void PickShortcuts()
    {
        SetExpanded(false);
        AppPickerWindow.Show(null, ShownShortcuts, (picked, atStart) => ChangeShortcuts(list =>
        {
            // One that is still listed but was left out of the page is moved, not doubled.
            var fresh = picked.DistinctBy(p => p.Path, StringComparer.OrdinalIgnoreCase).ToList();
            list.RemoveAll(s => fresh.Any(p => string.Equals(s.Path, p.Path, StringComparison.OrdinalIgnoreCase)));
            list.InsertRange(atStart ? 0 : list.Count, fresh);
        }));
    }

    private ContextMenu TileMenu(AppShortcut shortcut)
    {
        var menu = NewMenu();
        menu.Items.Add(Item(Loc.T("打开", "Open"), () => LaunchShortcut(shortcut), MenuIcons.Open));
        if (File.Exists(shortcut.Path))
            menu.Items.Add(Item(Loc.T("打开文件位置", "Open file location"), () =>
            {
                try { Process.Start("explorer.exe", "/select,\"" + shortcut.Path + "\""); }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }, MenuIcons.Folder));
        menu.Items.Add(Separator());
        var shown = ShownShortcuts;
        int index = shown.FindIndex(s => s.Path == shortcut.Path && s.Name == shortcut.Name), count = shown.Count;
        menu.Items.Add(Item(Loc.T("移到最前", "Move to the start"), () => MoveShortcut(shortcut, int.MinValue), enabled: index > 0));
        menu.Items.Add(Item(Loc.T("左移", "Move left"), () => MoveShortcut(shortcut, -1), enabled: index > 0));
        menu.Items.Add(Item(Loc.T("右移", "Move right"), () => MoveShortcut(shortcut, 1), enabled: index >= 0 && index < count - 1));
        menu.Items.Add(Item(Loc.T("移到最后", "Move to the end"), () => MoveShortcut(shortcut, int.MaxValue), enabled: index >= 0 && index < count - 1));
        menu.Items.Add(Separator());
        menu.Items.Add(Item(Loc.T("从面板移除", "Remove from panel"), () => ChangeShortcuts(list => list.RemoveAll(s => s.Path == shortcut.Path && s.Name == shortcut.Name)), MenuIcons.Remove, danger: true));
        return menu;
    }

    private void MoveShortcut(AppShortcut shortcut, int step) => ChangeShortcuts(all =>
    {
        // Moved among those the page shows.
        var list = ShownShortcuts;
        int at = list.FindIndex(s => s.Path == shortcut.Path && s.Name == shortcut.Name);
        if (at < 0) return;
        int to = step == int.MinValue ? 0 : step == int.MaxValue ? list.Count - 1 : at + step;
        if (to < 0 || to >= list.Count || to == at) return;
        var item = list[at];
        list.RemoveAt(at); list.Insert(to, item);
        var ordered = AppShortcut.Reordered(all, list);
        all.Clear(); all.AddRange(ordered);
    });

    private void ChangeShortcuts(Action<List<AppShortcut>> change)
    {
        var settings = Settings.Copy();
        change(settings.AppShortcuts);
        _app.UpdateSettingsFor(Profile, settings);
    }
}

// The shortcuts the apps page starts with: those of the usual apps and games found in the Start menu, in this order.
internal static class AppShortcutDefaults
{
    private static readonly (string Name, string[] Files)[] Wanted =
    [
        ("Chrome", ["Google Chrome.lnk"]),
        ("VS Code", ["Visual Studio Code\\Visual Studio Code.lnk", "Visual Studio Code.lnk"]),
        ("Antigravity", ["Antigravity\\Antigravity IDE.lnk", "Antigravity.lnk"]),
        ("Discord", ["Discord Inc\\Discord.lnk", "Discord.lnk"]),
        ("Spotify", ["Spotify.lnk"]),
        ("Steam", ["Steam\\Steam.lnk"]),
        ("Valorant", ["Riot Games\\VALORANT.lnk"]),
        ("LoL", ["Riot Games\\League of Legends.lnk"]),
        ("CS2", ["Steam\\Counter-Strike 2.url"]),
        ("ARC Raiders", ["Steam\\ARC Raiders.url"]),
        ("Crimson Desert", ["Steam\\Crimson Desert Enhanced.url", "Steam\\Crimson Desert.url"]),
        ("REMATCH", ["Steam\\REMATCH.url"]),
    ];

    public static void Seed(DeckSettings settings)
    {
        if (settings.AppShortcutsSeeded) return;
        settings.AppShortcutsSeeded = true;
        if (settings.AppShortcuts.Count > 0) return;
        string[] roots =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"),
        ];
        foreach (var (name, files) in Wanted)
        {
            var found = files.SelectMany(file => roots.Select(root => Path.Combine(root, file))).FirstOrDefault(File.Exists);
            if (found is not null) settings.AppShortcuts.Add(new AppShortcut { Name = name, Path = found });
        }
    }

    // A shortcut to a chosen file, named after the file, or after the executable's description.
    public static AppShortcut From(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            try { if (FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim() is { Length: > 0 and <= 30 } description) name = description; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        return new AppShortcut { Name = name, Path = path };
    }
}

// A level from 0 to 1 drawn as a bar with a knob: dragged, clicked or turned with the wheel, and the figure after it. What it shows
// and sets comes from its owner (the system volume, an app's volume).
internal sealed class LevelBar : Grid
{
    private readonly Border _track, _fill, _knob;
    private readonly TextBlock _figure;
    private bool _tileDragging;
    private double _shown = -1;
    public Func<(double Level, bool Mute)?> Read { get; set; } = () => null;
    public Action<double> Write { get; set; } = _ => { };

    public LevelBar(PanelLook look, UIElement lead, double height = 26)
    {
        Height = height;
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        Children.Add(lead);

        var bar = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Stretch };
        _track = new Border { Height = 4, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center, Background = UI.Brush(look.Tertiary), Opacity = .35 };
        _fill = new Border { Height = 4, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Background = UI.Brush(look.Primary), Width = 0 };
        _knob = new SmoothBorder { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Background = UI.Brush(look.Primary),
            RenderTransform = new TranslateTransform() };
        bar.Children.Add(_track); bar.Children.Add(_fill); bar.Children.Add(_knob);
        bar.MouseLeftButtonDown += (_, e) => { _tileDragging = true; bar.CaptureMouse(); SetFrom(e.GetPosition(bar).X, bar.ActualWidth); e.Handled = true; };
        bar.MouseMove += (_, e) => { if (_tileDragging) SetFrom(e.GetPosition(bar).X, bar.ActualWidth); };
        bar.MouseLeftButtonUp += (_, e) => { _tileDragging = false; bar.ReleaseMouseCapture(); e.Handled = true; };
        bar.SizeChanged += (_, _) => Draw(_shown < 0 ? 0 : _shown);
        Grid.SetColumn(bar, 1);
        Children.Add(bar);

        _figure = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right, Foreground = UI.Brush(look.Secondary) };
        _figure.SetResourceReference(TextBlock.FontFamilyProperty, "FontPanel");
        Grid.SetColumn(_figure, 2);
        Children.Add(_figure);

        // The wheel over the bar steps it by 2 %.
        PreviewMouseWheel += (_, e) =>
        {
            e.Handled = true;
            if (Read() is { } now) { Write(Math.Clamp(now.Level + (e.Delta > 0 ? .02 : -.02), 0, 1)); Refresh(); }
        };
    }

    public bool Dragging => _tileDragging;

    public void Refresh()
    {
        if (Read() is not { } now) { _figure.Text = "—"; Draw(0); return; }
        _figure.Text = now.Mute ? Loc.T("静音", "Mute") : $"{Math.Round(now.Level * 100)}%";
        _fill.Opacity = _knob.Opacity = now.Mute ? .4 : 1;
        Draw(now.Level);
    }

    private void Draw(double level)
    {
        _shown = level;
        if (_track.ActualWidth <= 0) return;
        double width = _track.ActualWidth * Math.Clamp(level, 0, 1);
        _fill.Width = width;
        ((TranslateTransform)_knob.RenderTransform).X = Math.Clamp(width - 6, 0, Math.Max(0, _track.ActualWidth - 12));
    }

    private void SetFrom(double x, double width)
    {
        if (width <= 0) return;
        Write(Math.Clamp(x / width, 0, 1));
        Refresh();
    }
}

// The system volume: a speaker that mutes, and the level of the default output device, which it follows also when something
// else changes it.
internal sealed class VolumeBar : Grid, IDisposable
{
    private readonly TextBlock _icon;
    private readonly LevelBar _bar;
    private MMDeviceEnumerator? _devices;
    private MMDevice? _device;
    private AudioEndpointVolume? _volume;
    public MMDevice? Device => _device;

    public VolumeBar(PanelLook look)
    {
        _icon = new TextBlock { FontSize = 15, Width = 22, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand, Foreground = UI.Brush(look.Secondary),
            ToolTip = Loc.T("静音", "Mute") };
        _icon.SetResourceReference(TextBlock.FontFamilyProperty, "FontIcon");
        _icon.MouseLeftButtonDown += (_, e) => e.Handled = true;
        _icon.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (_volume is { } v) { try { v.Mute = !v.Mute; } catch (System.Runtime.InteropServices.COMException) { } Refresh(); } };
        _bar = new LevelBar(look, _icon)
        {
            Read = () =>
            {
                if (_volume is null) return null;
                try { return (_volume.MasterVolumeLevelScalar, _volume.Mute); } catch (System.Runtime.InteropServices.COMException) { return null; }
            },
            Write = level =>
            {
                if (_volume is null) return;
                try { _volume.MasterVolumeLevelScalar = (float)level; if (_volume.Mute && level > 0) _volume.Mute = false; }
                catch (System.Runtime.InteropServices.COMException) { }
            }
        };
        Children.Add(_bar);
        Open();
        Refresh();
    }

    private void Open()
    {
        try
        {
            _devices ??= new MMDeviceEnumerator();
            _device = _devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            _volume = _device.AudioEndpointVolume;
            _volume.OnVolumeNotification += Notified;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { _volume = null; }
    }

    private void Notified(AudioVolumeNotificationData data) => Dispatcher.BeginInvoke(Refresh);

    public void Refresh()
    {
        if (_bar.Dragging) return;
        _bar.Refresh();
        if (_bar.Read() is { } now) _icon.Text = now.Mute || now.Level <= 0.001 ? "" : now.Level < .34 ? "" : now.Level < .67 ? "" : "";
        else _icon.Text = "";
    }

    public void Dispose()
    {
        if (_volume is not null) { try { _volume.OnVolumeNotification -= Notified; } catch (System.Runtime.InteropServices.COMException) { } }
        _device?.Dispose(); _devices?.Dispose();
        _volume = null; _device = null; _devices = null;
    }
}

// The volume of each app that has sound open on the output device, one row per app (an app's several sessions move together):
// its icon, which mutes it, its name and its level. While shown it reads the levels again every second and the apps every few.
internal sealed class AppMixer : StackPanel, IDisposable
{
    private readonly PanelLook _look;
    private readonly Func<MMDevice?> _device;
    private readonly Func<int> _iconPixels;
    private readonly DispatcherTimer _timer;
    private readonly List<(LevelBar Bar, List<AudioSessionControl> Sessions)> _rows = [];
    private readonly List<(Image Image, string Path)> _icons = [];
    private string _key = "";
    private int _ticks;

    public AppMixer(PanelLook look, Func<MMDevice?> device, Func<int> iconPixels)
    {
        _look = look; _device = device; _iconPixels = iconPixels;
        Margin = new Thickness(8, 0, 4, 0);
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) =>
        {
            if (!IsVisible) { _timer.Stop(); return; }
            if (++_ticks % 3 == 0 && SessionKey() != _key) { Rebuild(); return; }
            foreach (var (bar, _) in _rows) if (!bar.Dragging) bar.Refresh();
        };
    }

    public void Pause() => _timer.Stop();

    private record Found(string Key, string Name, string? Path, List<AudioSessionControl> Sessions);

    private List<Found> ReadSessions()
    {
        var found = new Dictionary<string, Found>(StringComparer.OrdinalIgnoreCase);
        if (_device() is not { } device) return [];
        try
        {
            var manager = device.AudioSessionManager;
            manager.RefreshSessions();
            var sessions = manager.Sessions;
            for (int i = 0; i < sessions.Count; i++)
            {
                var session = sessions[i];
                if (session.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateExpired) { session.Dispose(); continue; }
                string key, name; string? path = null;
                if (session.IsSystemSoundsSession) { key = "#system"; name = Loc.T("系统声音", "System sounds"); }
                else
                {
                    uint id = session.GetProcessID;
                    try
                    {
                        using var process = Process.GetProcessById((int)id);
                        key = process.ProcessName;
                        try { path = process.MainModule?.FileName; } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
                        name = Describe(process.ProcessName, path);
                    }
                    catch (ArgumentException) { session.Dispose(); continue; }
                }
                if (!found.TryGetValue(key, out var entry)) found[key] = entry = new Found(key, name, path, []);
                entry.Sessions.Add(session);
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
        return [.. found.Values.OrderBy(f => f.Key == "#system").ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static string Describe(string processName, string? path)
    {
        if (path is not null)
        {
            try { if (FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim() is { Length: > 0 and <= 40 } description) return description; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        return processName;
    }

    private string SessionKey()
    {
        var sessions = ReadSessions();
        var key = string.Join(";", sessions.Select(s => s.Key));
        foreach (var s in sessions) foreach (var session in s.Sessions) session.Dispose();
        return key;
    }

    public void Rebuild()
    {
        Release();
        Children.Clear(); _icons.Clear();
        var found = ReadSessions();
        _key = string.Join(";", found.Select(s => s.Key));
        foreach (var app in found)
        {
            var sessions = app.Sessions;
            FrameworkElement icon;
            if (app.Path is not null)
            {
                var image = new Image { Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center, Source = ShelfFiles.Large(app.Path, _iconPixels()) ?? ShelfFiles.Icon(app.Path) };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                _icons.Add((image, app.Path));
                icon = image;
            }
            else
            {
                var glyph = new TextBlock { Text = "", FontSize = 15, Width = 18, VerticalAlignment = VerticalAlignment.Center, Foreground = UI.Brush(_look.Secondary) };
                glyph.SetResourceReference(TextBlock.FontFamilyProperty, "FontIcon");
                icon = glyph;
            }
            var name = new TextBlock { Text = app.Name, FontSize = 11.5, Width = 104, Margin = new Thickness(8, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, Foreground = UI.Brush(_look.Secondary), ToolTip = app.Name };
            name.SetResourceReference(TextBlock.FontFamilyProperty, "FontPanel");
            var lead = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = Loc.T("静音", "Mute") };
            lead.Children.Add(icon); lead.Children.Add(name);
            var bar = new LevelBar(_look, lead, 30)
            {
                Read = () =>
                {
                    try
                    {
                        var first = sessions[0].SimpleAudioVolume;
                        return (first.Volume, sessions.All(s => s.SimpleAudioVolume.Mute));
                    }
                    catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { return null; }
                },
                Write = level =>
                {
                    foreach (var session in sessions)
                    {
                        try { session.SimpleAudioVolume.Volume = (float)level; if (level > 0 && session.SimpleAudioVolume.Mute) session.SimpleAudioVolume.Mute = false; }
                        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
                    }
                }
            };
            lead.MouseLeftButtonDown += (_, e) => e.Handled = true;
            lead.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                bool mute = !sessions.All(s => { try { return s.SimpleAudioVolume.Mute; } catch (System.Runtime.InteropServices.COMException) { return false; } });
                foreach (var session in sessions) { try { session.SimpleAudioVolume.Mute = mute; } catch (System.Runtime.InteropServices.COMException) { } }
                bar.Refresh();
            };
            bar.Refresh();
            _rows.Add((bar, sessions));
            Children.Add(bar);
        }
        if (found.Count == 0)
        {
            var none = new TextBlock { Text = Loc.T("没有正在发声的应用", "No app has sound open"), FontSize = 12, Margin = new Thickness(0, 30, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center, Foreground = UI.Brush(_look.Tertiary) };
            none.SetResourceReference(TextBlock.FontFamilyProperty, "FontPanel");
            Children.Add(none);
        }
        _ticks = 0;
        _timer.Start();
    }

    public void FillIcons()
    {
        foreach (var (image, path) in _icons)
            if (image.Source is null && (ShelfFiles.Large(path, _iconPixels()) ?? ShelfFiles.Icon(path)) is { } icon) image.Source = icon;
    }

    private void Release()
    {
        foreach (var (_, sessions) in _rows) foreach (var session in sessions) session.Dispose();
        _rows.Clear();
    }

    public void Dispose() { _timer.Stop(); Release(); }
}
