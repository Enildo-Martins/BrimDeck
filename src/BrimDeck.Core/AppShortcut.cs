namespace BrimDeck.Core;

// One shortcut on the apps page: the name under its icon and what it opens, an executable, a shortcut (.lnk), an internet
// shortcut (.url, as Steam makes for its games) or any file or address the shell opens.
public sealed class AppShortcut
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    // The program whose icon stands for it, where the path has none (a game's Steam address); "" for the path's own.
    public string Icon { get; set; } = "";
    public AppShortcut Copy() => new() { Name = Name, Path = Path, Icon = Icon };

    // The whole list after the shortcuts on the page were put in another order: those the page leaves out keep their places in it.
    public static List<AppShortcut> Reordered(IReadOnlyList<AppShortcut> all, IReadOnlyList<AppShortcut> shown)
    {
        static (string, string) Key(AppShortcut shortcut) => (shortcut.Path, shortcut.Name);
        var moved = shown.Select(Key).ToHashSet();
        var next = new Queue<AppShortcut>(shown);
        var list = all.Select(entry => moved.Contains(Key(entry)) && next.Count > 0 ? next.Dequeue() : entry).ToList();
        list.AddRange(next);
        return [.. list.Select(entry => entry.Copy())];
    }
}
