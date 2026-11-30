using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// The weather's two alerts, as notices of BrimDeck's own that show once on the island: a new warning for the place the panel shows,
// and precipitation starting within two hours (from the minutes; a source without them gives no rain alert). Each runs after every
// fetch of the panel's place, by the page or in the background (WeatherLive), and only for that place.
internal static class WeatherNotices
{
    private static readonly string AppKey = NoticeKeys.Internal("weather");
    // The places whose current precipitation was alerted already: one alert for one spell, until two dry hours lie ahead again.
    private static readonly HashSet<string> RainAlerted = new(StringComparer.Ordinal);

    // Whether city is the place the panel shows: the chosen saved city, or, with none chosen, the located one.
    private static bool Shown(App app, City city)
    {
        var settings = app.Settings;
        return settings.WeatherSelected < 0 || settings.WeatherSelected >= settings.WeatherCities.Count || settings.WeatherCities[settings.WeatherSelected] == city;
    }

    internal static void Check(App app, City city, WeatherSnapshot snapshot)
    {
        if (!Shown(app, city)) return;
        if (snapshot.Sources.ContainsKey(nameof(WeatherDomain.Warning))) PostWarnings(app, city, snapshot.Warnings);
        CheckRain(app, city, snapshot);
    }

    // The notice center keeps one notice per warning (by place, content and expiry), so a warning already given is not given again.
    internal static void PostWarnings(App app, City city, IEnumerable<WarningItem> warnings)
    {
        if (!app.Settings.NoticesEnabled || !app.Settings.Weather.Warnings || !Shown(app, city)) return;
        var now = DateTimeOffset.Now;
        string site = string.IsNullOrWhiteSpace(city.LocationId) ? "name:" + city.Name : "id:" + city.LocationId;
        foreach (var warning in WeatherText.Active(warnings, now))
        {
            string identity = string.Join("|", site, warning.Type, warning.Level, warning.Title, warning.Text,
                warning.ExpireTime?.ToString("O", System.Globalization.CultureInfo.InvariantCulture) ?? "");
            var key = "weather:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(identity)));
            var tone = WeatherText.Tone(warning);
            app.Notices.Post(new NoticeInput
            {
                Origin = NoticeOrigin.Internal, AppKey = AppKey, AppName = Loc.T("天气", "Weather"), IconRef = "glyph:warning",
                InstanceKey = key, EventId = key,
                Title = WeatherText.WarningName(warning), Body = warning.Text, Context = city.Brief,
                Category = NoticeCategory.Warning, Level = NoticeLevel.Glow, CreatedAt = now,
                Glow = Swatch(tone), Ink = Ink(tone)
            });
        }
    }

    private static void CheckRain(App app, City city, WeatherSnapshot snapshot)
    {
        var now = WeatherClock.Now(snapshot);
        if (WeatherSummary.Outlook(snapshot, now) is not { } rain) return;
        string place = city.StorageKey();
        if (!rain.Any) { RainAlerted.Remove(place); return; }
        // Precipitation under way, or alerted already: this spell is known.
        if (rain.Raining || !RainAlerted.Add(place)) { RainAlerted.Add(place); return; }
        if (!app.Settings.NoticesEnabled || !app.Settings.Weather.RainAlerts) return;
        app.Notices.Post(new NoticeInput
        {
            Origin = NoticeOrigin.Internal, AppKey = AppKey, AppName = Loc.T("天气", "Weather"), IconRef = "glyph:cloud",
            InstanceKey = "weather:rain:" + place, Title = WeatherSummary.RainAlert(rain), Context = city.Brief,
            Category = NoticeCategory.Info, Level = NoticeLevel.Glow, CreatedAt = DateTimeOffset.Now, Unlisted = true,
            Glow = NoticeStyle.Swatches[0], Ink = "accent"
        });
    }

    // The island's backlight for a warning: the notices' blue, orange (yellow and orange warnings) and red swatches.
    internal static string Swatch(WarningTone tone) => tone switch
    {
        WarningTone.Red => NoticeTones.Error,
        WarningTone.Yellow or WarningTone.Orange => NoticeTones.Warning,
        _ => NoticeStyle.Swatches[0]
    };

    // The color of a warning's words: the theme's accent, caution and danger, and the notices' orange for orange warnings.
    internal static string Ink(WarningTone tone) => tone switch
    {
        WarningTone.Yellow => "caution", WarningTone.Orange => NoticeTones.Warning, WarningTone.Red => "danger", _ => "accent"
    };
}
