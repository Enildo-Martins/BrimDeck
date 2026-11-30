using System.Globalization;
using System.Text.Json;

namespace BrimDeck.Core;

// What a place found by a search is.
public enum PlaceKind { City, County, Street, Town, Village, Abroad }

// A place found by the city search: its full name as the source gives it ("东莞市", "余杭区", "五常街道"), the levels above it from the
// largest ("浙江省", "杭州市", "余杭区"), its country, what it is, where it lies, and the China Weather numbers of the place and of
// its county ("101210106015", "101210106"); abroad, the levels are the state or province.
public sealed record Place(string Name, string[] Above, string Country, PlaceKind Kind, double? Latitude, double? Longitude, string Code = "", string CountyCode = "")
{
    // The city the weather is fetched for: the name and the levels above it from the smallest, then the country.
    public City ToCity() => new(City.Compose([Name, .. Above.Reverse(), Country]), Latitude ?? 0, Longitude ?? 0);
}

// What one search shows: the places that answer the words typed, and under a line the next level of the first (a city's
// districts and counties, a county's towns and streets).
public sealed record PlaceResults(List<Place> Places, List<Place> Below)
{
    public static readonly PlaceResults None = new([], []);
}

// The city search and the names of located places, from two services in China and two abroad (dev notes: the search uses
// Xiaomi's weather service for cities and counties in China and abroad, China Weather for towns and streets; the reverse lookups
// use Xiaomi in China and BigDataCloud abroad). Neither Chinese service is a published API: their addresses and fixed parameters
// are kept here, together, and the app falls back to Open-Meteo where they fail.
public static class PlaceSearch
{
    public const string XiaomiSource = "xiaomi-place", WeatherCnSource = "weathercn-place", BigDataCloudSource = "bigdatacloud";
    public static string XiaomiSearch(string name, bool english) => "https://weatherapi.market.xiaomi.com/wtr-v3/location/city/search?name=" + Uri.EscapeDataString(name) + "&locale=" + (english ? "en_us" : "zh_cn");
    public static string XiaomiReverse(double latitude, double longitude, bool english) => FormattableString.Invariant($"https://weatherapi.market.xiaomi.com/wtr-v3/location/city/geo?latitude={latitude:0.####}&longitude={longitude:0.####}&locale={(english ? "en_us" : "zh_cn")}");
    public static string WeatherCnSearch(string name) => "https://toy1.weather.com.cn/search?cityname=" + Uri.EscapeDataString(name);
    public const string WeatherCnIp = "https://wgeo.weather.com.cn/ip/";
    // China Weather answers only what looks like its own pages asking.
    public const string WeatherCnReferer = "https://www.weather.com.cn/";
    public static string BigDataCloudReverse(double latitude, double longitude, bool english) => FormattableString.Invariant($"https://api.bigdatacloud.net/data/reverse-geocode-client?latitude={latitude:0.####}&longitude={longitude:0.####}&localityLanguage={(english ? "en" : "zh")}");

    // Words with a Chinese character are searched in China's services; Latin words in Open-Meteo's place names.
    public static bool Chinese(string text) => text.Any(ch => ch >= '㐀' && ch <= '鿿');

    private static readonly string[] Suffixes = ["特别行政区", "自治州", "自治县", "街道", "地区", "市", "区", "县", "旗", "盟", "镇", "乡", "村"];
    public static bool HasSuffix(string text) => Suffixes.Any(suffix => text.EndsWith(suffix, StringComparison.Ordinal));

    // A province, region or municipality by its full name: "浙江" → "浙江省", "广西" → "广西壮族自治区".
    public static string Province(string name)
    {
        name = name.Trim();
        if (name.Length == 0 || name.EndsWith('省') || name.EndsWith("自治区", StringComparison.Ordinal) || name.EndsWith("行政区", StringComparison.Ordinal) || name.EndsWith('市')) return name;
        return name switch
        {
            "北京" or "天津" or "上海" or "重庆" => name + "市",
            "内蒙古" => "内蒙古自治区", "广西" => "广西壮族自治区", "西藏" => "西藏自治区", "宁夏" => "宁夏回族自治区", "新疆" => "新疆维吾尔自治区",
            "香港" or "澳门" => name + "特别行政区",
            _ when Chinese(name) => name + "省",
            _ => name
        };
    }

    private static bool InChina(string country) => country is "中国" or "China";

    // Xiaomi's search: [{name, affiliation "杭州市, 浙江, 中国", latitude, longitude, key "weathercn:101210106" or "accu:…"}].
    public static List<Place> ParseXiaomi(string? json)
    {
        var places = new List<Place>();
        if (string.IsNullOrWhiteSpace(json)) return places;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return places;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                string name = Json.Text(item, "name")?.Trim() ?? "";
                if (name.Length == 0) continue;
                var levels = (Json.Text(item, "affiliation") ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
                string country = levels.Count > 0 ? levels[^1] : "";
                if (levels.Count > 0) levels.RemoveAt(levels.Count - 1);
                double? Number(string field) => double.TryParse(Json.Text(item, field), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
                string key = Json.Text(item, "locationKey") ?? Json.Text(item, "key") ?? "";
                string code = key.StartsWith("weathercn:", StringComparison.Ordinal) ? key["weathercn:".Length..] : "";
                if (InChina(country))
                {
                    // From the largest: the province first. Two levels above (city, province) make a county; one, a city.
                    levels.Reverse();
                    if (levels.Count > 0) levels[0] = Province(levels[0]);
                    var kind = levels.Count >= 2 ? PlaceKind.County : PlaceKind.City;
                    places.Add(new Place(name, [.. levels.Where(level => level != name)], country, kind, Number("latitude"), Number("longitude"), code, kind == PlaceKind.County ? code : ""));
                }
                else
                {
                    // Abroad: the state or province, unless it repeats the name.
                    levels.Reverse();
                    places.Add(new Place(name, [.. levels.Where(level => !string.Equals(level, name, StringComparison.OrdinalIgnoreCase)).Take(1)], country, PlaceKind.Abroad, Number("latitude"), Number("longitude"), key));
                }
            }
        }
        catch (JsonException) { }
        return places;
    }

    // China Weather's search, as a script: ([{"ref":"101210106015~zhejiang~五常街道~wuchangjiedao~余杭~yuhang~0571~311100~zhejiang~浙江"}]).
    // Only towns and streets (twelve digits, the first nine the county's); scenic spots (numbers with letters), airports and
    // industrial zones are left out, and its cities and counties come from Xiaomi, with their full names and positions.
    public static List<Place> ParseWeatherCn(string? body)
    {
        var places = new List<Place>();
        if (string.IsNullOrWhiteSpace(body)) return places;
        string text = body.Trim();
        int from = text.IndexOf('['), to = text.LastIndexOf(']');
        if (from < 0 || to <= from) return places;
        try
        {
            using var doc = JsonDocument.Parse(text[from..(to + 1)]);
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var fields = (Json.Text(item, "ref") ?? "").Split('~');
                if (fields.Length < 6) continue;
                string id = fields[0], name = fields[2].Trim(), county = fields[4].Trim(), province = fields[^1].Trim();
                if (id.Length != 12 || !id.All(char.IsAsciiDigit) || name.Length == 0) continue;
                // Administrative places only: an airport, an industrial zone or a park comes with a number of the same form.
                if (!new[] { "街道", "镇", "乡", "村", "苏木" }.Any(suffix => name.EndsWith(suffix, StringComparison.Ordinal))) continue;
                var kind = name.EndsWith("街道", StringComparison.Ordinal) ? PlaceKind.Street : name.EndsWith('村') ? PlaceKind.Village : PlaceKind.Town;
                places.Add(new Place(name, [.. new[] { Province(province), county }.Where(level => level.Length > 0)], "中国", kind, null, null, id, id[..9]));
            }
        }
        catch (JsonException) { }
        return places;
    }

    // China Weather's place by the network address: var ip="…";var id="101281601";var addr="广东,东莞,东莞"; (GBK).
    public static (string Code, string Province, string City, string County)? ParseIp(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        string? Value(string name)
        {
            int at = body.IndexOf("var " + name + "=\"", StringComparison.Ordinal);
            if (at < 0) return null;
            at += name.Length + 6;
            int end = body.IndexOf('"', at);
            return end > at ? body[at..end] : null;
        }
        var parts = (Value("addr") ?? "").Split(',', StringSplitOptions.TrimEntries);
        string code = Value("id") ?? "";
        if (code.Length < 9 || !code.All(char.IsAsciiDigit) || parts.Length < 3 || parts.Any(part => part.Length == 0)) return null;
        return (code, parts[0], parts[1], parts[2]);
    }

    // Xiaomi's place at a position: [{name "拱墅", affiliation "杭州, 浙江, 中国", key "weathercn:101210112"}].
    public static Place? ParseXiaomiReverse(string? json) => ParseXiaomi(json).FirstOrDefault();

    // BigDataCloud's place at a position: the city, the state and the country ("Seattle", "Washington", "United States of America").
    public static (string City, string Subdivision, string Country, string CountryCode)? ParseBigDataCloud(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string city = Json.Text(root, "city") is { Length: > 0 } c ? c : Json.Text(root, "locality") ?? "";
            string country = Json.Text(root, "countryName") ?? "";
            if (city.Length == 0 && country.Length == 0) return null;
            return (city, Json.Text(root, "principalSubdivision") ?? "", country, Json.Text(root, "countryCode") ?? "");
        }
        catch (JsonException) { return null; }
    }

    // A place's name abroad from BigDataCloud: "西雅图 · 华盛顿州 · 美国", the state left out where it repeats the city.
    public static string AbroadName(string city, string subdivision, string country)
        => City.Compose([city, string.Equals(subdivision, city, StringComparison.OrdinalIgnoreCase) || subdivision.StartsWith(city, StringComparison.OrdinalIgnoreCase) ? "" : subdivision, country]);

    // The results of one search, in order. typed: the words as entered. towns: China Weather's towns and streets, whose county
    // (with its city and position) is looked up among the Xiaomi results, counties: other counties found for them.
    public static PlaceResults Merge(string typed, List<Place> xiaomi, List<Place> towns, List<Place>? counties = null)
    {
        typed = typed.Trim();
        var byCode = xiaomi.Concat(counties ?? []).Where(place => place.Code.Length == 9).GroupBy(place => place.Code).ToDictionary(group => group.Key, group => group.First());
        var all = new List<Place>();
        foreach (var place in xiaomi) all.Add(place);
        foreach (var town in towns)
        {
            // A town takes its county's position and the county's levels: "浙江省 · 杭州市 · 余杭区".
            if (!byCode.TryGetValue(town.CountyCode, out var county) || county.Latitude is null) continue;
            all.Add(town with { Above = [.. county.Above, county.Name], Latitude = county.Latitude, Longitude = county.Longitude });
        }
        // The same place twice (the same name and levels), or two places at the very same position (a district abolished and
        // merged keeps its successor's coordinates, as 江干区 and 钱塘区 do): the first stays.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var unique = new List<Place>();
        foreach (var place in all)
        {
            string name = place.Name + "|" + string.Join("|", place.Above), at = place.Kind is PlaceKind.City or PlaceKind.County or PlaceKind.Abroad
                ? FormattableString.Invariant($"@{place.Latitude:0.###},{place.Longitude:0.###}") : "";
            if (!seen.Add(name)) continue;
            if (at.Length > 0 && !seen.Add(at)) continue;
            unique.Add(place);
        }
        bool Exact(Place place) => place.Name == typed || place.Name.StartsWith(typed, StringComparison.Ordinal) && Suffixes.Contains(place.Name[typed.Length..]);
        int Rank(PlaceKind kind) => kind switch { PlaceKind.City => 0, PlaceKind.County => 1, PlaceKind.Street or PlaceKind.Town => 2, PlaceKind.Village => 3, _ => 0 };
        var ordered = unique.Select((place, index) => (Place: place, Index: index))
            .OrderBy(item => Exact(item.Place) ? 0 : item.Place.Name.Contains(typed, StringComparison.OrdinalIgnoreCase) ? 1 : 2)
            .ThenBy(item => Rank(item.Place.Kind)).ThenBy(item => item.Index).Select(item => item.Place).ToList();
        if (ordered.Count == 0) return PlaceResults.None;
        // The next level of the first place, under a line: a city's districts (then its counties and county-level cities), a
        // county's towns and streets.
        var first = ordered[0];
        var below = first.Kind switch
        {
            // A city without counties of its own (东莞市) has its towns.
            PlaceKind.City when ordered.Any(place => place.Kind == PlaceKind.County && place.Above.Contains(first.Name))
                => ordered.Where(place => place.Kind == PlaceKind.County && place.Above.Contains(first.Name)).OrderBy(place => place.Name.EndsWith('区') ? 0 : 1).ToList(),
            PlaceKind.City => ordered.Where(place => place.Kind is PlaceKind.Street or PlaceKind.Town or PlaceKind.Village && place.CountyCode == first.Code).ToList(),
            PlaceKind.County => ordered.Where(place => place.Kind is PlaceKind.Street or PlaceKind.Town or PlaceKind.Village && place.CountyCode == first.Code).ToList(),
            _ => []
        };
        // A place named as typed stays up top ("余杭街道" for "余杭").
        below = [.. below.Where(place => !Exact(place))];
        var shown = ordered.Where(place => !below.Contains(place)).ToList();
        return new PlaceResults(shown, below);
    }

    // Whether a further search for "<words>街道" and then "<words>镇" may find what China Weather's twenty answers left out: no
    // town or street among the results bears the words, and they carry no suffix of their own.
    public static bool WantsTowns(string typed, IEnumerable<Place> towns)
        => Chinese(typed) && !HasSuffix(typed.Trim()) && !towns.Any(town => town.Name.Contains(typed.Trim(), StringComparison.Ordinal));
}
