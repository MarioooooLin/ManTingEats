using System.Globalization;
using ManTingEats.Data;
using Microsoft.EntityFrameworkCore;

namespace ManTingEats.Services;

/// <summary>提醒項目；Reference 為「上次參考」文字（去年／上次營收），找不到時為 null。</summary>
public sealed record ReminderItem(string Name, string? Reference);

/// <summary>某一天（今天或明天）的提醒，Label 為「今天」或「明天」。</summary>
public sealed record DayReminder(DateTime Date, string Label, IReadOnlyList<ReminderItem> Items);

/// <summary>
/// 首頁提醒（v45）：今天與明天的節日、已登記活動，並附上次同類日子的營收供備料參考。
/// </summary>
public static class DayReminders
{
    // 去年同節日的搜尋範圍：農曆節日每年日期會漂移，所以抓 300～400 天前的區間，同時避免掃整張日結表
    private const int FestivalLookbackMin = 300;
    private const int FestivalLookbackMax = 400;

    public static async Task<IReadOnlyList<DayReminder>> BuildAsync(AppDbContext db, DateTime today)
    {
        today = today.Date;
        var result = new List<DayReminder>();
        foreach (var (date, label) in new[] { (today, "今天"), (today.AddDays(1), "明天") })
        {
            var items = new List<ReminderItem>();
            foreach (var holiday in HolidayCalendar.For(date))
            {
                items.Add(new ReminderItem(holiday.Name, await HolidayReferenceAsync(db, date, holiday)));
            }

            var tags = await db.DayInfoEventTags
                .Where(t => t.DayInfo!.BusinessDate == date)
                .OrderBy(t => t.EventTag!.SortOrder).ThenBy(t => t.EventTagId)
                .Select(t => new { t.EventTagId, t.EventTag!.Name })
                .ToListAsync();
            foreach (var tag in tags)
            {
                items.Add(new ReminderItem(tag.Name, await TagReferenceAsync(db, date, tag.EventTagId)));
            }

            if (items.Count > 0)
                result.Add(new DayReminder(date, label, items));
        }
        return result;
    }

    /// <summary>
    /// 政府日曆資料檔的年度提醒；沒資料時放假日不會自動標示，需要有人更新資料檔。
    /// </summary>
    public static string? CalendarWarning(DateTime today)
    {
        if (!HolidayCalendar.HasOfficialData(today.Year))
            return $"尚無 {today.Year} 年政府日曆，放假日不會自動標示";
        if (today.Month == 12 && !HolidayCalendar.HasOfficialData(today.Year + 1))
            return $"尚無 {today.Year + 1} 年政府日曆，請在年底前更新";
        return null;
    }

    private static async Task<string?> HolidayReferenceAsync(AppDbContext db, DateTime date, Holiday holiday)
    {
        // 連假、補班日沒有可比性；尾牙季是一段期間而非單日，單日營收參考意義不大；
        // 「補假」是各種節日的補休共用名稱，比對同名日期會拿到毫不相干的一天
        if (holiday.Kind is HolidayKind.LongWeekend or HolidayKind.MakeupWorkday) return null;
        if (holiday.Name == "補假") return null;
        if (holiday.Kind == HolidayKind.Festival && holiday.Name == "尾牙季") return null;

        var from = date.AddDays(-FestivalLookbackMax);
        var to = date.AddDays(-FestivalLookbackMin);
        var closings = await db.DailyClosings
            .Where(c => c.BusinessDate >= from && c.BusinessDate <= to)
            .ToListAsync();   // TotalSales 是計算屬性，且 SQLite 不能彙總 decimal，取回後在記憶體處理

        var match = closings
            .GroupBy(c => c.BusinessDate.Date)
            .OrderByDescending(g => g.Key)
            .Where(g => HolidayCalendar.For(g.Key).Any(h => h.Name == holiday.Name))
            .FirstOrDefault();
        if (match is null) return null;

        // 同日重新日結時以最後一次（Id 最大）為準
        return $"去年 {Money(match.OrderByDescending(c => c.Id).First().TotalSales)}";
    }

    private static async Task<string?> TagReferenceAsync(AppDbContext db, DateTime date, int tagId)
    {
        var lastDate = await db.DayInfos
            .Where(d => d.BusinessDate < date
                && d.EventTags.Any(t => t.EventTagId == tagId)
                && db.DailyClosings.Any(c => c.BusinessDate == d.BusinessDate))
            .OrderByDescending(d => d.BusinessDate)
            .Select(d => (DateTime?)d.BusinessDate)
            .FirstOrDefaultAsync();
        if (lastDate is null) return null;

        var closings = await db.DailyClosings.Where(c => c.BusinessDate == lastDate.Value).ToListAsync();
        var latest = closings.OrderByDescending(c => c.Id).First();
        return $"上次 {lastDate.Value:MM/dd} 營收 {Money(latest.TotalSales)}";
    }

    // 固定用 Invariant 才能保證千分位是逗號，不受伺服器語系影響
    private static string Money(decimal amount) => "$" + amount.ToString("N0", CultureInfo.InvariantCulture);
}
