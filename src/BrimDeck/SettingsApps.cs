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
        Target.Children.Add(_shortcutsHost = new Border { Margin = new Thickness(0, 8, 0, 0), Child = ShortcutsContent() });
    }

    private void RefreshShortcuts() { if (_shortcutsHost is not null) _shortcutsHost.Child = ShortcutsContent(); }

    private FrameworkElement ShortcutsContent() => AppListRow(Loc.T("快捷方式", "Shortcuts"),
        () => Loc.T("点击面板中的图标即可打开。可以添加程序（.exe）、快捷方式（.lnk）或 Steam 游戏的快捷方式（.url）。在面板中右键点击图标可移动或移除它。",
            "Click an icon on the panel to open it. Add a program (.exe), a shortcut (.lnk) or a Steam game's shortcut (.url). Right-click an icon on the panel to move or remove it."),
        Loc.T("展开快捷方式", "Show shortcuts"), Loc.T("添加快捷方式", "Add a shortcut"),
        [.. S.AppShortcuts.Select(ShortcutLine)], ShortcutMenu, _shortcutsOpen, open => _shortcutsOpen = open);

    private FrameworkElement ShortcutLine(AppShortcut shortcut) => AppLine(shortcut.Name, System.IO.Path.GetFileName(shortcut.Path), shortcut.Path, shortcut.Path, () =>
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
