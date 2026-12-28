using System.IO;
using System.Runtime.InteropServices;
using BrimDeck.Core;
using Microsoft.Win32;

namespace BrimDeck;

// Which of the apps page's shortcuts lead to something that is no longer on this PC, and the games Steam has. Looked at when the page
// opens, off the UI thread, and nothing runs in between. A shortcut is only left out of the page, never deleted from the
// settings: an app that is installed again is back in its place.
internal static class AppPresence
{
    public sealed record Look(HashSet<string> Missing, IReadOnlyList<SteamGame>? Games, HashSet<int> Shown);

    // The paths found missing the last time, by which the page is drawn before the next look ends.
    private static volatile HashSet<string> _missing = new(StringComparer.OrdinalIgnoreCase);
    public static bool Gone(AppShortcut shortcut) => _missing.Contains(shortcut.Path);

    // The shell is asked from a single-threaded apartment, as it wants.
    public static Task<Look> Read(IReadOnlyList<AppShortcut> shortcuts)
    {
        var done = new TaskCompletionSource<Look>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { var look = Take(shortcuts); _missing = look.Missing; done.SetResult(look); }
            catch (Exception ex) { done.SetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static Look Take(IReadOnlyList<AppShortcut> shortcuts)
    {
        var games = Games();
        var missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var shown = new HashSet<int>();
        foreach (var shortcut in shortcuts)
        {
            int? game = GameOf(shortcut.Path);
            if (game is { } id) shown.Add(id);
            if (game is { } steam && games is not null ? games.All(each => each.Id != steam) : IsGone(shortcut.Path)) missing.Add(shortcut.Path);
        }
        return new(missing, games, shown);
    }

    public static IReadOnlyList<SteamGame>? Games()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            return key?.GetValue("SteamPath") is string { Length: > 0 } path ? SteamGames.Read(Path.GetFullPath(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or NotSupportedException) { return null; }
    }

    // The Steam game a shortcut starts, by its address or the one its .url file holds.
    public static int? GameOf(string path)
    {
        if (SteamGames.IdIn(path) is { } id) return id;
        if (!path.EndsWith(".url", StringComparison.OrdinalIgnoreCase)) return null;
        try { return File.Exists(path) && new FileInfo(path).Length < 64 * 1024 ? SteamGames.IdIn(File.ReadAllText(path)) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    // Only what is surely gone: a file on a drive that is not connected, or on another PC, may come back.
    private static bool IsGone(string path)
    {
        if (path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            var id = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
            int result = SHCreateItemFromParsingName(path, IntPtr.Zero, ref id, out var item);
            if (item != IntPtr.Zero) Marshal.Release(item);
            // The file, the path or the element was not found.
            return result is unchecked((int)0x80070002) or unchecked((int)0x80070003) or unchecked((int)0x80070490);
        }
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) || File.Exists(path) || Directory.Exists(path)) return false;
        try { return new DriveInfo(Path.GetPathRoot(path)!) is { IsReady: true, DriveType: DriveType.Fixed }; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid id, out IntPtr item);

    // A shortcut to a game: its Steam address, with the icon of the game's program, since the address has none of its own.
    public static AppShortcut ShortcutTo(SteamGame game) => new() { Name = game.Name, Path = SteamGames.Address + game.Id, Icon = ProgramOf(game.Folder) };

    private static readonly string[] NotTheGame = ["crash", "report", "install", "setup", "redist", "handler", "unins", "protected", "anticheat", "helper", "server", "console", "legacy", "diagnostic", "update"];
    private static string ProgramOf(string folder)
    {
        try
        {
            if (folder.Length == 0 || !Directory.Exists(folder)) return "";
            // The largest program nearest the game's folder.
            for (int depth = 0; depth <= 4; depth++)
            {
                var options = new EnumerationOptions { RecurseSubdirectories = depth > 0, MaxRecursionDepth = depth, IgnoreInaccessible = true };
                var found = new DirectoryInfo(folder).EnumerateFiles("*.exe", options)
                    .Where(file => !NotTheGame.Any(word => Path.GetRelativePath(folder, file.FullName).Contains(word, StringComparison.OrdinalIgnoreCase))).MaxBy(file => file.Length);
                if (found is not null) return found.FullName;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return "";
    }

    // Where a shortcut's icon is read.
    public static string IconOf(AppShortcut shortcut) => shortcut.Icon.Length > 0 && File.Exists(shortcut.Icon) ? shortcut.Icon : shortcut.Path;
}
