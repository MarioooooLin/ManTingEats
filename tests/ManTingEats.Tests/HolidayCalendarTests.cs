using Xunit;
using ManTingEats.Services;

namespace ManTingEats.Tests;

public class HolidayCalendarTests
{
    private static DateTime D(string s) => DateTime.Parse(s);

    private static Dictionary<DateTime, OfficialDay> Official(params (string Date, string? Name, bool IsHoliday)[] days) =>
        days.ToDictionary(x => D(x.Date), x => new OfficialDay(D(x.Date), x.Name, x.IsHoliday));

    private static readonly IReadOnlyDictionary<DateTime, OfficialDay> None = new Dictionary<DateTime, OfficialDay>();

    [Theory]
    [InlineData("9999-12-31")]
    [InlineData("0001-01-01")]
    [InlineData("2101-01-28")]
    public void For_NearDateTimeOrLunarLimits_DoesNotThrow(string date)
    {
        // 農曆只支援有限年份，且 DateTime 邊界上 AddDays 會溢位；超出範圍只是不算農曆節日，不能丟例外
        var holidays = HolidayCalendar.For(D(date));
        Assert.DoesNotContain(holidays, h => h.Name == "尾牙季");
    }

    [Fact]
    public void For_NamedWeekdayHoliday_IsNationalHoliday()
    {
        var official = Official(("2026-01-01", "開國紀念日", true));
        Assert.Contains(new Holiday("開國紀念日", HolidayKind.NationalHoliday), HolidayCalendar.For(D("2026-01-01"), official));
    }

    [Fact]
    public void For_FourDayLongWeekend_EveryDayLabelled()
    {
        // 週四、週五放假＋週末 = 4 天
        var official = Official(("2026-04-02", "兒童節", true), ("2026-04-03", "補假", true));
        foreach (var d in new[] { "2026-04-02", "2026-04-03", "2026-04-04", "2026-04-05" })
            Assert.Contains(new Holiday("連假（4 天）", HolidayKind.LongWeekend), HolidayCalendar.For(D(d), official));
        Assert.DoesNotContain(HolidayCalendar.For(D("2026-04-06"), official), h => h.Kind == HolidayKind.LongWeekend);
    }

    [Fact]
    public void For_NormalWeekend_IsNotLongWeekend()
    {
        Assert.DoesNotContain(HolidayCalendar.For(D("2026-03-14"), None), h => h.Kind == HolidayKind.LongWeekend);
    }

    [Fact]
    public void For_MakeupSaturday_IsMakeupWorkday()
    {
        // 週六補班：算補班日，且不算放假，所以週日不會變成連假
        var official = Official(("2026-03-14", null, false));
        Assert.Contains(new Holiday("補班日", HolidayKind.MakeupWorkday), HolidayCalendar.For(D("2026-03-14"), official));
        Assert.DoesNotContain(HolidayCalendar.For(D("2026-03-14"), official), h => h.Kind == HolidayKind.LongWeekend);
    }

    [Fact]
    public void For_LongWeekendAcrossYearBoundary()
    {
        var official = Official(("2027-12-31", "補假", true));
        foreach (var d in new[] { "2027-12-31", "2028-01-01", "2028-01-02" })
            Assert.Contains(new Holiday("連假（3 天）", HolidayKind.LongWeekend), HolidayCalendar.For(D(d), official));
    }

    [Theory]
    [InlineData("2026-02-14", "西洋情人節")]
    [InlineData("2026-05-10", "母親節")]
    [InlineData("2027-05-09", "母親節")]
    [InlineData("2026-08-08", "父親節")]
    [InlineData("2026-10-31", "萬聖節")]
    [InlineData("2026-12-24", "平安夜")]
    [InlineData("2026-12-25", "聖誕節")]
    [InlineData("2026-12-31", "跨年夜")]
    public void For_FixedAndRuleFestivals(string date, string name)
    {
        Assert.Contains(new Holiday(name, HolidayKind.Festival), HolidayCalendar.For(D(date), None));
    }

    [Fact]
    public void For_MotherDay_OnlySecondSunday()
    {
        Assert.DoesNotContain(HolidayCalendar.For(D("2026-05-03"), None), h => h.Name == "母親節");
        Assert.DoesNotContain(HolidayCalendar.For(D("2026-05-17"), None), h => h.Name == "母親節");
    }

    [Fact]
    public void For_LunarFestivals_2026()
    {
        Assert.Contains(new Holiday("七夕", HolidayKind.Festival), HolidayCalendar.For(D("2026-08-19"), None));
        Assert.Contains(new Holiday("中元節", HolidayKind.Festival), HolidayCalendar.For(D("2026-08-27"), None));
    }

    [Fact]
    public void For_LeapMonthYear_OnlyNonLeapSeventhMonth()
    {
        // 2025 閏六月：農曆七月七日在 2025-08-29；閏六月 7 日（2025-08-01 前後）與其他日子都不是七夕
        var count = 0;
        for (var d = D("2025-01-01"); d.Year == 2025; d = d.AddDays(1))
            count += HolidayCalendar.For(d, None).Count(h => h.Name == "七夕");
        Assert.Equal(1, count);
        Assert.Contains(new Holiday("七夕", HolidayKind.Festival), HolidayCalendar.For(D("2025-08-29"), None));
    }

    [Fact]
    public void For_WeiyaSeason_StartsLunarTwelfthFirstEndsBeforeEve()
    {
        // 2027 春節 2027-02-06，除夕 02-05；農曆 12/1 為 2027-01-08
        Assert.Contains(HolidayCalendar.For(D("2027-01-08"), None), h => h.Name == "尾牙季");
        Assert.DoesNotContain(HolidayCalendar.For(D("2027-01-07"), None), h => h.Name == "尾牙季");
        Assert.Contains(HolidayCalendar.For(D("2027-02-04"), None), h => h.Name == "尾牙季");
        Assert.DoesNotContain(HolidayCalendar.For(D("2027-02-05"), None), h => h.Name == "尾牙季");
    }

    [Fact]
    public void For_MultipleOnSameDay_OrderedByKind()
    {
        // 2026-12-25 週五放假（行憲紀念日）＋週末 = 連假，同日又是聖誕節
        var official = Official(("2026-12-25", "行憲紀念日", true));
        var kinds = HolidayCalendar.For(D("2026-12-25"), official).Select(h => h.Kind).ToList();
        Assert.Equal([HolidayKind.NationalHoliday, HolidayKind.LongWeekend, HolidayKind.Festival], kinds);
    }

    [Fact]
    public void EmbeddedData_KnownHolidays()
    {
        Assert.Contains(HolidayCalendar.For(D("2026-01-01")), h => h.Kind == HolidayKind.NationalHoliday);
        Assert.Contains(HolidayCalendar.For(D("2027-01-01")), h => h.Kind == HolidayKind.NationalHoliday);
        Assert.Contains(HolidayCalendar.For(D("2026-10-10")), h => h.Kind == HolidayKind.NationalHoliday && h.Name.Contains("國慶"));
    }

    [Fact]
    public void HasOfficialData_TrueFor2026And2027_FalseFor2030()
    {
        Assert.True(HolidayCalendar.HasOfficialData(2026));
        Assert.True(HolidayCalendar.HasOfficialData(2027));
        Assert.False(HolidayCalendar.HasOfficialData(2030));
    }
}
