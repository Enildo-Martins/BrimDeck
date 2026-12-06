using BrimDeck.Core;

// The fork's apps page moved from DeckPage 5 to after the original's 1.4.0 pages (SettingsMigrations.ForkApps).
internal static class ForkMigrationTests
{
    internal static void Run(Action<string, bool> check)
    {
        var running = new Version(1, 4, 0);
        const string fork = """{"AppVersion":"1.3.3","AppsPage":true,"PageOrder":[5,0,1,2,3,4],"LastPage":5,"DefaultPage":7,"ClipboardPage":false,"Profiles":[{"Id":"a32975de-82d3-45fb-b869-6a13a2aebdc8","Name":"P","Values":{"PageOrder":[5,0,1,2,3,4],"LastPage":5}}]}""";
        var moved = SettingsMigrations.Read(fork, running, out _);
        check("Fork 1.3.3 file: the apps page keeps its place first and the original's new pages follow",
            moved.PageOrder.SequenceEqual([DeckPage.Apps, DeckPage.Usage, DeckPage.Music, DeckPage.Monitor, DeckPage.Clipboard, DeckPage.Devices, DeckPage.Weather, DeckPage.Notices, DeckPage.Agenda]));
        check("Fork 1.3.3 file: the last page and the opening page that were the apps page stay the apps page",
            moved.LastPage == DeckPage.Apps && moved.DefaultPage == DefaultDeckPage.Apps && !moved.ClipboardPage);
        var profile = moved.Profiles.Single().Values!;
        check("Fork 1.3.3 file: a profile's own page order moves the same way",
            profile["PageOrder"]!.AsArray().Select(n => (int)n!).SequenceEqual([(int)DeckPage.Apps, 0, 1, 2, 3, 4]) && (int)profile["LastPage"]! == (int)DeckPage.Apps);

        var original = SettingsMigrations.Read("""{"AppVersion":"1.3.3","PageOrder":[4,0,1,2,3],"LastPage":4,"DefaultPage":5}""", running, out _);
        check("The original's 1.3.3 file (no apps page) keeps its pages",
            original.PageOrder.Take(5).SequenceEqual([DeckPage.Devices, DeckPage.Usage, DeckPage.Music, DeckPage.Monitor, DeckPage.Clipboard])
            && original.LastPage == DeckPage.Devices && original.DefaultPage == DefaultDeckPage.Devices);

        var current = SettingsMigrations.Read("""{"AppVersion":"1.4.0","AppsPage":true,"PageOrder":[5,8],"LastPage":5}""", running, out _);
        check("A 1.4.0 file is not moved again: 5 is the notices", current.PageOrder.Take(2).SequenceEqual([DeckPage.Notices, DeckPage.Apps]) && current.LastPage == DeckPage.Notices);
    }
}
