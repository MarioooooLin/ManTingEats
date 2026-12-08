using System.Security.Claims;
using ManTingEats.Controllers;
using ManTingEats.Models;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static ManTingEats.Tests.OrderControllerTestHost;

namespace ManTingEats.Tests;

public sealed class HomeControllerTests : IDisposable
{
    private readonly OrderControllerTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private HomeController CreateController(string? role)
    {
        var identity = role is null
            ? new ClaimsIdentity()
            : new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, EmployeeId.ToString()), new Claim(ClaimTypes.Role, role)], "Test");
        return new HomeController(NullLogger<HomeController>.Instance, _host.CreateDbContext())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } }
        };
    }

    [Fact]
    public void Index_RequiresLogin()
    {
        // 未登入由 [Authorize] 轉登入頁（與其他 Controller 一致）；隱私權政策、錯誤頁仍可匿名開啟
        var method = typeof(HomeController).GetMethod(nameof(HomeController.Index))!;
        Assert.NotNull(method.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), false).SingleOrDefault());
        Assert.Null(typeof(HomeController).GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), false).SingleOrDefault());
    }

    [Fact]
    public async Task Index_Staff_RedirectsToOrders()
    {
        // 首頁改為店長的今日概況（v35），員工的工作都在訂單頁
        var redirect = Assert.IsType<RedirectToActionResult>(await CreateController(nameof(EmployeeRole.Staff)).Index());
        Assert.Equal(("Index", "Order"), (redirect.ActionName, redirect.ControllerName));
    }

    [Fact]
    public async Task Index_Manager_ShowsTodayOverview()
    {
        _host.SeedOrder(OrderStatus.Completed, Item(quantity: 2));   // 今天結帳 $200
        _host.SeedOrder(OrderStatus.Open, Item(isPrinted: true));    // 未結帳 $100，已出單
        _host.SeedOrder(OrderStatus.Open, Item());                   // 未結帳 $100，待出單
        using (var db = _host.CreateDbContext())
        {
            foreach (var order in db.Orders.Where(o => o.Status == OrderStatus.Completed))
            {
                order.CompletedAt = DateTime.UtcNow;
            }
            db.Expenses.Add(new Expense { Date = TaipeiTime.BusinessToday, Category = ExpenseCategory.Other, Amount = 80m });
            db.SaveChanges();
        }

        var model = Assert.IsType<TodayOverviewViewModel>(Assert.IsType<ViewResult>(await CreateController(AppRoles.Manager).Index()).Model);

        Assert.Equal((200m, 1), (model.Revenue, model.CompletedOrderCount));
        Assert.Equal((2, 200m, 1), (model.OpenOrderCount, model.OpenOrderAmount, model.PendingPrintOrderCount));
        Assert.Equal(80m, model.ExpenseTotal);
        Assert.False(model.PreviousDayClosed);
    }

    [Fact]
    public async Task Index_Manager_ListsReservationsOfBusinessDay()
    {
        // 營業日 06:00 切換：今天 18:00、隔天 01:00 算今天；今天 05:00 屬前一營業日、隔天 07:00 屬明天（訂位存當地時間）
        var today = TaipeiTime.BusinessToday;
        using (var db = _host.CreateDbContext())
        {
            Reservation At(DateTime time, int size) => new() { CustomerName = "王", PhoneNumber = "0900000000", PartySize = size, ReservedAt = time };
            db.Reservations.AddRange(
                At(today.AddHours(25), 2), At(today.AddHours(18), 4),
                At(today.AddHours(5), 9), At(today.AddHours(31), 9));
            db.SaveChanges();
        }

        var model = Assert.IsType<TodayOverviewViewModel>(Assert.IsType<ViewResult>(await CreateController(AppRoles.Manager).Index()).Model);

        Assert.Equal([4, 2], model.TodayReservations.Select(r => r.PartySize));
        Assert.Equal(6, model.TodayReservationPartySize);
    }

    // ---- v45：首頁提醒 ----

    private static readonly DateTime FixedToday = new(2027, 2, 13);   // 明天 2/14 西洋情人節

    private void SeedClosing(DateTime date, decimal revenue, decimal delivery = 0m)
    {
        using var db = _host.CreateDbContext();
        db.DailyClosings.Add(new DailyClosing { BusinessDate = date, Revenue = revenue, UberEatsSales = delivery, ClosedByEmployeeId = EmployeeId });
        db.SaveChanges();
    }

    private void SeedDayTag(DateTime date, int tagId)
    {
        using var db = _host.CreateDbContext();
        db.DayInfos.Add(new DayInfo { BusinessDate = date, EventTags = [new DayInfoEventTag { EventTagId = tagId }] });
        db.SaveChanges();
    }

    [Fact]
    public async Task Reminders_TodayTagWithLastReference()
    {
        var today = new DateTime(2027, 3, 10);
        SeedDayTag(today, 1);
        SeedDayTag(today.AddDays(-30), 1);
        SeedClosing(today.AddDays(-30), 9000m, 800m);   // 含外送 → 9,800

        using var db = _host.CreateDbContext();
        var reminders = await DayReminders.BuildAsync(db, today);

        var item = Assert.Single(Assert.Single(reminders).Items);
        Assert.Equal("今天", reminders[0].Label);
        Assert.Equal("🎪附近活動或廟會", item.Name);
        Assert.Equal($"上次 {today.AddDays(-30):MM/dd} 營收 $9,800", item.Reference);
    }

    [Fact]
    public async Task Reminders_TagWithoutEarlierClosing_ReferenceIsNull()
    {
        var today = new DateTime(2027, 3, 10);
        SeedDayTag(today, 1);
        SeedDayTag(today.AddDays(-30), 1);   // 有標籤但沒日結

        using var db = _host.CreateDbContext();
        var reminders = await DayReminders.BuildAsync(db, today);

        Assert.Null(Assert.Single(Assert.Single(reminders).Items).Reference);
    }

    [Fact]
    public async Task Reminders_UsesLatestClosingWhenReclosed()
    {
        var today = new DateTime(2027, 3, 10);
        SeedDayTag(today, 1);
        SeedDayTag(today.AddDays(-30), 1);
        SeedClosing(today.AddDays(-30), 5000m);
        SeedClosing(today.AddDays(-30), 12300m);   // Id 較大 = 最後一次日結

        using var db = _host.CreateDbContext();
        var reminders = await DayReminders.BuildAsync(db, today);

        Assert.EndsWith("營收 $12,300", reminders[0].Items[0].Reference);
    }

    [Fact]
    public async Task Reminders_FestivalLastYearReference()
    {
        SeedClosing(new DateTime(2026, 2, 14), 7700m);

        using var db = _host.CreateDbContext();
        var reminders = await DayReminders.BuildAsync(db, FixedToday);

        var tomorrow = reminders.Single(r => r.Label == "明天");
        var valentine = tomorrow.Items.Single(i => i.Name == "西洋情人節");
        Assert.Equal("去年 $7,700", valentine.Reference);
    }

    // 在 2027 年找一個日期 d，與 [d-400, d-300] 內某日 e 有同名節日（Name 相同）；e 就是「去年同名」的日子
    private static (DateTime Date, DateTime LastYear, string Name) FindSameNamePair(Func<Holiday, bool> pick)
    {
        for (var d = new DateTime(2027, 1, 1); d.Year == 2027; d = d.AddDays(1))
        {
            foreach (var h in HolidayCalendar.For(d).Where(pick))
            {
                for (var e = d.AddDays(-400); e <= d.AddDays(-300); e = e.AddDays(1))
                {
                    if (HolidayCalendar.For(e).Any(x => x.Name == h.Name))
                        return (d, e, h.Name);
                }
            }
        }
        throw new InvalidOperationException("找不到同名節日的配對");
    }

    [Fact]
    public async Task Reminders_NoReferenceForLongWeekendAndWeiya()
    {
        // 去年確實有同名日子且有日結：連假、尾牙季仍不顯示參考；對照組西洋情人節同樣資料下一定有參考，
        // 確保測試不是因為「找不到同名日」而空轉
        var weiya = FindSameNamePair(h => h.Name == "尾牙季");
        var longWeekend = FindSameNamePair(h => h.Kind == HolidayKind.LongWeekend);
        foreach (var lastYear in new[] { weiya.LastYear, longWeekend.LastYear })
            SeedClosing(lastYear, 5000m);
        SeedClosing(new DateTime(2026, 2, 14), 7700m);

        using var db = _host.CreateDbContext();
        foreach (var (date, name) in new[] { (weiya.Date, weiya.Name), (longWeekend.Date, longWeekend.Name) })
        {
            var items = (await DayReminders.BuildAsync(db, date)).Single(r => r.Label == "今天").Items;
            Assert.Null(Assert.Single(items, i => i.Name == name).Reference);
        }

        var control = (await DayReminders.BuildAsync(db, FixedToday)).Single(r => r.Label == "明天").Items;
        Assert.NotNull(Assert.Single(control, i => i.Name == "西洋情人節").Reference);
    }

    [Fact]
    public async Task Reminders_NoReferenceForBuJia()
    {
        // 「補假」是各節日補休共用的名稱，去年任一同名日有日結也不該拿來當參考
        var buJia = FindSameNamePair(h => h.Name == "補假");
        SeedClosing(buJia.LastYear, 5000m);

        using var db = _host.CreateDbContext();
        var items = (await DayReminders.BuildAsync(db, buJia.Date)).Single(r => r.Label == "今天").Items;
        Assert.Null(Assert.Single(items, i => i.Name == "補假").Reference);
    }

    [Fact]
    public async Task Reminders_NothingToShow_EmptyList()
    {
        using var db = _host.CreateDbContext();
        var reminders = await DayReminders.BuildAsync(db, new DateTime(2027, 3, 10));   // 平日、無節日、無活動

        Assert.Empty(reminders);
    }

    [Theory]
    [InlineData("2030-03-01", "尚無 2030 年政府日曆，放假日不會自動標示")]
    [InlineData("2027-12-05", "尚無 2028 年政府日曆，請在年底前更新")]
    [InlineData("2026-12-05", null)]
    public void CalendarWarning_Cases(string date, string? expected)
    {
        Assert.Equal(expected, DayReminders.CalendarWarning(DateTime.Parse(date, System.Globalization.CultureInfo.InvariantCulture)));
    }
}
