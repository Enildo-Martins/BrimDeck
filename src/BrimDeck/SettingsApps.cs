using System.Windows;
using System.Windows.Controls;
using BrimDeck.Core;
using Microsoft.Win32;

namespace BrimDeck;

// The apps page's settings, under its row in the expanded view: its size and the list of shortcuts, each with its icon and
// the cross that takes it off, and a menu to add one or to go back to the shortcuts found in the Start menu.
public partial class SettingsWindow
{
    private bool _shortcutsOpen = true;
    private Border? _shortcutsHost;

    private void AppsSizeControls()
    {
        if (!S.AppShortcutsSeeded) Change(AppShortcutDefaults.Seed);
        var dimensions = new Grid { Margin = new Thickness(0, 8, 0, 0) }; dimensions.ColumnDefinitions.Add(new()); dimensions.ColumnDefinitions.Add(new());
        var width = Dimension(Loc.T("宽度", "Width"), S.AppsWidth, 440, 1200, value => Resize(s => s.AppsWidth = value, DeckPage.Apps)); width.Margin = new Thickness(0, 0, 20, 0); dimensions.Children.Add(width);
        var height = Dimension(Loc.T("高度", "Height"), S.AppsHeight, 140, 400, value => Resize(s => s.AppsHeight = value, DeckPage.Apps)); height.Margin = new Thickness(20, 0, 0, 0); Grid.SetColumn(height, 1); dimensions.Children.Add(height);
        Target.Children.Add(dimensions);
        Target.Children.Add(Toggle(Loc.T("隐藏已卸载的应用", "Hide uninstalled apps"), S.AppsHideMissing, value => { Change(s => s.AppsHideMissing = value); RefreshShortcuts(); },
            help: Loc.T("应用或游戏卸载后，它的图标不再显示在面板中；重新安装后会回到原来的位置。", "The icon of an app or game leaves the panel once it is uninstalled, and is back in its place if it is installed again.")));
        Target.Children.Add(Toggle(Loc.T("自动添加新的 Steam 游戏", "Add new Steam games"), S.AppsAddSteamGames, value => Change(s => s.AppsAddSteamGames = value),
            help: Loc.T("Steam 下载完一个游戏后，它会在下次打开应用页时出现在最后。已从面板移除的游戏不会再次添加，除非重新安装。", "A game Steam has finished downloading appears at the end the next time the apps page opens. One you removed from the panel is not added again unless it is reinstalled.")));
        Target.Children.Add(_shortcutsHost = new Border { Margin = new Thickness(0, 8, 0, 0), Child = ShortcutsContent() });
    }

    private void RefreshShortcuts() { if (_shortcutsHost is not null) _shortcutsHost.Child = ShortcutsContent(); }

    private FrameworkElement ShortcutsContent() => AppListRow(Loc.T("快捷方式", "Shortcuts"),
        () => Loc.T("点击面板中的图标即可打开。可以添加程序（.exe）、快捷方式（.lnk）或 Steam 游戏的快捷方式（.url）。在面板中右键点击图标可移动或移除它。",
            "Click an icon on the panel to open it. Add a program (.exe), a shortcut (.lnk) or a Steam game's shortcut (.url). Right-click an icon on the panel to move or remove it."),
        Loc.T("展开快捷方式", "Show shortcuts"), Loc.T("添加快捷方式", "Add a shortcut"),
        [.. S.AppShortcuts.Select(ShortcutLine)], ShortcutMenu, _shortcutsOpen, open => _shortcutsOpen = open);

    private FrameworkElement ShortcutLine(AppShortcut shortcut) => AppLine(shortcut.Name, S.AppsHideMissing && AppPresence.Gone(shortcut) ? Loc.T("未安装，已隐藏", "Not installed, hidden")
        : SteamGames.IdIn(shortcut.Path) is not null ? Loc.T("Steam 游戏", "Steam game") : System.IO.Path.GetFileName(shortcut.Path), AppPresence.IconOf(shortcut), shortcut.Path, () =>
    {
        Change(s => s.AppShortcuts.RemoveAll(entry => entry.Path == shortcut.Path && entry.Name == shortcut.Name));
        RefreshShortcuts();
    });

    private void ShortcutMenu(Button anchor)
    {
        var menu = AppMenu(anchor);
        var installed = new MenuItem { Header = Loc.T("从已安装的应用中选择…", "Choose from installed apps…") };
        installed.Click += (_, _) => AppPickerWindow.Show(this, S.AppShortcuts, (picked, atStart) =>
        {
            Change(s =>
            {
                var fresh = picked.Where(p => !s.AppShortcuts.Any(e => string.Equals(e.Path, p.Path, StringComparison.OrdinalIgnoreCase))).ToList();
                s.AppShortcuts.InsertRange(atStart ? 0 : s.AppShortcuts.Count, fresh);
            });
            RefreshShortcuts();
        });
        menu.Items.Add(installed);
        var browse = new MenuItem { Header = Loc.T("选择应用、游戏或快捷方式…", "Choose an app, game or shortcut…") };
        browse.Click += (_, _) =>
        {
            var dialog = new OpenFileDialog
            {
                Title = Loc.T("选择应用或游戏", "Choose an app or game"),
                Filter = Loc.T("应用与快捷方式|*.exe;*.lnk;*.url|所有文件|*.*", "Apps and shortcuts|*.exe;*.lnk;*.url|All files|*.*"),
                CheckFileExists = true, DereferenceLinks = false, Multiselect = true,
                InitialDirectory = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs")
            };
            if (dialog.ShowDialog(this) != true) return;
            Change(s =>
            {
                foreach (var path in dialog.FileNames)
                    if (!s.AppShortcuts.Any(entry => string.Equals(entry.Path, path, StringComparison.OrdinalIgnoreCase))) s.AppShortcuts.Add(AppShortcutDefaults.From(path));
            });
            RefreshShortcuts();
        };
        menu.Items.Add(browse);
        menu.Items.Add(new Separator());
        var restore = new MenuItem { Header = Loc.T("恢复默认快捷方式", "Restore the default shortcuts") };
        restore.Click += (_, _) =>
        {
            Change(s => { s.AppShortcuts.Clear(); s.AppShortcutsSeeded = false; AppShortcutDefaults.Seed(s); });
            RefreshShortcuts();
        };
        menu.Items.Add(restore);
        menu.IsOpen = true;
    }
}
