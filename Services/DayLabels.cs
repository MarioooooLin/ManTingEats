using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;

namespace ManTingEats.Services;

/// <summary>營業日資訊的顯示文字（v45），各頁共用，避免文字不一致。</summary>
public static class DayLabels
{
    public const string Separator = " · ";

    public static string Text(Weather w) => w switch
    {
        Weather.Sunny => "☀️晴",
        Weather.Cloudy => "☁️陰",
        Weather.Showers => "🌦️短暫雨",
        Weather.Rain => "🌧️雨",
        Weather.HeavyRain => "⛈️大雨",
        Weather.Typhoon => "🌀颱風",
        _ => throw new ArgumentOutOfRangeException(nameof(w), w, null)
    };

    public static string Text(Feel f) => f switch
    {
        Feel.Cold => "🥶冷",
        Feel.Comfortable => "🙂舒適",
        Feel.Hot => "🥵熱",
        _ => throw new ArgumentOutOfRangeException(nameof(f), f, null)
    };

    /// <summary>依序為天氣、體感、節日名稱、活動標籤（依 SortOrder）；全部沒有時回空字串。</summary>
    public static string Summary(DayInfo? info, IEnumerable<Holiday> holidays)
    {
        var parts = new List<string>();
        if (info?.Weather is { } w) parts.Add(Text(w));
        if (info?.Feel is { } f) parts.Add(Text(f));
        parts.AddRange(holidays.Select(h => h.Name));
        if (info is not null)
        {
            parts.AddRange(info.EventTags
                .Where(t => t.EventTag is not null)
                .OrderBy(t => t.EventTag!.SortOrder)
                .Select(t => t.EventTag!.Name));
        }
        return string.Join(Separator, parts);
    }
}
