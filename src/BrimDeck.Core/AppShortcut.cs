namespace BrimDeck.Core;

// One shortcut on the apps page: the name under its icon and what it opens, an executable, a shortcut (.lnk), an internet
// shortcut (.url, as Steam makes for its games) or any file or address the shell opens.
public sealed class AppShortcut
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public AppShortcut Copy() => new() { Name = Name, Path = Path };
}
