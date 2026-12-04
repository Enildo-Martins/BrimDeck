using BrimDeck.Core;

internal static class PanelThemeTests
{
    internal static void Run(string root, Action<string, bool> check)
    {
        PanelPalette BuiltIn(string id) => PanelThemes.Resolve(PanelThemes.BuiltIn(id)!);
        PanelThemeInfo ByFile(IReadOnlyList<PanelThemeInfo> themes, string name) => themes.Single(theme => theme.Path!.EndsWith(name, StringComparison.Ordinal));
        // A folder of theme files under the test root, written fresh.
        string Folder(string name, params (string File, string Json)[] files)
        {
            var folder = Path.Combine(root, name);
            foreach (var (file, json) in files)
            {
                var path = Path.Combine(folder, file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, json);
            }
            Directory.CreateDirectory(folder);
            return folder;
        }

        // ThemeColor: parsing and WCAG contrast.
        check("Theme colors parse both forms and print the short form when opaque",
            ThemeColor.Parse("#9EEBEBF5") == new ThemeColor(0x9E, 0xEB, 0xEB, 0xF5) && ThemeColor.Parse("1d1d1f").ToString() == "#1D1D1F"
            && ThemeColor.Parse("#80FF0000").ToString() == "#80FF0000" && !ThemeColor.TryParse("#12345", out _) && !ThemeColor.TryParse("red", out _));
        check("Colors do not allow white space inside", !ThemeColor.TryParse("#  FFFF", out _) && ThemeColor.TryParse(" #00FFFF ", out _));
        check("Contrast follows WCAG", Math.Abs(ThemeColor.Contrast(ThemeColor.White, ThemeColor.Black) - 21) < .01
            && Math.Abs(ThemeColor.Contrast(ThemeColor.Parse("#777777"), ThemeColor.White) - 4.48) < .01);
        check("A translucent color is measured over its background",
            Math.Abs(ThemeColor.Contrast(ThemeColor.Parse("#80FFFFFF"), ThemeColor.Black) - ThemeColor.Contrast(ThemeColor.Parse("#808080"), ThemeColor.Black)) < .05);
        check("An unreadable color is lightened on a dark surface", ThemeColor.Contrast(ThemeColor.Parse("#3A538D").EnsureContrast(ThemeColor.Black, 3), ThemeColor.Black) >= 3);
        var gradient = new[] { ThemeColor.Parse("#0A0613"), ThemeColor.Parse("#1C0B30") };
        check("Contrast holds against every stop of a gradient", ThemeColor.Parse("#5A4A80").EnsureContrast(gradient, 4.5).MinimumContrast(gradient) >= 4.5);

        // Built-in themes.
        check("A built-in theme's id is its file name", PanelThemes.BuiltIns.All(theme => PanelThemes.NormalizeId(theme.File.Id) == theme.Id));
        check("Every built-in theme names an open license", PanelThemes.BuiltIns.All(theme => theme.File.License is "MIT" or "Apache-2.0"));
        // Each theme keeps what the user changed under it.
        {
            var kept = new DeckSettings();
            var column = kept.Apps[0];
            column.ThemeColor = "#123456"; column.WarningColor = "#654321"; kept.ClockStyle = ClockStyle.Serif; kept.ClockColor = ClockColor.Cyan;
            PanelThemes.SwitchTheme(kept, "dark", BuiltIn("dark"), "dracula", BuiltIn("dracula"));
            check("A theme chosen for the first time starts from its own colors", column.ThemeColor == "" && column.WarningColor == "" && kept.PanelTheme == "dracula");
            column.ThemeColor = "#ABCDEF"; kept.ClockStyle = ClockStyle.Neon;
            PanelThemes.SwitchTheme(kept, "dracula", BuiltIn("dracula"), "dark", BuiltIn("dark"));
            check("Switching back brings the colors and clock changed under that theme back", column.ThemeColor == "#123456" && column.WarningColor == "#654321"
                && kept.ClockStyle == ClockStyle.Serif && kept.ClockColor == ClockColor.Cyan);
            kept.Apps.Add(new AppEntry { ThemeColor = "#111111" });
            PanelThemes.SwitchTheme(kept, "dark", BuiltIn("dark"), "Dracula", BuiltIn("dracula"));
            check("Each theme's own changes come back with it", column.ThemeColor == "#ABCDEF" && kept.ClockStyle == ClockStyle.Neon);
            check("An column added later takes the theme's own color under a theme that saved none for it", kept.Apps[^1].ThemeColor == "");
            var copy = kept.Copy(); copy.ThemeChoices["dark"].Apps.Clear();
            check("A copy of the settings has its own saved choices", kept.ThemeChoices["dark"].Apps.Count > 0);
            PanelThemes.ForgetTheme(kept, "DARK");
            check("A deleted theme takes its saved choices with it", !kept.ThemeChoices.ContainsKey("dark"));
        }
        // Restoring the application list keeps the colors the other themes saved for the same quota sources.
        {
            var reset = new DeckSettings();
            reset.Apps[0].ThemeColor = "#123456";
            PanelThemes.SwitchTheme(reset, "dark", BuiltIn("dark"), "dracula", BuiltIn("dracula"));
            reset.Apps[0].ThemeColor = "#ABCDEF";
            var previous = reset.Apps; reset.Apps = new DeckSettings().Apps;
            PanelThemes.CarryAppChoices(reset, previous);
            check("The restored applications are new instances", reset.Apps[0].InstanceId != previous[0].InstanceId && reset.Apps[0].ThemeColor == "");
            PanelThemes.SwitchTheme(reset, "dracula", BuiltIn("dracula"), "dark", BuiltIn("dark"));
            check("Another theme's saved colors come back after the application list is restored", reset.Apps[0].ThemeColor == "#123456");
            check("Saved colors of applications no longer listed are dropped",
                reset.ThemeChoices["dracula"].Apps.Keys.All(key => reset.Apps.Any(app => app.InstanceId.ToString("N") == key)));
        }
        // Renaming a theme file changes only its own name.
        {
            const string original = """
                { // my theme
                  "id": "mine", "name": "我的主题", "nameEn": "My theme",
                  "clock": { "gradients": [ { "name": "Neon", "stops": [] } ] },
                  /* "name": "not this" */ "description": "a \"name\" inside" }
                """;
            var renamed = PanelThemes.Renamed(original, "夜航");
            check("Renaming sets the theme's names in both languages", renamed.Contains(""" "name": "夜航" """.Trim()) && renamed.Contains(""" "nameEn": "夜航" """.Trim()) && !renamed.Contains("My theme"));
            check("Renaming leaves nested names, comments, strings and the id alone",
                renamed.Contains(""" "name": "Neon" """.Trim()) && renamed.Contains(""" /* "name": "not this" */ """.Trim()) && renamed.Contains(""" a \"name\" inside """.Trim())
                && renamed.Contains(""" "id": "mine" """.Trim()) && renamed.StartsWith("{ // my theme"));
            check("A theme file without a name gets one", PanelThemes.Renamed(""" { "id": "x" } """.Trim(), "Named").Contains(""" "name": "Named" """.Trim()));
            var file = Path.Combine(root, "rename-theme.json"); File.WriteAllText(file, original);
            PanelThemes.RenameFile(file, "  Blue  ");
            check("Renaming a file trims the name and writes it back", File.ReadAllText(file).Contains(""" "name": "Blue" """.Trim()));
        }
        check("System follows the Windows app theme", PanelThemes.Find("system", true, []).Id == "dark" && PanelThemes.Find("SYSTEM", false, []).Id == "light");
        check("An unknown theme shows as dark", PanelThemes.Find("gone", false, []).Id == "dark");

        // Theme files and ids.
        var folder = Folder("themes",
            ("sparse.json", """
                { // comments and trailing commas are fine
                  "id": "Sparse Theme", "name": "稀疏", "base": "dracula",
                  "colors": { "textTertiary": "#30303A", },
                  "apps": { "claude": "#202020" },
                }
                """),
            ("neon/theme.json", """{ "name": "Neon", "base": "light", "effects": { "scanlines": 5, "rimWidth": -2 } }"""),
            ("broken.json", "{ not json"),
            ("clash.json", """{ "id": "dracula" }"""),
            ("badcolor.json", """{ "id": "bad", "colors": { "textPrimary": "white" } }"""),
            ("badkey.json", """{ "id": "badkey", "colors": { "background": "#FFFFFF" } }"""),
            ("badbase.json", """{ "id": "badbase", "base": "nothing" }"""));
        var user = PanelThemes.LoadFolder(folder);
        check("Theme files and theme folders are found", user.Count == 7);
        var sparse = user.Single(theme => theme.Id == "sparse-theme");
        var sparsePalette = PanelThemes.Resolve(sparse);
        check("A theme inherits its base", sparsePalette.Surface.ToString() == "#21222C" && sparsePalette["accent"].ToString() == "#BD93F9");
        check("Unreadable colors in a file are adjusted and reported",
            sparsePalette["textTertiary"].MinimumContrast([.. sparsePalette.SurfaceStops, sparsePalette["popup"].Over(sparsePalette.Surface)]) >= 3 && sparsePalette.Adjustments.Any(a => a.Key == "textTertiary")
            && sparsePalette.AppDefault(ProviderId.Claude)!.Value.MinimumContrast(sparsePalette.SurfaceStops) >= 3 && sparsePalette.Adjustments.Any(a => a.Key == "claude"));
        var neon = PanelThemes.Resolve(user.Single(theme => theme.Id == "neon"));
        check("A folder theme takes its folder name and effects are clamped", neon.Effects.Scanlines == .12 && neon.Effects.RimWidth == 0 && !neon.IsDark);
        check("Broken files are listed with the reason and cannot be chosen",
            user.Count(theme => !theme.Usable) == 5 && user.Where(theme => !theme.Usable).All(theme => theme.Error!.Length > 0 && theme.Id.StartsWith("file:", StringComparison.Ordinal)));
        check("A file cannot take a built-in theme's id", ByFile(user, "clash.json") is { Usable: false } clash
            && clash.Id.StartsWith("file:", StringComparison.Ordinal) && PanelThemes.Find("dracula", true, user).BuiltIn);
        check("Unusable entries have distinct ids", user.Select(theme => theme.Id).Distinct().Count() == user.Count);
        check("A user theme is found by its id", PanelThemes.Find("sparse-theme", true, user) == sparse);
        var claimed = PanelThemes.LoadFolder(Folder("claims",
            ("a-copy.json", """{ "id": "shared", "colors": { "surface": "nope" } }"""),
            ("b.json", """{ "id": "shared", "colors": { "surface": "#102030" } }"""),
            ("c.json", """{ "id": "shared" }""")));
        check("Only a usable file takes an id; a later duplicate is refused", claimed.Single(theme => theme.Id == "shared").Path!.EndsWith("b.json", StringComparison.Ordinal)
            && claimed.Count(theme => !theme.Usable) == 2);
        // A copy made in Explorer sorts before its original.
        var copied = PanelThemes.LoadFolder(Folder("copies",
            ("my-theme.json", """{ "id": "my-theme", "colors": { "surface": "#101010" } }"""),
            ("my-theme - Copy.json", """{ "id": "my-theme", "colors": { "surface": "#202020" } }""")));
        check("The file named after its id keeps the id over a copy", copied.Single(theme => theme.Usable).Path!.EndsWith("my-theme.json", StringComparison.Ordinal)
            && copied.Single(theme => !theme.Usable).Error!.Length > 0);
        var halfSaved = PanelThemes.LoadFolder(Folder("halfsaved",
            ("my-theme.json", """{ "id": "my-theme", "colors": { "surface": """),
            ("my-theme - Copy.json", """{ "id": "my-theme", "colors": { "surface": "#202020" } }""")));
        check("A file named after its id keeps the id while it cannot be read, so a copy does not take its place", halfSaved.All(theme => !theme.Usable));
        var nullThemes = PanelThemes.LoadFolder(Folder("nulls",
            ("id.json", """{ "id": null }"""),
            ("name.json", """{ "id": "n", "name": null }"""),
            ("color.json", """{ "id": "c", "colors": { "surface": null } }"""),
            ("clock.json", """{ "id": "k", "clock": { "style": null } }"""),
            ("stop.json", """{ "id": "g", "effects": { "surfaceGradient": [null, "#000000"] } }""")));
        check("null values make a file unusable instead of throwing", nullThemes.Count == 5 && nullThemes.All(theme => !theme.Usable && theme.Error!.Length > 0)
            && nullThemes.All(theme => theme.DisplayName.Length > 0));
        var badClock = PanelThemes.LoadFolder(Folder("badclocks",
            ("style.json", """{ "id": "style", "clock": { "style": "sundial" } }"""),
            ("presets.json", """{ "id": "presets", "clock": { "gradients": [ { "name": "x", "stops": ["#000000"] } ] } }""")));
        check("An unknown clock style or a preset gradient without three colors makes a file unusable", badClock.All(theme => theme.Error is { Length: > 0 }));
        // Template and new theme files.
        var templates = Folder("templates");
        var created = PanelThemes.CreateFromTemplate(templates);
        var second = PanelThemes.CreateFromTemplate(templates);
        var made = PanelThemes.LoadFolder(templates);
        check("The template creates a usable theme without overwriting another",
            Path.GetFileName(created) == "my-theme.json" && Path.GetFileName(second) == "my-theme-2.json"
            && made.Any(theme => theme.Id == "my-theme" && theme.Usable) && made.Any(theme => theme.Id == "my-theme-2" && theme.Usable));
        File.Move(created, Path.Combine(templates, "renamed.json"));
        var third = PanelThemes.CreateFromTemplate(templates);
        check("A new theme never reuses an id a renamed file still carries", PanelThemes.LoadFolder(templates).Single(theme => theme.Path == third) is { Usable: true } fresh && fresh.Id != "my-theme");
        // A theme started from another one reproduces it exactly, so editing begins from what was on screen.
        bool reproduced = true;
        foreach (var theme in PanelThemes.BuiltIns)
        {
            var original = PanelThemes.Resolve(theme);
            var copy = PanelThemes.Build("copy", PanelThemes.Parse(PanelThemes.FillTemplate("copy", original, theme.Id)));
            reproduced &= original.Colors.All(pair => copy[pair.Key] == pair.Value) && copy.Adjustments.Count == 0
                && original.Effects.SurfaceGradient.SequenceEqual(copy.Effects.SurfaceGradient) && original.Effects.RimGradient.SequenceEqual(copy.Effects.RimGradient)
                && original.Effects with { SurfaceGradient = [], RimGradient = [] } == copy.Effects with { SurfaceGradient = [], RimGradient = [] }
                && Enum.GetValues<ProviderId>().All(id => original.AppDefault(id) == copy.AppDefault(id))
                && original.Clock is { } clock && copy.Clock is { } copyClock && clock.Style == copyClock.Style && clock.Color == copyClock.Color
                && ClockColors.Swatches.All(color => original.ClockPreset(color) == copy.ClockPreset(color))
                && original.ClockGradients.Select(g => g.Name + g.NameEn + string.Join(",", g.Stops)).SequenceEqual(copy.ClockGradients.Select(g => g.Name + g.NameEn + string.Join(",", g.Stops)))
                && original.HasOwnSwatches == copy.HasOwnSwatches && original.Swatches.SequenceEqual(copy.Swatches);
        }
        check("A theme made from another starts out identical: colors, effects, apps, clock and swatches", reproduced);
        // A theme with a night look keeps it, with its hours: the copy's night look is the original's, and its day look too.
        var holidayTheme = PanelThemes.BuiltIn(PanelThemes.IslandHoliday)!;
        var holidayCopyText = PanelThemes.FillTemplate("copy", PanelThemes.Resolve(holidayTheme), PanelThemes.IslandHoliday, holidayTheme.File);
        var holidayCopy = PanelThemes.Parse(holidayCopyText);
        var holidayCopyNight = PanelThemes.Build("copy", holidayCopy, night: true);
        var holidayNight = PanelThemes.Resolve(holidayTheme, true);
        check("A theme made from one with a night look keeps the night look and its hours",
            holidayCopy.Night is not null && holidayCopy.Daylight is { Day: "06:30", Night: "18:30" } && holidayCopyNight.IsNight && holidayCopyNight.Adjustments.Count == 0
            && holidayNight.Colors.All(pair => holidayCopyNight[pair.Key] == pair.Value) && holidayNight.Apps.All(pair => holidayCopyNight.Apps[pair.Key] == pair.Value)
            && holidayNight.Effects.SurfaceGradient.SequenceEqual(holidayCopyNight.Effects.SurfaceGradient) && holidayNight.Effects.RimGradient.SequenceEqual(holidayCopyNight.Effects.RimGradient)
            && holidayNight.Effects.ShadowDepth == holidayCopyNight.Effects.ShadowDepth && holidayNight.ClockGradients.SelectMany(g => g.Stops).SequenceEqual(holidayCopyNight.ClockGradients.SelectMany(g => g.Stops))
            && PanelThemes.Build("copy", holidayCopy).Colors.All(pair => PanelThemes.Resolve(holidayTheme)[pair.Key] == pair.Value));
        // Rounded came last, so the styles saved before it keep their numbers; a theme file names it like any other style.
        var roundedFile = PanelThemes.LoadFolder(Folder("rounded", ("rounded.json", """{ "formatVersion": 1, "id": "rounded", "base": "night-owl", "clock": { "style": "Rounded" } }"""))).Single();
        var rounded = PanelThemes.Build("rounded", new PanelThemeFile { Base = "night-owl", Clock = new PanelThemeClock { Style = "rounded" } });
        var roundedSettings = new DeckSettings();
        PanelThemes.ApplyClock(rounded, roundedSettings);
        check("The rounded clock style is read from a theme file and comes back from the template",
            (int)ClockStyle.Rounded == 10 && (int)ClockStyle.Pixel == 9 && roundedFile.Error is null && roundedSettings.ClockStyle == ClockStyle.Rounded
            && PanelThemes.Parse(PanelThemes.FillTemplate("copy", rounded, "night-owl")).Clock is { Style: "rounded" });
        // Windows' high contrast: the system's colors on the whole panel and nothing drawn over the surface.
        ThemeColor S(string hex) => ThemeColor.Parse(hex);
        var hcBlack = PanelThemes.HighContrast(S("#000000"), S("#FFFFFF"), S("#3FF23F"), S("#1AEBFF"), S("#000000"));
        var hcWhite = PanelThemes.HighContrast(S("#FFFFFF"), S("#000000"), S("#600000"), S("#37006E"), S("#FFFFFF"));
        check("High contrast shows the system's colors as they are", hcBlack.IsDark && !hcWhite.IsDark && hcBlack.Adjustments.Count == 0 && hcWhite.Adjustments.Count == 0
            && hcBlack.Surface == S("#000000") && hcBlack["textPrimary"] == S("#FFFFFF") && hcBlack["textTertiary"] == S("#3FF23F") && hcBlack["accent"] == S("#1AEBFF")
            && hcBlack["onAccent"] == S("#000000") && hcWhite["textPrimary"] == S("#000000") && hcWhite.Apps.Values.All(color => color == S("#37006E")));
        check("High contrast draws nothing over the surface", new[] { hcBlack, hcWhite }.All(palette => palette.Effects is { SurfaceGradient.Count: 0, RimGradient.Count: 0, Scanlines: 0, Pixel: 0, Texture: 0, ShadowOpacity: 0 }
            && !palette.HasOverlay && palette.Colors.Count == PanelThemes.Tokens.Count));
        check("A system gray text too faint to read is moved like a theme's", PanelThemes.HighContrast(S("#000000"), S("#FFFFFF"), S("#404040"), S("#1AEBFF"), S("#000000")) is var faint
            && faint.Adjustments.Any(a => a.Key == "textTertiary") && faint["textTertiary"].MinimumContrast([faint.Surface]) >= PanelThemes.TextContrast - .001);
        // The clock under high contrast: the system's window text whatever was chosen, no glow, and the choice kept for later.
        check("High contrast shows the clock in the window text and without glow", Enum.GetValues<ClockColor>().All(color => ClockColors.Shown(color, true) == ClockColor.White
                && ClockColors.Shown(color, false) == color)
            && Enum.GetValues<ClockStyle>().All(style => !ClockColors.Glows(style, true))
            && ClockColors.Glows(ClockStyle.Neon, false) && ClockColors.Glows(ClockStyle.Segment, false) && !ClockColors.Glows(ClockStyle.Minimal, false)
            && hcBlack.ClockPreset(ClockColors.Shown(ClockColor.Custom, true)) == S("#FFFFFF") && hcWhite.ClockPreset(ClockColors.Shown(ClockColor.Gradient, true)) == S("#000000"));
        // Word-by-word lyrics under high contrast: words still to come take the system's gray text at full strength instead of
        // fading the line's color to 35 % opacity, which would lose contrast on the high-contrast surface.
        var normalFaded = KaraokeColors.Faded(S("#FFFFFF"), highContrast: false, hcBlack["textTertiary"]);
        check("High contrast draws karaoke words still to come in full-strength textTertiary",
            normalFaded == new ThemeColor((byte)(255 * KaraokeColors.FadedShare), 255, 255, 255)
            && KaraokeColors.Faded(hcBlack["textPrimary"], highContrast: true, hcBlack["textTertiary"]) == hcBlack["textTertiary"]
            && KaraokeColors.Faded(hcWhite["textPrimary"], highContrast: true, hcWhite["textTertiary"]) == hcWhite["textTertiary"]
            && new[] { hcBlack, hcWhite, faint }.All(palette =>
                KaraokeColors.Faded(palette["textPrimary"], highContrast: true, palette["textTertiary"]) is { A: 255 } word
                && word.MinimumContrast([palette.Surface]) >= PanelThemes.TextContrast - .001));

        // Warning and critical colors, the theme's and those chosen by the user, color a quota's number, so they read as text.
        var faintLevels = new[] { "#7A4A00", "#8A2020", "#FFE9A0", "#FFB0B0", "#606060" }.Select(S).ToList();
        check("Chosen warning and critical colors are held to the text minimum like the theme's", PanelThemes.LevelContrast >= PanelThemes.TextContrast
            && PanelThemes.BuiltIns.Select(theme => PanelThemes.Resolve(theme)).All(palette =>
                faintLevels.All(color => palette.Readable(color, PanelThemes.LevelContrast).MinimumContrast(palette.SurfaceStops) >= PanelThemes.TextContrast - .001)
                && new[] { palette.WarningDefault, palette.CriticalDefault }.All(color => color is null || color.Value.MinimumContrast(palette.SurfaceStops) >= PanelThemes.TextContrast - .001)));


        // Day and night looks (island holiday): which look the local time calls for, and when it changes next.
        {
            var holiday = PanelThemes.BuiltIn(PanelThemes.IslandHoliday)!;
            var holidayFile = holiday.File;
            DateTime At(int hour, int minute) => new(2026, 7, 1, hour, minute, 0);
            check("The day look runs from 06:30 to 18:30 by default", !PanelThemes.IsNight(holidayFile, At(6, 30)) && !PanelThemes.IsNight(holidayFile, At(18, 29))
                && PanelThemes.IsNight(holidayFile, At(18, 30)) && PanelThemes.IsNight(holidayFile, At(6, 29)) && PanelThemes.IsNight(holidayFile, At(0, 0)));
            check("The next change is the next of the two hours", PanelThemes.NextDaylightChange(holidayFile, At(12, 0)) == At(18, 30)
                && PanelThemes.NextDaylightChange(holidayFile, At(18, 30)) == At(6, 30).AddDays(1) && PanelThemes.NextDaylightChange(holidayFile, At(3, 0)) == At(6, 30));
            // A night shift's day runs past midnight.
            const string shift = "20:00-08:00";
            check("A day may run past midnight", !PanelThemes.IsNight(holidayFile, At(23, 0), shift) && !PanelThemes.IsNight(holidayFile, At(7, 59), shift)
                && PanelThemes.IsNight(holidayFile, At(12, 0), shift) && PanelThemes.NextDaylightChange(holidayFile, At(23, 0), shift) == At(8, 0).AddDays(1)
                && PanelThemes.NextDaylightChange(holidayFile, At(12, 0), shift) == At(20, 0));
            check("Hours that cannot be used fall back to the theme's", new[] { "", "nonsense", "25:00-07:00", "07:00-07:00", "07:00", "7:00-19:61" }
                .All(bad => PanelThemes.DaylightHours(holidayFile, bad) == (new TimeSpan(6, 30, 0), new TimeSpan(18, 30, 0))));
            check("Valid hours from the settings win", PanelThemes.DaylightHours(holidayFile, "7:00-19:30") == (new TimeSpan(7, 0, 0), new TimeSpan(19, 30, 0)));
            var holidayOwnHours = new PanelThemeFile { Night = new PanelThemeFile(), Daylight = new PanelThemeDaylight { Day = "05:00", Night = "05:00" } };
            check("A theme's own day of no length falls back to 06:30 to 18:30", PanelThemes.DaylightHours(holidayOwnHours) == (PanelThemes.DefaultDay, PanelThemes.DefaultNight));
            var hours = new DeckSettings { ThemeDaylight = " 7:00-19:30" }; hours.Normalize();
            var badHours = new DeckSettings { ThemeDaylight = "07:00-07:00" }; badHours.Normalize();
            var nullHours = new DeckSettings { ThemeDaylight = null! }; nullHours.Normalize();
            check("The day hours setting is normalized", hours.ThemeDaylight == "07:00-19:30" && badHours.ThemeDaylight == "" && nullHours.ThemeDaylight == "" && new DeckSettings().ThemeDaylight == "");
            // The night look is checked like the theme itself, and so are the hours.
            var nightFolder = Folder("night-themes",
                ("bad-night.json", """{ "id": "bad-night", "night": { "colors": { "nope": "#000000" } } }"""),
                ("bad-hours.json", """{ "id": "bad-hours", "night": { }, "daylight": { "day": "6.30", "night": "18:30" } }"""),
                ("null-night.json", """{ "id": "null-night", "night": { "apps": { "claude": null } } }"""),
                ("good-night.json", """{ "id": "good-night", "base": "light", "night": { "colors": { "surface": "#101010", "textPrimary": "#FFFFFF" } }, "daylight": { "day": "07:00", "night": "21:00" } }"""));
            var nightThemes = PanelThemes.LoadFolder(nightFolder);
            check("A night look with an unknown color is reported as the night look's", ByFile(nightThemes, "bad-night.json") is { Usable: false, Error: { } nightError } && nightError.Contains("nope"));
            check("Hours that are not HH:mm are reported", ByFile(nightThemes, "bad-hours.json") is { Usable: false, Error: { } hoursError } && hoursError.Contains("6.30"));
            check("A null color in the night look is reported", !ByFile(nightThemes, "null-night.json").Usable);
            var goodNight = ByFile(nightThemes, "good-night.json");
            check("A theme file of the user's can have a night look", goodNight.Usable && PanelThemes.Resolve(goodNight, true).Surface == ThemeColor.Parse("#101010")
                && PanelThemes.Resolve(goodNight).Surface == BuiltIn("light").Surface && PanelThemes.IsNight(goodNight.File, At(22, 0)) && !PanelThemes.IsNight(goodNight.File, At(20, 0)));
        }
    }
}
