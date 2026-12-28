using BrimDeck.Core;

// Os jogos lidos dos arquivos da Steam, o que muda na página de apps por causa deles e a ordem dos atalhos.
static class AppShortcutTests
{
    public static void Run(Action<string, bool> check)
    {
        string root = Path.Combine(Path.GetTempPath(), "brim-steam-" + Guid.NewGuid().ToString("N")), other = Path.Combine(root, "Outra");
        string Acf(int id, string name, int state) => $"\"AppState\"\n{{\n\t\"appid\"\t\t\"{id}\"\n\t\"name\"\t\t\"{name}\"\n\t\"StateFlags\"\t\t\"{state}\"\n\t\"installdir\"\t\t\"Pasta {id}\"\n}}\n";
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "steamapps")); Directory.CreateDirectory(Path.Combine(other, "steamapps"));
            string Vdf(string second) => $"\"libraryfolders\"\n{{\n\t\"0\"\n\t{{\n\t\t\"path\"\t\t\"{root.Replace("\\", "\\\\")}\"\n\t\t\"apps\"\n\t\t{{\n\t\t\t\"1245620\"\t\t\"55\"\n\t\t}}\n\t}}\n\t\"1\"\n\t{{\n\t\t\"path\"\t\t\"{second.Replace("\\", "\\\\")}\"\n\t}}\n}}\n";
            string list = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            File.WriteAllText(list, Vdf(other));
            File.WriteAllText(Path.Combine(root, "steamapps", "appmanifest_730.acf"), Acf(730, "Counter-Strike 2", 4));
            File.WriteAllText(Path.Combine(root, "steamapps", "appmanifest_228980.acf"), Acf(228980, "Steamworks Common Redistributables", 4));
            File.WriteAllText(Path.Combine(other, "steamapps", "appmanifest_10.acf"), Acf(10, "Baixando", 1026));
            var games = SteamGames.Read(root);
            check("Steam: the games of every library, without the shared runtimes; the uninstalled one the library list still names is not there",
                games is not null && games.Select(game => game.Id).Order().SequenceEqual([10, 730]) && games.Single(game => game.Id == 730) is { Installed: true, Name: "Counter-Strike 2" } cs
                && cs.Folder == Path.Combine(root, "steamapps", "common", "Pasta 730") && !games.Single(game => game.Id == 10).Installed);
            File.WriteAllText(list, Vdf(Path.Combine(root, "Desconectada")));
            check("Steam: with a library out of reach nothing is said to be uninstalled", SteamGames.Read(root) is null && SteamGames.Read(Path.Combine(root, "nada")) is null);
        }
        finally { Directory.Delete(root, true); }

        check("Steam: a game's number in an address, in a .url file and after AppsFolder", SteamGames.IdIn("steam://rungameid/730") == 730
            && SteamGames.IdIn("[InternetShortcut]\r\nURL=steam://rungameid/2138720\r\n") == 2138720 && SteamGames.IdIn("shell:AppsFolder\\steam://rungameid/1245620") == 1245620
            && SteamGames.IdIn("steam://rungameid/15190414816125648896") is null && SteamGames.IdIn(@"C:\jogo.exe") is null);

        SteamGame Game(int id, bool ready = true) => new(id, "Jogo " + id, ready, "");
        var none = new HashSet<int>();
        var start = SteamGames.News([Game(1), Game(2)], null, none, true);
        check("Steam: the first look adds nothing and remembers what is there", start.Add.Count == 0 && start.Known.SequenceEqual([1, 2]));
        var loading = SteamGames.News([Game(1), Game(2), Game(3, false)], start.Known, none, true);
        check("Steam: a game still downloading waits", loading.Add.Count == 0 && loading.Known.SequenceEqual([1, 2]));
        var ready = SteamGames.News([Game(1), Game(2), Game(3)], loading.Known, none, true);
        check("Steam: it is added once it is complete, and only once", ready.Add.Single().Id == 3 && SteamGames.News([Game(1), Game(2), Game(3)], ready.Known, none, true).Add.Count == 0);
        check("Steam: a game that updates stays known", SteamGames.News([Game(1, false)], [1], none, true).Known.SequenceEqual([1]));
        var gone = SteamGames.News([Game(1), Game(2)], ready.Known, none, true);
        check("Steam: uninstalled and downloaded again, it is added again, unless it is on the page already", SteamGames.News([Game(1), Game(2), Game(3)], gone.Known, none, true).Add.Count == 1
            && SteamGames.News([Game(1), Game(2), Game(3)], gone.Known, new HashSet<int> { 3 }, true).Add.Count == 0);
        check("Steam: switched off, new games are only remembered", SteamGames.News([Game(1), Game(4)], [1], none, false) is { Add.Count: 0, Known: [1, 4] });

        AppShortcut Of(string name) => new() { Name = name, Path = name, Icon = name + ".ico" };
        var all = new[] { "a", "oculto", "b", "c" }.Select(Of).ToList();
        var order = AppShortcut.Reordered(all, [all[3], all[0], all[2]]);
        check("Shortcuts: a new order keeps those left out of the page in their places", order.Select(s => s.Name).SequenceEqual(["c", "oculto", "a", "b"]) && order[0].Icon == "c.ico");
        var copy = new DeckSettings { AppsSteamKnown = [5] };
        var twin = copy.Copy(); twin.AppsSteamKnown!.Add(6);
        check("Shortcuts: a copy of the settings has its own list of known games", copy.AppsSteamKnown.SequenceEqual([5]) && copy is { AppsHideMissing: true, AppsAddSteamGames: true });

        string before = Loc.Language;
        Loc.Use(Loc.Portuguese);
        try
        {
            var brazil = BrimDeck.Core.Agenda.HolidayCalendar.Read(["BR"]);
            string? On(int month, int day) => brazil.On(new DateOnly(2027, month, day)).FirstOrDefault()?.Name;
            check("Holidays in Portuguese: Brazil's by their own names", On(1, 1) == "Confraternização Universal" && On(4, 21) == "Tiradentes" && On(9, 7) == "Dia da Independência"
                && On(10, 12) == "Nossa Senhora Aparecida" && On(11, 2) == "Finados" && On(11, 15) == "Proclamação da República" && On(12, 25) == "Natal");
            var names = BrimDeck.Core.Agenda.HolidayCalendar.Regions();
            check("Holidays in Portuguese: countries", names.Count > 200 && names.Any(region => region is { Code: "DE", Name: "Alemanha" }) && names.Any(region => region is { Code: "BR", Name: "Brasil" }));
            check("Calendars in Portuguese: month names", BrimDeck.Core.Agenda.CalendarSystems.MonthName(new(2027, 3, 1), BrimDeck.Core.Agenda.CalendarSystem.Gregorian) == "Março"
                && BrimDeck.Core.Agenda.CalendarSystems.Full(new DateOnly(2027, 3, 5), BrimDeck.Core.Agenda.CalendarSystem.Gregorian) == "5 de Março de 2027");
        }
        finally { Loc.Use(before); }
    }
}
