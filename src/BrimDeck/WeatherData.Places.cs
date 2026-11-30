using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using BrimDeck.Core;

namespace BrimDeck;

// The city search and the names of located places (PlaceSearch). Words with a Chinese character go to Xiaomi's search (cities and
// counties, in China and abroad) and China Weather's (towns and streets), one request each; only where no town or street bears the
// words, "<words>街道" and then "<words>镇" are asked for, one after the other, stopping at the first that finds one. Latin words go to
// Open-Meteo's place names, and to Xiaomi's only when Open-Meteo cannot be reached. Every request passes the request gate; an answer
// of 403 or 429 there pauses that service by the gate's rules, and the window says the search is unavailable for now.
internal static partial class WeatherData
{
    internal sealed class SearchUnavailable : Exception;
    private static readonly Dictionary<string, PlaceResults> Searched = new(StringComparer.Ordinal);

    internal static async Task<PlaceResults> SearchPlaces(string query, CancellationToken token)
    {
        string typed = query.Trim();
        if (typed.Length == 0) return PlaceResults.None;
        bool english = Loc.IsEnglish;
        string key = (english ? "en|" : "zh|") + typed;
        lock (Searched) if (Searched.TryGetValue(key, out var known)) return known;
        PlaceResults? result = null;
        bool blocked;
        if (PlaceSearch.Chinese(typed))
        {
            var xiaomiRequest = WeatherHttp.GetAsync(PlaceSearch.XiaomiSource, PlaceSearch.XiaomiSearch(typed, english), token);
            var weatherCnRequest = WeatherCn(PlaceSearch.WeatherCnSearch(typed), token);
            var (xiaomiResult, weatherCnResult) = (await xiaomiRequest, await weatherCnRequest);
            var xiaomi = PlaceSearch.ParseXiaomi(xiaomiResult.Body);
            var towns = PlaceSearch.ParseWeatherCn(weatherCnResult.Body);
            foreach (var suffix in new[] { "街道", "镇" })
            {
                if (weatherCnResult.Body is null || !PlaceSearch.WantsTowns(typed, towns)) break;
                towns.AddRange(PlaceSearch.ParseWeatherCn((await WeatherCn(PlaceSearch.WeatherCnSearch(typed + suffix), token)).Body));
            }
            // A town's county that Xiaomi did not return is looked up by its name, three at most.
            var counties = new List<Place>();
            var codes = xiaomi.Select(place => place.Code).ToHashSet(StringComparer.Ordinal);
            foreach (var (code, name) in towns.Where(town => !codes.Contains(town.CountyCode)).Select(town => (town.CountyCode, town.Above[^1])).Distinct().Take(3))
                counties.AddRange(PlaceSearch.ParseXiaomi((await WeatherHttp.GetAsync(PlaceSearch.XiaomiSource, PlaceSearch.XiaomiSearch(name, english), token)).Body).Where(place => place.Code == code));
            blocked = Blocked(xiaomiResult.Status) && Blocked(weatherCnResult.Status);
            if (xiaomiResult.Body is not null || weatherCnResult.Body is not null) result = PlaceSearch.Merge(typed, xiaomi, towns, counties);
        }
        else
        {
            var openMeteo = await WeatherHttp.GetAsync("openmeteo-place", "https://geocoding-api.open-meteo.com/v1/search?count=10&language=en&name=" + Uri.EscapeDataString(typed), token);
            blocked = Blocked(openMeteo.Status);
            if (openMeteo.Body is not null) result = new PlaceResults([.. OpenMeteoPlaces(openMeteo.Body)], []);
            else
            {
                // Open-Meteo out of reach: Xiaomi's, keeping only the places that bear the words (Latin words also bring others).
                var xiaomi = await WeatherHttp.GetAsync(PlaceSearch.XiaomiSource, PlaceSearch.XiaomiSearch(typed, english), token);
                blocked &= Blocked(xiaomi.Status);
                if (xiaomi.Body is not null)
                    result = new PlaceResults([.. PlaceSearch.ParseXiaomi(xiaomi.Body).Where(place => place.Name.Contains(typed, StringComparison.OrdinalIgnoreCase))], []);
            }
        }
        token.ThrowIfCancellationRequested();
        if (result is null) { if (blocked) throw new SearchUnavailable(); throw new HttpRequestException("place search unavailable"); }
        lock (Searched) Searched[key] = result;
        return result;
    }

    // Refused by the gate (cooling down), or told to stop (403, 429).
    private static bool Blocked(int status) => status is 0 or 403 or 429;

    private static Task<HttpResult> WeatherCn(string url, CancellationToken token, Encoding? encoding = null)
        => WeatherHttp.GetAsync(PlaceSearch.WeatherCnSource, url, token, request => request.Headers.Referrer = new Uri(PlaceSearch.WeatherCnReferer), encoding: encoding);

    // Open-Meteo's place names, tidied (GeoNames): the name, the state where it differs, the country.
    private static IEnumerable<Place> OpenMeteoPlaces(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var places = new List<GeoPlace>();
        if (doc.RootElement.TryGetProperty("results", out var list))
            foreach (var c in list.EnumerateArray())
                places.Add(new GeoPlace(Json.Text(c, "name") ?? "", Json.Text(c, "admin1"), Json.Text(c, "admin2"), Json.Text(c, "country"), Json.Text(c, "feature_code"),
                    c.TryGetProperty("population", out var population) && population.ValueKind == JsonValueKind.Number && population.TryGetInt64(out long people) ? people : null,
                    c.GetProperty("latitude").GetDouble(), c.GetProperty("longitude").GetDouble(), Json.Text(c, "timezone"), Json.Text(c, "country_code")));
        foreach (var place in GeoNames.Tidy(places))
        {
            string name = GeoNames.Clean(place.Name), state = GeoNames.Clean(place.Admin1);
            yield return new Place(name, string.IsNullOrEmpty(state) || string.Equals(state, name, StringComparison.OrdinalIgnoreCase) ? [] : [state], GeoNames.Clean(place.Country), PlaceKind.Abroad, place.Latitude, place.Longitude);
        }
    }

    // ---- Names of located places ----

    // The place at a position: in China, Xiaomi's county with its city and province; abroad, BigDataCloud's city, state and
    // country, in the interface's language (its Chinese is in traditional characters, made simplified here). Null when neither
    // answers.
    internal static async Task<string?> NameAt(double latitude, double longitude, CancellationToken token)
    {
        bool english = Loc.IsEnglish;
        var xiaomi = await WeatherHttp.GetAsync(PlaceSearch.XiaomiSource, PlaceSearch.XiaomiReverse(latitude, longitude, english), token);
        if (PlaceSearch.ParseXiaomiReverse(xiaomi.Body) is { Kind: PlaceKind.City or PlaceKind.County } inChina) return inChina.ToCity().Name;
        var bigDataCloud = await WeatherHttp.GetAsync(PlaceSearch.BigDataCloudSource, PlaceSearch.BigDataCloudReverse(latitude, longitude, english), token);
        if (PlaceSearch.ParseBigDataCloud(bigDataCloud.Body) is not { } abroad) return null;
        string name = PlaceSearch.AbroadName(abroad.City, abroad.Subdivision, abroad.Country);
        return english ? name : Simplified(name);
    }

    // The place of the network address by China Weather: its county (looked up in Xiaomi's search for its position and full name)
    // when the address is in mainland China; null otherwise.
    internal static async Task<City?> PlaceOfAddress(CancellationToken token)
    {
        var ip = await WeatherCn(PlaceSearch.WeatherCnIp, token, Encoding.GetEncoding(936));
        if (PlaceSearch.ParseIp(ip.Body) is not { } found) return null;
        string code = found.Code[..9];
        var places = PlaceSearch.ParseXiaomi((await WeatherHttp.GetAsync(PlaceSearch.XiaomiSource, PlaceSearch.XiaomiSearch(found.County, Loc.IsEnglish), token)).Body);
        var county = places.FirstOrDefault(place => place.Code == code) ?? places.FirstOrDefault(place => place.Kind is PlaceKind.City or PlaceKind.County);
        if (county?.Latitude is null) return null;
        // The network address is good to the city only: the county's name is not claimed, its city's is.
        var city = county.Kind == PlaceKind.County && county.Above.Length >= 2 ? county with { Name = county.Above[^1], Above = county.Above[..^1], Kind = PlaceKind.City } : county;
        return city.ToCity() with { CountryCode = "CN" };
    }

    static WeatherData() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    // Traditional characters into simplified, by Windows (LCMapStringEx with LCMAP_SIMPLIFIED_CHINESE): "西雅圖" → "西雅图".
    internal static string Simplified(string text)
    {
        if (text.Length == 0) return text;
        const uint LCMAP_SIMPLIFIED_CHINESE = 0x02000000;
        var buffer = new char[text.Length * 2 + 1];
        int written = LCMapStringEx("zh-CN", LCMAP_SIMPLIFIED_CHINESE, text, text.Length, buffer, buffer.Length, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        return written > 0 ? new string(buffer, 0, written) : text;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int LCMapStringEx(string locale, uint flags, string source, int sourceLength, [Out] char[] destination, int destinationLength, IntPtr version, IntPtr reserved, IntPtr sortHandle);
}
