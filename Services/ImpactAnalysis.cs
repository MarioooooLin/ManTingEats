using ManTingEats.Models.Enums;

namespace ManTingEats.Services;

/// <summary>某個有日結的營業日的比較資料；Revenue 為該日最後一次日結的總營業額（含外送）。</summary>
public sealed record DayFacts(DateTime Date, decimal Revenue, Weather? Weather, Feel? Feel,
    IReadOnlyList<Holiday> Holidays, IReadOnlyList<string> TagNames);

/// <summary>一個條件的統計；DiffPercent 為和整體平均的差距（整體平均為 0 時是 null）。</summary>
public sealed record ImpactRow(string Condition, int Days, decimal Average, int? DiffPercent, bool SmallSample);

/// <summary>
/// 營收報表的「天氣、節日與活動」比較（v45）：每個條件的平均營收，與區間內所有日結日的平均相比。
/// 一天可同時符合多個條件，所以各列的天數加總會大於總天數，這是預期的。
/// </summary>
public static class ImpactAnalysis
{
    private const int SmallSampleDays = 3;

    public static decimal? OverallAverage(IReadOnlyList<DayFacts> days)
        => days.Count == 0 ? null : days.Average(d => d.Revenue);

    public static IReadOnlyList<ImpactRow> Compute(IReadOnlyList<DayFacts> days, IReadOnlyList<string> tagOrder)
    {
        if (days.Count == 0) return [];
        var overall = OverallAverage(days)!.Value;

        // 條件依序：天氣、體感、國定假日、連假、補班日、不放假節日、活動標籤。
        // 每個條件用 predicate 判斷「這天算不算」，天然保證同一天同一條件只算一次。
        var conditions = new List<(string Name, Func<DayFacts, bool> Matches)>();
        foreach (var w in Enum.GetValues<Weather>())
            conditions.Add((DayLabels.Text(w), d => d.Weather == w));
        foreach (var f in Enum.GetValues<Feel>())
            conditions.Add((DayLabels.Text(f), d => d.Feel == f));
        conditions.Add(("國定假日", d => d.Holidays.Any(h => h.Kind == HolidayKind.NationalHoliday)));
        conditions.Add(("連假", d => d.Holidays.Any(h => h.Kind == HolidayKind.LongWeekend)));
        conditions.Add(("補班日", d => d.Holidays.Any(h => h.Kind == HolidayKind.MakeupWorkday)));

        var festivalNames = days.SelectMany(d => d.Holidays).Where(h => h.Kind == HolidayKind.Festival)
            .Select(h => h.Name).Distinct()
            .OrderBy(n => { var i = HolidayCalendar.FestivalOrder.ToList().IndexOf(n); return i < 0 ? int.MaxValue : i; })
            .ThenBy(n => n, StringComparer.Ordinal);
        foreach (var name in festivalNames)
            conditions.Add((name, d => d.Holidays.Any(h => h.Kind == HolidayKind.Festival && h.Name == name)));

        foreach (var tag in tagOrder.Distinct())
            conditions.Add((tag, d => d.TagNames.Contains(tag)));

        var rows = new List<ImpactRow>();
        foreach (var (name, matches) in conditions)
        {
            var matched = days.Where(matches).ToList();
            if (matched.Count == 0) continue;
            var average = matched.Average(d => d.Revenue);
            int? diff = overall == 0
                ? null
                : (int)Math.Round((average - overall) / overall * 100, MidpointRounding.AwayFromZero);
            rows.Add(new ImpactRow(name, matched.Count, average, diff, matched.Count < SmallSampleDays));
        }
        return rows;
    }
}
