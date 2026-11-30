using BrimDeck.Core;

// The city search and the names of located places, from responses recorded on 2026-11-30 (shortened): Xiaomi's search for "杭州",
// "余杭", "东莞" and "Tokyo", China Weather's for "余杭", "东莞" and "天荒坪", and BigDataCloud's place at Seattle. Nothing here reaches
// the network.
static class PlaceSearchTests
{
    private const string XiaomiHangzhou = """[{"affiliation":"浙江, 中国","key":"weathercn:101210101","latitude":"30.319","locationKey":"weathercn:101210101","longitude":"120.165","name":"杭州市","status":0,"timeZoneShift":28800},{"affiliation":"杭州市, 浙江, 中国","key":"weathercn:101210103","latitude":"29.846","locationKey":"weathercn:101210103","longitude":"119.573","name":"桐庐县","status":0},{"affiliation":"杭州市, 浙江, 中国","key":"weathercn:101210115","latitude":"30.419","locationKey":"weathercn:101210115","longitude":"120.299","name":"临平区","status":0},{"affiliation":"杭州市, 浙江, 中国","key":"weathercn:101210116","latitude":"30.3","locationKey":"weathercn:101210116","longitude":"120.4","name":"钱塘区","status":0},{"affiliation":"杭州市, 浙江, 中国","key":"weathercn:101210110","latitude":"30.3","locationKey":"weathercn:101210110","longitude":"120.4","name":"江干区","status":0}]""";
    private const string XiaomiYuhang = """[{"affiliation":"杭州市, 浙江, 中国","key":"weathercn:101210106","latitude":"30.274","locationKey":"weathercn:101210106","longitude":"119.979","name":"余杭区","status":0,"timeZoneShift":28800}]""";
    private const string XiaomiDongguan = """[{"affiliation":"广东, 中国","key":"weathercn:101281601","latitude":"23.02","locationKey":"weathercn:101281601","longitude":"113.752","name":"东莞市","status":0,"timeZoneShift":28800}]""";
    private const string XiaomiTokyo = """[{"affiliation":"Tokyo, Japan","key":"accu:226396","latitude":"35.683","locationKey":"accu:226396","longitude":"139.809","name":"Tokyo","status":0,"timeZoneShift":32400},{"affiliation":"Central, Papua New Guinea","key":"accu:847621","latitude":"-8.4","locationKey":"accu:847621","longitude":"147.15","name":"Tokyo","status":0}]""";
    private const string WeatherCnYuhang = """([{"ref":"101210106~zhejiang~余杭~Yuhang~余杭~Yuhang~571~311100~YH~浙江"},{"ref":"101210106001~zhejiang~百丈镇~baizhangzhen~余杭~yuhang~0571~311100~zhejiang~浙江"},{"ref":"101210106002~zhejiang~仓前街道~cangqianjiedao~余杭~yuhang~0571~311100~zhejiang~浙江"},{"ref":"101210106015~zhejiang~五常街道~wuchangjiedao~余杭~yuhang~0571~311100~zhejiang~浙江"},{"ref":"101210106016~zhejiang~余杭街道~yuhangjiedao~余杭~yuhang~0571~311100~zhejiang~浙江"}])""";
    private const string WeatherCnDongguan = """([{"ref":"101281601~guangdong~东莞~Dongguan~东莞~Dongguan~769~523000~DG~广东"},{"ref":"10128160102A~guangdong~东莞市景点科学技术博物馆~Dongguan Science & Technology Museum~东莞市景点科学技术博物馆~Dongguan Science & Technology Museum~null~523000~null~广东省景点"},{"ref":"101121503004~shandong~东莞镇~dongguanzhen~莒县~juxian~0633~276500~shandong~山东"},{"ref":"101280207003~guangdong~东莞大岭山（南雄）产业转移工业园~dongguandalingshan~南雄~nanxiong~0751~512400~guangdong~广东"},{"ref":"101281601001~guangdong~茶山镇~chashanzhen~东莞~dongguan~0769~523000~guangdong~广东"}])""";
    private const string WeatherCnTianhuangping = """([{"ref":"101210203008~zhejiang~天荒坪镇~tianhuangpingzhen~安吉~anji~0572~313300~zhejiang~浙江"},{"ref":"10121020301B~zhejiang~江南天池滑雪场（安吉天荒坪滑雪场）~jiangnantianchihuaxuechang~江南天池滑雪场~x~572~313300~JNTCIXCAJTIPIXC~浙江"}])""";
    private const string XiaomiAnji = """[{"affiliation":"湖州市, 浙江, 中国","key":"weathercn:101210203","latitude":"30.624","locationKey":"weathercn:101210203","longitude":"119.558","name":"安吉县","status":0}]""";
    private const string BigDataCloudSeattle = """{"latitude":47.6062,"longitude":-122.3321,"countryName":"United States of America","countryCode":"US","principalSubdivision":"Washington","city":"Seattle","locality":"Seattle"}""";

    public static void Run(Action<string, bool> check)
    {
        var hangzhou = PlaceSearch.Merge("杭州", PlaceSearch.ParseXiaomi(XiaomiHangzhou), []);
        check("Place search: 杭州 finds 杭州市 first, a city of 浙江省", hangzhou.Places.FirstOrDefault() is { Name: "杭州市", Kind: PlaceKind.City } first && first.Above.SequenceEqual(["浙江省"]));
        check("Place search: a city's districts lie below it, the districts before the counties", hangzhou.Below.Select(place => place.Name).SequenceEqual(["临平区", "钱塘区", "桐庐县"]));
        check("Place search: of two places at the very same position the first stays (江干区 merged into 钱塘区)", !hangzhou.Below.Any(place => place.Name == "江干区"));

        var towns = PlaceSearch.ParseWeatherCn(WeatherCnYuhang);
        check("China Weather: only towns and streets, with their county's number", towns.Count == 4 && towns.All(town => town.CountyCode == "101210106") && towns[1].Kind == PlaceKind.Street && towns[0].Kind == PlaceKind.Town);
        var yuhang = PlaceSearch.Merge("余杭", PlaceSearch.ParseXiaomi(XiaomiYuhang), towns);
        check("Place search: 余杭 finds 余杭区 and 余杭街道 up top", yuhang.Places.Select(place => place.Name).SequenceEqual(["余杭区", "余杭街道"]));
        check("Place search: a county's towns and streets lie below it, at the county's position", yuhang.Below.Select(place => place.Name).SequenceEqual(["百丈镇", "仓前街道", "五常街道"]) && yuhang.Below.All(place => place.Latitude == 30.274));
        var wuchang = yuhang.Below.First(place => place.Name == "五常街道");
        check("Place search: a street's levels from the largest, and its city's name", wuchang.Above.SequenceEqual(["浙江省", "杭州市", "余杭区"]) && wuchang.ToCity().Name == "五常街道 · 余杭区 · 杭州市 · 浙江省 · 中国");

        var dongguanTowns = PlaceSearch.ParseWeatherCn(WeatherCnDongguan);
        check("China Weather: no scenic spot, no industrial park, no county without its suffix", dongguanTowns.Select(town => town.Name).SequenceEqual(["东莞镇", "茶山镇"]));
        var dongguan = PlaceSearch.Merge("东莞", PlaceSearch.ParseXiaomi(XiaomiDongguan), dongguanTowns);
        check("Place search: 东莞 finds 东莞市 first; a town of another county without a known county is left out", dongguan.Places.FirstOrDefault()?.Name == "东莞市" && !dongguan.Places.Concat(dongguan.Below).Any(place => place.Name == "东莞镇"));
        check("Place search: a city without counties lists its towns below it", dongguan.Below.Select(place => place.Name).SequenceEqual(["茶山镇"]));
        check("China Weather: an airport or an industrial zone is no town", PlaceSearch.ParseWeatherCn("""([{"ref":"101280601029~guangdong~深圳市宝安国际机场~x~宝安~baoan~0755~518000~guangdong~广东"},{"ref":"101280601030~guangdong~深圳市大工业区~x~坪山~pingshan~0755~518000~guangdong~广东"}])""").Count == 0);

        var anji = PlaceSearch.Merge("天荒坪", [], PlaceSearch.ParseWeatherCn(WeatherCnTianhuangping), PlaceSearch.ParseXiaomi(XiaomiAnji));
        check("Place search: 天荒坪 finds 天荒坪镇 of 安吉县, through the county looked up for it", anji.Places.SingleOrDefault() is { Name: "天荒坪镇" } town && town.Above.SequenceEqual(["浙江省", "湖州市", "安吉县"]) && town.Latitude == 30.624);
        check("Place search: no further search once a town bears the words, nor for words with a suffix",
            !PlaceSearch.WantsTowns("余杭", towns) && PlaceSearch.WantsTowns("五常", []) && !PlaceSearch.WantsTowns("五常街道", []) && !PlaceSearch.WantsTowns("Tokyo", []));

        var tokyo = PlaceSearch.ParseXiaomi(XiaomiTokyo);
        check("Place search abroad: the name, the state where it differs, the country", tokyo[0] is { Name: "Tokyo", Kind: PlaceKind.Abroad, Country: "Japan" } t && t.Above.Length == 0 && tokyo[1].Above.SequenceEqual(["Central"]));
        check("Provinces by their full names", PlaceSearch.Province("浙江") == "浙江省" && PlaceSearch.Province("广西") == "广西壮族自治区" && PlaceSearch.Province("上海") == "上海市" && PlaceSearch.Province("香港") == "香港特别行政区");

        check("China Weather by the network address", PlaceSearch.ParseIp("""var ip="203.0.113.7";var id="101210106";var addr="浙江,杭州,余杭";""") == ("101210106", "浙江", "杭州", "余杭") && PlaceSearch.ParseIp("var ip=\"x\";") is null);
        var seattle = PlaceSearch.ParseBigDataCloud(BigDataCloudSeattle);
        check("BigDataCloud: the city, the state and the country", seattle is { City: "Seattle", Subdivision: "Washington", CountryCode: "US" } && PlaceSearch.AbroadName("Seattle", "Washington", "United States of America") == "Seattle · Washington · United States of America"
            && PlaceSearch.AbroadName("Tokyo", "Tokyo", "Japan") == "Tokyo · Japan");
        check("Words with Chinese characters go to China's services", PlaceSearch.Chinese("五常") && !PlaceSearch.Chinese("Tokyo"));
    }
}
