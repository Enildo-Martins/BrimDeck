using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck;

internal static class WeatherNotices
{
    // 预警到达时像其它来源一样发一条桌面通知：走 NoticeCenter.Post 复用去重、筛选与展示链路。
    // EventId 用「城市 + 内容 + 到期时刻」标识这一次出现，同一条预警反复刷新不会重复弹。
    internal static void PostWarnings(App app, City city, City? selection, IEnumerable<WarningItem> warnings)
    {
        if (!app.Settings.NoticesEnabled || !app.Settings.Weather.WarningsEnabled(selection)) return;
        var now = DateTimeOffset.Now;
        string appKey = NoticeKeys.Internal("weather");
        foreach (var warning in warnings)
        {
            if (warning.ExpireTime is { } expiry && expiry <= now) continue;
            string identity = string.Join("|", city.StorageKey(), warning.Type, warning.Level, warning.Title, warning.Text,
                warning.ExpireTime?.ToString("O", System.Globalization.CultureInfo.InvariantCulture) ?? "");
            var key = "weather:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(identity)));
            app.Notices.Post(new NoticeInput
            {
                Origin = NoticeOrigin.Internal,
                AppKey = appKey,
                AppName = Loc.T("天气", "Weather"),
                InstanceKey = key,
                EventId = key,
                Title = string.IsNullOrWhiteSpace(warning.Level)
                    ? warning.Title
                    : Loc.T("气象预警", "Weather alert") + "·" + warning.Level + " " + warning.Title,
                Body = warning.Text,
                Context = city.Brief,
                Category = NoticeCategory.Warning,
                CreatedAt = now
            });
        }
    }
}
