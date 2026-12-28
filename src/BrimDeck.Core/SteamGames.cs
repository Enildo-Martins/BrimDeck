using System.Globalization;
using System.Text.RegularExpressions;

namespace BrimDeck.Core;

// A game Steam has on this PC. Installed: its files are complete; a game still downloading has its manifest already.
public sealed record SteamGame(int Id, string Name, bool Installed, string Folder);

// The games of every Steam library, read from Steam's own files (libraryfolders.vdf, appmanifest_*.acf): a few small files, and
// neither Steam nor the network is asked. libraryfolders.vdf still names a game after it is uninstalled; its manifest is gone at once.
public static partial class SteamGames
{
    public const string Address = "steam://rungameid/";

    // Null when the games cannot be told: no Steam, or a library on a drive that is not connected.
    public static IReadOnlyList<SteamGame>? Read(string steam)
    {
        try
        {
            string list = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(list)) return null;
            var libraries = Libraries(File.ReadAllText(list));
            if (libraries.Count == 0) libraries = [steam];
            var games = new Dictionary<int, SteamGame>();
            foreach (var library in libraries)
            {
                string apps = Path.Combine(library, "steamapps");
                if (!Directory.Exists(apps)) return null;
                foreach (var file in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
                    if (Manifest(File.ReadAllText(file), apps) is { } game && !IsTool(game)) games[game.Id] = game;
            }
            return [.. games.Values.OrderBy(game => game.Name, StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    public static List<string> Libraries(string vdf) => [.. Pairs().Matches(vdf).Where(pair => pair.Groups[1].Value.Equals("path", StringComparison.OrdinalIgnoreCase))
        .Select(pair => Plain(pair.Groups[2].Value)).Distinct(StringComparer.OrdinalIgnoreCase)];

    public static SteamGame? Manifest(string acf, string steamapps)
    {
        string Value(string key) => Pairs().Matches(acf).FirstOrDefault(pair => pair.Groups[1].Value.Equals(key, StringComparison.OrdinalIgnoreCase)) is { } found ? Plain(found.Groups[2].Value) : "";
        if (!int.TryParse(Value("appid"), NumberStyles.None, CultureInfo.InvariantCulture, out int id) || Value("name") is not { Length: > 0 } name) return null;
        _ = int.TryParse(Value("StateFlags"), NumberStyles.None, CultureInfo.InvariantCulture, out int state);
        // 4: fully installed. An update adds other flags to it.
        return new SteamGame(id, name.Trim(), (state & 4) != 0, Value("installdir") is { Length: > 0 } dir ? Path.Combine(steamapps, "common", dir) : "");
    }

    // What Steam installs beside the games: the shared runtimes, Proton, dedicated servers.
    private static bool IsTool(SteamGame game) => game.Id == 228980 || game.Name.StartsWith("Proton ", StringComparison.Ordinal)
        || game.Name.StartsWith("Steam Linux Runtime", StringComparison.Ordinal) || game.Name.EndsWith("Dedicated Server", StringComparison.OrdinalIgnoreCase);

    // The game an address starts ("steam://rungameid/730", also inside a .url file or after shell:AppsFolder\); null for none. A shortcut
    // to something outside Steam has a longer number, which is no game's.
    public static int? IdIn(string text) => Run().Match(text) is { Success: true } match
        && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int id) ? id : null;

    // What is to change on the apps page for the games there are now. known: the games already seen, null before the first look, which adds
    // nothing. A game is added once, when its download is complete; one the user took off the page stays off until it is installed anew.
    public static (List<SteamGame> Add, List<int> Known) News(IReadOnlyList<SteamGame> games, IReadOnlyCollection<int>? known, IReadOnlySet<int> shown, bool add)
    {
        var ready = games.Where(game => game.Installed).ToList();
        var fresh = known is null || !add ? [] : ready.Where(game => !known.Contains(game.Id) && !shown.Contains(game.Id)).ToList();
        // A known game that is updating keeps its place; an uninstalled one is forgotten.
        var now = games.Where(game => game.Installed || known?.Contains(game.Id) == true).Select(game => game.Id).Order().ToList();
        return (fresh, now);
    }

    private static string Plain(string value) => value.Replace("\\\\", "\\", StringComparison.Ordinal).Replace("\\\"", "\"", StringComparison.Ordinal);
    [GeneratedRegex("\"([^\"\r\n]+)\"[ \t]+\"((?:[^\"\\\\\r\n]|\\\\.)*)\"")] private static partial Regex Pairs();
    [GeneratedRegex(@"steam://(?:rungameid|run|launch)/(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Run();
}
