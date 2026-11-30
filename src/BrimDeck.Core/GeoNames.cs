namespace BrimDeck.Core;

// A place as Open-Meteo's geocoder gives it (GeoNames underneath): its name, the levels above it, what kind of place it is
// (feature_code: PPLC a capital, PPLA to PPLA5 the seat of a first to fifth level division, PPL any populated place) and its
// population where known.
public sealed record GeoPlace(string Name, string? Admin1, string? Admin2, string? Country, string? Feature, long? Population,
    double Latitude, double Longitude, string? TimeZone = null, string? CountryCode = null);

// The geocoder's results put in order before they are listed: the same name is shared by a city and by villages that took it
// (searching "深圳" also finds a village of 6,700 in Taoyuan and one with no population in Quanzhou). Cities and district seats come
// first, the larger first; a village under 10,000 people is left out when a city or a district seat is among the results. A
// place's name lists the levels above it once each, without one that repeats the name, and an entry written as two spellings
// ("臺灣省 or 台灣省") gives one.
public static class GeoNames
{
    public const long SmallPlace = 10_000;

    // 0 a capital, 1 to 5 the seat of a division by its level, 6 another populated place, 7 anything else.
    public static int Level(string? feature) => feature switch
    {
        "PPLC" or "PPLG" => 0,
        "PPLA" => 1,
        "PPLA2" => 2,
        "PPLA3" => 3,
        "PPLA4" => 4,
        "PPLA5" => 5,
        { } code when code.StartsWith("ADM", StringComparison.Ordinal) => 2,
        { } code when code.StartsWith("PPL", StringComparison.Ordinal) => 6,
        _ => 7
    };

    public static List<GeoPlace> Tidy(IEnumerable<GeoPlace> places)
    {
        var list = places.ToList();
        bool seats = list.Any(place => Level(place.Feature) <= 5);
        return [.. list.Select((place, index) => (Place: place, Index: index))
            .Where(item => !seats || Level(item.Place.Feature) <= 5 || (item.Place.Population ?? 0) >= SmallPlace)
            .OrderBy(item => Level(item.Place.Feature)).ThenByDescending(item => item.Place.Population ?? 0).ThenBy(item => item.Index)
            .Select(item => item.Place)];
    }

    // "深圳 · 广东 · 中国": the name, then the second level, the first and the country, each once and none that repeats the name.
    public static string FullName(GeoPlace place)
    {
        string name = Clean(place.Name);
        var levels = new List<string> { name };
        foreach (var level in new[] { place.Admin2, place.Admin1, place.Country })
        {
            string clean = Clean(level);
            if (clean.Length == 0 || levels.Contains(clean, StringComparer.OrdinalIgnoreCase)) continue;
            if (name.Length > 0 && (clean.StartsWith(name, StringComparison.OrdinalIgnoreCase) || name.StartsWith(clean, StringComparison.OrdinalIgnoreCase))) continue;
            levels.Add(clean);
        }
        return City.Compose([.. levels]);
    }

    // One spelling of a name the geocoder gives as two ("臺灣省 or 台灣省"): the second, the one it lists as the other form.
    public static string Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        string value = text.Trim();
        int or = value.IndexOf(" or ", StringComparison.Ordinal);
        return or > 0 && value[(or + 4)..].Trim() is { Length: > 0 } other ? other : value;
    }

    // Whether a place the geocoder found for a name may stand for a position known to city precision (the network address's):
    // within 100 km of it. A farther place of the same name is another place, and its name is not to be joined to the position.
    public static bool Near(GeoPlace place, double latitude, double longitude) => Geo.DistanceKm(latitude, longitude, place.Latitude, place.Longitude) <= 100;
}
