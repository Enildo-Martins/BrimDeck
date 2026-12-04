using BrimDeck.Core;

internal static class FontTests
{
    public static void Run(string root, Action<string, bool> check)
    {
        // Normalization keeps a hand-edited file from passing extra families, a path or a URI into the chain.
        string[] bad = ["Inter, Arial", "a;b", "\"Inter\"", "'Inter'", "pack://application:,,,/x#Inter", "./Fonts/#Inter", "C:\\Fonts\\Inter", "a/b", "Inter\u0001",
            "<b>", "x|y", "wild*", "what?", new string('A', UiFonts.MaxNameLength + 1)];
        check("a name that could not be one family is no font", bad.All(name => UiFonts.Normalize(name) == "" && UiFonts.Chain(UiFontRole.Panel, name) == UiFonts.DefaultChain(UiFontRole.Panel)));
        check("icon and symbol families are not offered for text, ordinary ones are",
            new[] { "Wingdings", "Webdings 2", "Segoe MDL2 Assets", "Segoe Fluent Icons", "Symbol" }.All(UiFonts.IsSymbolFamily)
            && !new[] { "Segoe UI", "Verdana", "微软雅黑", "Symbolic Sans", "" }.Any(UiFonts.IsSymbolFamily));

        var store = new SettingsStore(Path.Combine(root, "font-setting"), "0.1.0");
        Directory.CreateDirectory(store.DirectoryPath);
        File.WriteAllText(store.FilePath, """{"AppVersion":"0.1.0","Width":900}""");
        check("a file saved before the setting reads as no font", store.Load().UiFont == "" && store.Load().Width == 900);
        var chosen = store.Load(); chosen.UiFont = "Inter"; store.Save(chosen);
        check("a chosen font is saved and read back", File.ReadAllText(store.FilePath).Contains("\"UiFont\": \"Inter\"") && new SettingsStore(store.DirectoryPath, "0.1.0").Load().UiFont == "Inter");
        File.WriteAllText(store.FilePath, """{"AppVersion":"0.1.0","UiFont":"Inter, Arial"}""");
        check("a hand-edited list of families in the file reads as no font", store.Load().UiFont == "");
        File.WriteAllText(store.FilePath, """{"AppVersion":"0.1.0","UiFont":"Inter"}""");
        check("the settings window keeps the app's own fonts by default, also in a file saved before the switch",
            !new DeckSettings().SettingsFollowsFont && !store.Load().SettingsFollowsFont);
        var follows = store.Load(); follows.SettingsFollowsFont = true; store.Save(follows);
        check("the settings window's switch is saved, read back and copied",
            new SettingsStore(store.DirectoryPath, "0.1.0").Load().SettingsFollowsFont && follows.Copy().SettingsFollowsFont);
        File.WriteAllText(store.FilePath, """{"AppVersion":"0.1.0","UiFont":null}""");
        check("a null font in the file reads as no font", store.Load().UiFont == "");
    }
}
