using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ManTingEats.Services;

public enum HolidayKind { NationalHoliday, LongWeekend, MakeupWorkday, Festival }

public sealed record Holiday(string Name, HolidayKind Kind);

/// <summary>政府日曆的「例外日」：平日放假（IsHoliday=true）或週末補班（IsHoliday=false）；沒列在資料裡的日子依週末判斷。</summary>
public sealed record OfficialDay(DateTime Date, string? Name, bool IsHoliday);

/// <summary>
/// 節日計算（v45）：政府放假日（國定假日、連假、補班日）來自內嵌的辦公日曆資料，
/// 不放假但影響生意的節日（情人節、七夕、尾牙季等）依規則計算，不必每年更新。
/// </summary>
public static class HolidayCalendar
{
    /// <summary>不放假節日的固定順序（同日多個節日時的顯示順序，也是統計的排列順序）。</summary>
    public static readonly IReadOnlyList<string> FestivalOrder =
        ["西洋情人節", "母親節", "父親節", "萬聖節", "七夕", "中元節", "平安夜", "聖誕節", "跨年夜", "尾牙季"];

    private static readonly TaiwanLunisolarCalendar Lunar = new();

    // 資料檔只存例外日，載入一次後全程共用；放在 Lazy 避免啟動時就讀資源，也避免多執行緒重複載入。
    private static readonly Lazy<(IReadOnlyDictionary<DateTime, OfficialDay> Days, IReadOnlySet<int> Years)> Embedded = new(LoadEmbedded);

    /// <summary>該年度是否有政府日曆資料；沒有時放假日不會自動標示，首頁據此提醒更新。</summary>
    public static bool HasOfficialData(int year) => Embedded.Value.Years.Contains(year);

    public static IReadOnlyList<Holiday> For(DateTime date) => For(date, Embedded.Value.Days);

    /// <summary>傳入自訂的政府日曆（測試用）。回傳順序：國定假日 → 連假 → 補班日 → 不放假節日。</summary>
    public static IReadOnlyList<Holiday> For(DateTime date, IReadOnlyDictionary<DateTime, OfficialDay> official)
    {
        date = date.Date;
        var result = new List<Holiday>();

        if (official.TryGetValue(date, out var day))
        {
            if (day.IsHoliday && !string.IsNullOrWhiteSpace(day.Name))
                result.Add(new Holiday(day.Name, HolidayKind.NationalHoliday));
        }

        var length = LongWeekendLength(date, official);
        if (length >= 3)
            result.Add(new Holiday($"連假（{length} 天）", HolidayKind.LongWeekend));

        if (day is { IsHoliday: false } && IsWeekend(date))
            result.Add(new Holiday("補班日", HolidayKind.MakeupWorkday));

        var festivals = Festivals(date);
        foreach (var name in FestivalOrder)
            if (festivals.Contains(name))
                result.Add(new Holiday(name, HolidayKind.Festival));

        return result;
    }

    private static bool IsWeekend(DateTime d) => d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

    private static bool IsOffDay(DateTime d, IReadOnlyDictionary<DateTime, OfficialDay> official) =>
        official.TryGetValue(d, out var day) ? day.IsHoliday : IsWeekend(d);

    /// <summary>包含該日的連續放假天數；該日不放假回 0。往前後找不限年度，所以跨年連假只要兩年資料都在就算得出來。</summary>
    private static int LongWeekendLength(DateTime date, IReadOnlyDictionary<DateTime, OfficialDay> official)
    {
        if (!IsOffDay(date, official)) return 0;
        var count = 1;
        // 日期貼近 DateTime 邊界時 AddDays 會丟 ArgumentOutOfRangeException，所以先檢查邊界再往前後走
        for (var d = date; d > DateTime.MinValue.Date && IsOffDay(d.AddDays(-1), official); d = d.AddDays(-1)) count++;
        for (var d = date; d < DateTime.MaxValue.Date && IsOffDay(d.AddDays(1), official); d = d.AddDays(1)) count++;
        return count;
    }

    private static HashSet<string> Festivals(DateTime d)
    {
        var set = new HashSet<string>();
        if (d is { Month: 2, Day: 14 }) set.Add("西洋情人節");
        // 母親節：5 月第二個星期日，日期落在 8～14 日
        if (d is { Month: 5, DayOfWeek: DayOfWeek.Sunday, Day: >= 8 and <= 14 }) set.Add("母親節");
        if (d is { Month: 8, Day: 8 }) set.Add("父親節");
        if (d is { Month: 10, Day: 31 }) set.Add("萬聖節");
        if (d is { Month: 12, Day: 24 }) set.Add("平安夜");
        if (d is { Month: 12, Day: 25 }) set.Add("聖誕節");
        if (d is { Month: 12, Day: 31 }) set.Add("跨年夜");

        // TaiwanLunisolarCalendar 只支援有限年份，超出範圍就不計農曆節日，避免例外讓整個頁面壞掉
        // 先比對上限再 AddDays：d 接近 DateTime.MaxValue 時 d.AddDays(1) 本身就會丟例外（登記到 9999 年曾造成活動頁 500）
        if (d < Lunar.MinSupportedDateTime || d.Date >= Lunar.MaxSupportedDateTime.Date) return set;

        var (month, day, isLeap) = LunarDate(d);
        // 閏月只取非閏月的日期，所以閏七月不會讓七夕、中元出現兩次
        if (month == 7 && !isLeap)
        {
            if (day == 7) set.Add("七夕");
            if (day == 15) set.Add("中元節");
        }

        // 尾牙季：農曆 12/1 至除夕前一天；除夕是隔天為農曆 1/1 的那天，不算
        if (month == 12)
        {
            var (nextMonth, nextDay, _) = LunarDate(d.AddDays(1));
            if (!(nextMonth == 1 && nextDay == 1)) set.Add("尾牙季");
        }
        return set;
    }

    /// <summary>農曆月日；.NET 的月份在閏月之後會多算一個月，要扣回來才是一般人說的「農曆幾月」。</summary>
    private static (int Month, int Day, bool IsLeap) LunarDate(DateTime d)
    {
        var year = Lunar.GetYear(d);
        var m = Lunar.GetMonth(d);
        var leap = Lunar.GetLeapMonth(year);
        var isLeap = leap > 0 && m == leap;
        if (leap > 0 && m >= leap) m--;
        return (m, Lunar.GetDayOfMonth(d), isLeap);
    }

    private static (IReadOnlyDictionary<DateTime, OfficialDay>, IReadOnlySet<int>) LoadEmbedded()
    {
        var days = new Dictionary<DateTime, OfficialDay>();
        var years = new HashSet<int>();
        var assembly = typeof(HolidayCalendar).Assembly;
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        foreach (var resource in assembly.GetManifestResourceNames())
        {
            var match = Regex.Match(resource, @"\.Holidays\.(\d{4})\.json$");
            if (!match.Success) continue;

            using var stream = assembly.GetManifestResourceStream(resource)!;
            var entries = JsonSerializer.Deserialize<List<Entry>>(stream, options) ?? [];
            years.Add(int.Parse(match.Groups[1].Value));
            foreach (var e in entries)
            {
                var date = DateTime.ParseExact(e.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                days[date] = new OfficialDay(date, e.Name, e.IsHoliday);
            }
        }
        return (days, years);
    }

    private sealed record Entry(string Date, string? Name, bool IsHoliday);
}
