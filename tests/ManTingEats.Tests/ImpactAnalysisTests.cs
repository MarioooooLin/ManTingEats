using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Xunit;

namespace ManTingEats.Tests;

public sealed class ImpactAnalysisTests
{
    private static readonly IReadOnlyList<string> NoTags = [];
    private static readonly Holiday National1 = new("春節", HolidayKind.NationalHoliday);
    private static readonly Holiday National2 = new("除夕", HolidayKind.NationalHoliday);

    private static DayFacts Day(int d, decimal revenue, Weather? weather = null, Feel? feel = null,
        IReadOnlyList<Holiday>? holidays = null, IReadOnlyList<string>? tags = null)
        => new(new DateTime(2026, 1, d), revenue, weather, feel, holidays ?? [], tags ?? []);

    [Fact]
    public void Compute_AveragesAndDiffPercent()
    {
        var days = new[]
        {
            Day(1, 100, Weather.Sunny), Day(2, 100, Weather.Sunny), Day(3, 100, Weather.Sunny),
            Day(4, 50, Weather.Rain)
        };

        var rows = ImpactAnalysis.Compute(days, NoTags);

        Assert.Equal(87.5m, ImpactAnalysis.OverallAverage(days));
        var sunny = Assert.Single(rows, r => r.Condition == DayLabels.Text(Weather.Sunny));
        Assert.Equal((3, 100m, 14, false), (sunny.Days, sunny.Average, sunny.DiffPercent, sunny.SmallSample));
        var rain = Assert.Single(rows, r => r.Condition == DayLabels.Text(Weather.Rain));
        Assert.Equal((1, 50m, -43, true), (rain.Days, rain.Average, rain.DiffPercent, rain.SmallSample));
    }

    [Fact]
    public void Compute_DiffRoundsAwayFromZero()
    {
        // 整體平均 100、某條件平均 102.5 → +2.5% 應進位為 +3%；−2.5% 應為 −3%
        var up = new[] { Day(1, 105, Weather.Sunny), Day(2, 100, Weather.Sunny), Day(3, 95, Weather.Cloudy) };
        // 晴平均 102.5；整體 100
        Assert.Equal(3, ImpactAnalysis.Compute(up, NoTags).Single(r => r.Condition == DayLabels.Text(Weather.Sunny)).DiffPercent);
        var down = new[] { Day(1, 95, Weather.Sunny), Day(2, 100, Weather.Sunny), Day(3, 105, Weather.Cloudy) };
        // 晴平均 97.5；整體 100
        Assert.Equal(-3, ImpactAnalysis.Compute(down, NoTags).Single(r => r.Condition == DayLabels.Text(Weather.Sunny)).DiffPercent);
    }

    [Fact]
    public void Compute_DayWithoutWeather_OnlyInOverallAndOtherConditions()
    {
        var days = new[]
        {
            Day(1, 100, Weather.Sunny),
            Day(2, 300, tags: ["市集"])    // 沒填天氣
        };

        var rows = ImpactAnalysis.Compute(days, ["市集"]);

        Assert.Equal(200m, ImpactAnalysis.OverallAverage(days));
        var sunny = Assert.Single(rows, r => r.Condition == DayLabels.Text(Weather.Sunny));
        Assert.Equal(1, sunny.Days);                       // 沒填天氣的日子不進天氣比較
        Assert.Equal(2, rows.Count);                       // 晴 + 市集，沒有別的天氣列
        var tag = Assert.Single(rows, r => r.Condition == "市集");
        Assert.Equal((1, 300m, 50), (tag.Days, tag.Average, tag.DiffPercent));
    }

    [Fact]
    public void Compute_NationalHolidaysMergedOneRowCountedOncePerDay()
    {
        var days = new[]
        {
            Day(1, 200, holidays: [National1, National2]),   // 同一天兩個國定假日名稱
            Day(2, 100, holidays: [National1]),
            Day(3, 300)
        };

        var rows = ImpactAnalysis.Compute(days, NoTags);

        var national = Assert.Single(rows, r => r.Condition == "國定假日");
        Assert.Equal((2, 150m), (national.Days, national.Average));
        Assert.DoesNotContain(rows, r => r.Condition == "春節");
    }

    [Fact]
    public void Compute_OrderFollowsSpec()
    {
        var days = new[]
        {
            Day(1, 100, Weather.Typhoon, Feel.Hot, [
                new Holiday("聖誕節", HolidayKind.Festival), new Holiday("補班日", HolidayKind.MakeupWorkday),
                new Holiday("連假", HolidayKind.LongWeekend), new Holiday("春節", HolidayKind.NationalHoliday),
                new Holiday("母親節", HolidayKind.Festival)],
                ["B活動", "A活動"]),
            Day(2, 100, Weather.Sunny, Feel.Cold)
        };

        var rows = ImpactAnalysis.Compute(days, ["A活動", "B活動"]);

        Assert.Equal(
            [DayLabels.Text(Weather.Sunny), DayLabels.Text(Weather.Typhoon),
             DayLabels.Text(Feel.Cold), DayLabels.Text(Feel.Hot),
             "國定假日", "連假", "補班日", "母親節", "聖誕節", "A活動", "B活動"],
            rows.Select(r => r.Condition).ToArray());
    }

    [Fact]
    public void Compute_Empty_ReturnsEmptyAndOverallNull()
    {
        Assert.Empty(ImpactAnalysis.Compute([], NoTags));
        Assert.Null(ImpactAnalysis.OverallAverage([]));
    }

    [Fact]
    public void Compute_OverallZero_DiffIsNull()
    {
        var rows = ImpactAnalysis.Compute([Day(1, 0, Weather.Sunny)], NoTags);
        Assert.Null(Assert.Single(rows).DiffPercent);
    }
}
