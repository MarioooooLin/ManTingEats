using System.Reflection;
using System.Security.Claims;
using ManTingEats.Controllers;
using ManTingEats.Models;
using ManTingEats.Models.Commands;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;
using static ManTingEats.Tests.OrderControllerTestHost;

namespace ManTingEats.Tests;

public sealed class DailyClosingControllerTests : IDisposable
{
    // 沿用 OrderController 的測試環境，取其中已建立的員工與菜單
    private readonly OrderControllerTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private static DateTime Today => TaipeiTime.BusinessToday;
    private static DateTime TodayStartUtc => TaipeiTime.BusinessDayStartUtc(Today);

    private DailyClosingController CreateController(decimal? configuredOpeningCash = null)
    {
        var settings = new Dictionary<string, string?>();
        if (configuredOpeningCash.HasValue)
        {
            settings["DailyClosing:DefaultOpeningCash"] = configuredOpeningCash.Value.ToString();
        }

        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, EmployeeId.ToString())], "Test"))
        };
        return new DailyClosingController(
            _host.CreateDbContext(),
            new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
            TempData = new TempDataDictionary(httpContext, new NullTempDataProvider())
        };
    }

    /// <summary>建立一張已結帳訂單：原價 = 份數 x $100，結帳時間由測試指定。</summary>
    private void SeedCompleted(DateTime completedAtUtc, int quantity, decimal discount = 0m)
    {
        var id = _host.SeedOrder(OrderStatus.Completed, Item(quantity));
        using var db = _host.CreateDbContext();
        var order = db.Orders.Single(o => o.Id == id);
        order.CreatedAt = completedAtUtc.AddMinutes(-30);
        order.CompletedAt = completedAtUtc;
        order.DiscountAmount = discount;
        db.SaveChanges();
    }

    private void SeedOrderCreatedAt(OrderStatus status, DateTime createdAtUtc)
    {
        var id = _host.SeedOrder(status);
        using var db = _host.CreateDbContext();
        db.Orders.Single(o => o.Id == id).CreatedAt = createdAtUtc;
        db.SaveChanges();
    }

    private void SeedExpense(DateTime date, decimal amount)
    {
        using var db = _host.CreateDbContext();
        db.Expenses.Add(new Expense { Date = date, Category = ExpenseCategory.Ingredients, Amount = amount });
        db.SaveChanges();
    }

    private async Task<DailyClosingViewModel> IndexAsync(DateTime? date = null, decimal? configuredOpeningCash = null) =>
        Assert.IsType<DailyClosingViewModel>(Assert.IsType<ViewResult>(
            await CreateController(configuredOpeningCash).Index(date)).Model);

    private static CloseDayCommand Command(decimal counted, decimal opening = 15000m, string? note = null, DateTime? date = null) =>
        new(date ?? Today, opening, counted, note, Weather: Weather.Sunny);

    private List<DailyClosing> LoadClosings()
    {
        using var db = _host.CreateDbContext();
        return db.DailyClosings.OrderBy(c => c.Id).ToList();
    }

    // ── 彙總與公式 ──────────────────────────────────────────────

    [Fact]
    public async Task Index_SummaryUsesBusinessDayRevenueAndExpense()
    {
        SeedCompleted(TodayStartUtc.AddHours(12), quantity: 3);                  // 18:00 結帳 $300
        SeedCompleted(TodayStartUtc.AddHours(20), quantity: 2, discount: 50m);   // 隔天 02:00 仍屬今天：$200 折 $50
        SeedCompleted(TodayStartUtc.AddHours(-1), quantity: 5);                  // 前一營業日：不算
        SeedOrderCreatedAt(OrderStatus.Voided, TodayStartUtc.AddHours(13));
        SeedExpense(Today, 120m);
        SeedExpense(Today.AddDays(-1), 999m);                                     // 前一營業日：不算

        var model = await IndexAsync();

        Assert.Equal(new DailyClosingSummary(450m, 120m, 50m, 2, 1), model.Summary);
        Assert.Equal(15000m, model.Form.OpeningCash);
        Assert.False(model.IsReclose);
    }

    [Fact]
    public async Task Index_DefaultOpeningCashComesFromSettings()
    {
        var model = await IndexAsync(configuredOpeningCash: 20000m);

        Assert.Equal(20000m, model.Form.OpeningCash);
    }

    [Fact]
    public async Task Close_SavesSnapshotWithExpectedCashAndDifference()
    {
        SeedCompleted(TodayStartUtc.AddHours(12), quantity: 3);   // 營收 $300
        SeedExpense(Today, 120m);

        var result = await CreateController().Close(Command(counted: 15150m));

        Assert.IsType<RedirectToActionResult>(result);
        var closing = Assert.Single(LoadClosings());
        Assert.Equal(Today, closing.BusinessDate);
        Assert.Equal(300m, closing.Revenue);
        Assert.Equal(120m, closing.ExpenseTotal);
        Assert.Equal(15180m, closing.ExpectedCash);    // 15000 + 300 − 120
        Assert.Equal(-30m, closing.Difference);        // 少 $30
        Assert.Equal(EmployeeId, closing.ClosedByEmployeeId);
    }

    [Theory]
    [InlineData(10, "多 $10")]
    [InlineData(-25, "少 $25")]
    [InlineData(0, "現金相符")]
    public void DifferenceText_DescribesOverOrShort(decimal difference, string expected)
    {
        Assert.Equal(expected, DailyClosingController.DifferenceText(difference));
    }

    // ── 擋下的情況 ──────────────────────────────────────────────

    [Fact]
    public async Task Close_WithOpenOrders_IsRejected()
    {
        SeedOrderCreatedAt(OrderStatus.Open, TodayStartUtc.AddHours(-30));   // 前幾天遺留的未結帳單也要先處理
        var controller = CreateController();

        var result = await controller.Close(Command(counted: 15000m));

        var model = Assert.IsType<DailyClosingViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Single(model.OpenOrders);
        Assert.False(controller.ModelState.IsValid);
        Assert.Empty(LoadClosings());
    }

    [Fact]
    public async Task Close_FutureBusinessDate_IsRejected()
    {
        var result = await CreateController().Close(Command(counted: 15000m, date: Today.AddDays(1)));

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Empty(LoadClosings());
    }

    [Fact]
    public async Task Close_Reclose_RequiresNoteAndKeepsHistory()
    {
        await CreateController().Close(Command(counted: 15000m));
        SeedExpense(Today, 200m);   // 日結後補登支出

        var withoutNote = CreateController();
        Assert.IsType<ViewResult>(await withoutNote.Close(Command(counted: 14800m)));
        Assert.False(withoutNote.ModelState.IsValid);

        Assert.IsType<RedirectToActionResult>(await CreateController().Close(Command(counted: 14800m, note: "補登食材支出")));

        var closings = LoadClosings();
        Assert.Equal(2, closings.Count);
        Assert.Equal(0m, closings[0].ExpenseTotal);     // 第一次的快照不受之後補登影響
        Assert.Equal(200m, closings[1].ExpenseTotal);
        Assert.Equal(0m, closings[1].Difference);
        Assert.Equal("補登食材支出", closings[1].Note);
    }

    // ── 外送平台（v18） ─────────────────────────────────────────

    [Fact]
    public async Task Close_SavesDeliveryTotals_WithoutAffectingExpectedCash()
    {
        SeedCompleted(TodayStartUtc.AddHours(12), quantity: 3);   // 店內營收 $300
        var command = Command(counted: 15300m) with
        {
            UberEatsOrderCount = 4, UberEatsSales = 1200m, UberEatsPayout = 850m,
            FoodpandaOrderCount = 2, FoodpandaSales = 500m, FoodpandaPayout = 380m
        };

        Assert.IsType<RedirectToActionResult>(await CreateController().Close(command));

        var closing = Assert.Single(LoadClosings());
        Assert.Equal((4, 1200m, 850m), (closing.UberEatsOrderCount, closing.UberEatsSales, closing.UberEatsPayout));
        Assert.Equal((2, 500m, 380m), (closing.FoodpandaOrderCount, closing.FoodpandaSales, closing.FoodpandaPayout));
        Assert.Equal(1700m, closing.DeliverySales);
        Assert.Equal(1230m, closing.DeliveryPayout);
        Assert.Equal(2000m, closing.TotalSales);       // 店內 300 + 外送 1700
        Assert.Equal(15300m, closing.ExpectedCash);    // 外送款不進收銀機
        Assert.Equal(0m, closing.Difference);
    }

    [Fact]
    public async Task Close_BlankDelivery_SavedAsZero()
    {
        await CreateController().Close(Command(counted: 15000m));

        var closing = Assert.Single(LoadClosings());
        Assert.Equal(0, closing.UberEatsOrderCount + closing.FoodpandaOrderCount);
        Assert.Equal(0m, closing.DeliverySales);
        Assert.Equal(0m, closing.DeliveryPayout);
    }

    [Fact]
    public async Task Close_PartialDeliveryPlatform_IsRejected()
    {
        var controller = CreateController();
        var command = Command(counted: 15000m) with { UberEatsSales = 1200m };   // 只填營業額

        var result = await controller.Close(command);

        Assert.IsType<ViewResult>(result);
        Assert.True(controller.ModelState.ContainsKey("Form.UberEatsOrderCount"));
        Assert.True(controller.ModelState.ContainsKey("Form.UberEatsPayout"));
        Assert.False(controller.ModelState.ContainsKey("Form.UberEatsSales"));
        Assert.False(controller.ModelState.ContainsKey("Form.FoodpandaSales"));   // 整個平台留空不擋
        Assert.Empty(LoadClosings());
    }

    [Fact]
    public async Task Close_DeliveryPlatformAllZero_IsAccepted()
    {
        var command = Command(counted: 15000m) with { FoodpandaOrderCount = 0, FoodpandaSales = 0m, FoodpandaPayout = 0m };

        Assert.IsType<RedirectToActionResult>(await CreateController().Close(command));
        Assert.Single(LoadClosings());
    }

    [Fact]
    public async Task Index_Reclose_PrefillsDeliveryFromLatestClosing()
    {
        await CreateController().Close(Command(counted: 15000m) with
        {
            UberEatsOrderCount = 3, UberEatsSales = 900m, UberEatsPayout = 650m,
            FoodpandaOrderCount = 1, FoodpandaSales = 250m, FoodpandaPayout = 200m
        });

        var model = await IndexAsync();

        Assert.True(model.IsReclose);
        Assert.Equal(3, model.Form.UberEatsOrderCount);
        Assert.Equal(900m, model.Form.UberEatsSales);
        Assert.Equal(200m, model.Form.FoodpandaPayout);
    }

    // ── 外送品項份數（v35） ─────────────────────────────────────

    [Fact]
    public async Task Close_DeliveryItems_SavesOnlyFilledRowsOfExistingItems()
    {
        var result = await CreateController().Close(Command(counted: 15000m) with
        {
            DeliveryItems =
            [
                new DeliveryItemQuantity(SimpleItemId, 3, null),
                new DeliveryItemQuantity(CustomItemId, null, null),   // 沒填：不存
                new DeliveryItemQuantity(InactiveItemId, 0, 2),       // 下架品項有份數仍要存
                new DeliveryItemQuantity(9999, 5, 5)                  // 不存在的品項：略過
            ]
        });

        Assert.IsType<RedirectToActionResult>(result);
        using var db = _host.CreateDbContext();
        var items = db.DailyClosingDeliveryItems.OrderBy(i => i.MenuItemId).ToList();
        Assert.Equal([(SimpleItemId, 3, 0), (InactiveItemId, 0, 2)], items.Select(i => (i.MenuItemId, i.UberEatsQuantity, i.FoodpandaQuantity)));
    }

    [Fact]
    public async Task Index_Reclose_PrefillsDeliveryItemsAndListsFilledInactiveItem()
    {
        await CreateController().Close(Command(counted: 15000m) with
        {
            DeliveryItems = [new DeliveryItemQuantity(InactiveItemId, 4, 1)]
        });

        var model = await IndexAsync();

        var prefilled = Assert.Single(model.Form.DeliveryItems!);
        Assert.Equal((InactiveItemId, 4, 1), (prefilled.MenuItemId, prefilled.UberEatsQuantity!.Value, prefilled.FoodpandaQuantity!.Value));
        Assert.Contains(model.DeliveryMenuItems, m => m.Id == InactiveItemId);   // 已填份數的下架品項仍列出
        Assert.Contains(model.DeliveryMenuItems, m => m.Id == SimpleItemId);
    }

    [Fact]
    public async Task Close_RecloseOnlyDeliveryItemsChanged_NoNoteNeeded()
    {
        await CreateController().Close(Command(counted: 15000m));

        var result = await CreateController().Close(Command(counted: 15000m) with
        {
            DeliveryItems = [new DeliveryItemQuantity(SimpleItemId, 2, 1)]
        });

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("補填外送", LoadClosings()[1].Note);
    }

    // ── 補填外送（v24） ─────────────────────────────────────────

    [Fact]
    public async Task Close_RecloseOnlyDeliveryChanged_NoNoteNeeded()
    {
        await CreateController().Close(Command(counted: 15000m));

        var result = await CreateController().Close(Command(counted: 15000m) with
        {
            UberEatsOrderCount = 3, UberEatsSales = 900m, UberEatsPayout = 650m
        });

        Assert.IsType<RedirectToActionResult>(result);
        var closings = LoadClosings();
        Assert.Equal(2, closings.Count);
        Assert.Equal(900m, closings[1].UberEatsSales);
        Assert.Equal("補填外送", closings[1].Note);   // 自動記下原因，紀錄仍看得出為何重結
    }

    [Fact]
    public async Task Close_RecloseCashChanged_StillRequiresNote()
    {
        await CreateController().Close(Command(counted: 15000m));
        var controller = CreateController();

        var result = await controller.Close(Command(counted: 14900m) with
        {
            UberEatsOrderCount = 3, UberEatsSales = 900m, UberEatsPayout = 650m
        });

        Assert.IsType<ViewResult>(result);
        Assert.True(controller.ModelState.ContainsKey("Form.Note"));
        Assert.Single(LoadClosings());
    }

    [Fact]
    public async Task Close_RecloseNumbersChangedSinceLast_StillRequiresNote()
    {
        await CreateController().Close(Command(counted: 15000m));
        SeedExpense(Today, 200m);   // 日結後系統數字有變，不只是補填外送
        var controller = CreateController();

        var result = await controller.Close(Command(counted: 15000m) with
        {
            UberEatsOrderCount = 3, UberEatsSales = 900m, UberEatsPayout = 650m
        });

        Assert.IsType<ViewResult>(result);
        Assert.True(controller.ModelState.ContainsKey("Form.Note"));
    }

    [Fact]
    public async Task Index_Reclose_PrefillsCountedCash()
    {
        await CreateController().Close(Command(counted: 15000m));

        var model = await IndexAsync();

        Assert.Equal(15000m, model.Form.CountedCash);   // 補填外送時不必重新點收現金
    }

    [Theory]
    [InlineData(-1, 0, false)]     // 訂單數不可為負
    [InlineData(0, -100, false)]   // 金額不可為負
    [InlineData(0, 10.5, false)]   // 金額需為整數
    [InlineData(5, 1000, true)]
    public void CloseDayCommand_ValidatesDeliveryFields(int orderCount, double sales, bool expectedValid)
    {
        var command = Command(counted: 15000m) with { UberEatsOrderCount = orderCount, FoodpandaSales = (decimal)sales };

        // 驗證屬性標在 record 建構子參數上（MVC 繫結時檢查），Validator.TryValidateObject 看不到，故逐一參數檢查
        var parameters = typeof(CloseDayCommand).GetConstructors().MaxBy(c => c.GetParameters().Length)!.GetParameters();
        var isValid = parameters.All(p => p.GetCustomAttributes<System.ComponentModel.DataAnnotations.ValidationAttribute>()
            .All(a => a.IsValid(typeof(CloseDayCommand).GetProperty(p.Name!)!.GetValue(command))));

        Assert.Equal(expectedValid, isValid);
    }

    // ── 天氣、體感、活動（v45） ─────────────────────────────────

    private DayInfo? LoadDayInfo(DateTime date)
    {
        using var db = _host.CreateDbContext();
        return db.DayInfos.Include(d => d.EventTags).SingleOrDefault(d => d.BusinessDate == date);
    }

    [Fact]
    public async Task Close_WithoutWeather_IsRejected()
    {
        // 單元測試直接呼叫 Action 不會跑模型驗證，這裡先照 MVC 繫結的做法驗證建構子參數上的 Required，再交給 Action
        var command = Command(counted: 15000m) with { Weather = null };
        var parameter = typeof(CloseDayCommand).GetConstructors().Single().GetParameters().Single(p => p.Name == "Weather");
        var required = Assert.Single(parameter.GetCustomAttributes<System.ComponentModel.DataAnnotations.RequiredAttribute>());
        Assert.Equal("請選擇天氣", required.ErrorMessage);
        Assert.False(required.IsValid(command.Weather));

        var controller = CreateController();
        controller.ModelState.AddModelError("Form.Weather", required.ErrorMessage!);
        var result = await controller.Close(command);

        Assert.IsType<ViewResult>(result);
        Assert.True(controller.ModelState.ContainsKey("Form.Weather"));
        Assert.Empty(LoadClosings());
    }

    [Fact]
    public async Task Close_SavesWeatherFeelAndTagsToDayInfo()
    {
        var command = Command(counted: 15000m) with { Weather = Weather.Rain, Feel = Feel.Cold, EventTagIds = [1, 2] };

        Assert.IsType<RedirectToActionResult>(await CreateController().Close(command));

        var info = LoadDayInfo(Today)!;
        Assert.Equal(Weather.Rain, info.Weather);
        Assert.Equal(Feel.Cold, info.Feel);
        Assert.Equal([1, 2], info.EventTags.Select(t => t.EventTagId).Order());
        Assert.Equal(EmployeeId, info.UpdatedByEmployeeId);
    }

    [Fact]
    public async Task Index_PrefillsPreRegisteredTags()
    {
        using (var db = _host.CreateDbContext())
        {
            await DayInfoStore.AddTagsAsync(db, Today, [1], EmployeeId);
            await db.SaveChangesAsync();
        }

        var model = await IndexAsync();

        Assert.Equal([1], model.Form.EventTagIds);
        Assert.Null(model.Form.Weather);
    }

    [Fact]
    public async Task Index_Reclose_PrefillsWeatherFromDayInfo()
    {
        await CreateController().Close(Command(counted: 15000m) with { Weather = Weather.Typhoon, Feel = Feel.Hot, EventTagIds = [3] });

        var model = await IndexAsync();

        Assert.Equal(Weather.Typhoon, model.Form.Weather);
        Assert.Equal(Feel.Hot, model.Form.Feel);
        Assert.Equal([3], model.Form.EventTagIds);
    }

    [Fact]
    public async Task Index_TagOptions_IncludeInactiveTagRecordedThatDay()
    {
        using (var db = _host.CreateDbContext())
        {
            await DayInfoStore.AddTagsAsync(db, Today, [1], EmployeeId);
            await db.SaveChangesAsync();
            db.EventTags.Single(t => t.Id == 1).IsActive = false;
            db.EventTags.Single(t => t.Id == 2).IsActive = false;
            await db.SaveChangesAsync();
        }

        var model = await IndexAsync();

        var ids = model.TagOptions.Select(t => t.Id).ToList();
        Assert.Contains(1, ids);       // 當天已記錄的停用標籤仍列出
        Assert.DoesNotContain(2, ids); // 沒記錄的停用標籤不列
        Assert.Equal(model.TagOptions.OrderBy(t => t.SortOrder).Select(t => t.Id), ids);
    }

    [Fact]
    public async Task Index_ShowsHolidaysOfBusinessDate()
    {
        var model = await IndexAsync(new DateTime(2026, 2, 14));

        Assert.Contains(model.Holidays, h => h.Name == "西洋情人節");
    }

    [Fact]
    public async Task Close_Reclose_KeepsInactiveTagWhenResubmitted()
    {
        await CreateController().Close(Command(counted: 15000m) with { EventTagIds = [1] });
        using (var db = _host.CreateDbContext())
        {
            db.EventTags.Single(t => t.Id == 1).IsActive = false;
            db.SaveChanges();
        }

        // 只改天氣，不算補填外送，仍須填原因
        Assert.IsType<RedirectToActionResult>(await CreateController().Close(
            Command(counted: 15000m, note: "改天氣") with { Weather = Weather.Rain, EventTagIds = [1] }));

        var info = LoadDayInfo(Today)!;
        Assert.Equal(Weather.Rain, info.Weather);
        Assert.Equal([1], info.EventTags.Select(t => t.EventTagId));
    }

    // ── 日結紀錄 ────────────────────────────────────────────────

    [Fact]
    public async Task History_ShowsLatestClosingPerDayWithCount()
    {
        await CreateController().Close(Command(counted: 15000m, date: Today.AddDays(-1)));
        await CreateController().Close(Command(counted: 15000m));
        await CreateController().Close(Command(counted: 15010m, note: "重新點收"));

        var result = await CreateController().History();

        var model = Assert.IsType<DailyClosingHistoryViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(2, model.Rows.Count);
        Assert.Equal(Today, model.Rows[0].Latest.BusinessDate);
        Assert.Equal(15010m, model.Rows[0].Latest.CountedCash);
        Assert.Equal(2, model.Rows[0].ClosingCount);
        Assert.Equal(1, model.Rows[1].ClosingCount);
    }

    [Theory]
    [InlineData(nameof(DailyClosingController.History))]
    [InlineData(nameof(DailyClosingController.Details))]
    public void HistoryActions_RequireManagerRole(string action)
    {
        var attribute = typeof(DailyClosingController).GetMethod(action)!.GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(attribute);
        Assert.Equal(AppRoles.Manager, attribute.Roles);
    }

    [Fact]
    public void ClosingActions_AreOpenToStaff()
    {
        var attribute = typeof(DailyClosingController).GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(attribute);
        Assert.Null(attribute.Roles);
        Assert.Null(typeof(DailyClosingController).GetMethod(nameof(DailyClosingController.Close))!.GetCustomAttribute<AuthorizeAttribute>());
    }

    // ── 日結紀錄顯示與事後修改天氣活動（v45） ─────────────────

    [Fact]
    public async Task History_RowHasDayText()
    {
        var date = new DateTime(2026, 2, 14);   // 西洋情人節
        await CreateController().Close(Command(counted: 15000m, date: date) with { Weather = Weather.Rain, EventTagIds = [1] });

        var result = await CreateController().History();

        var model = Assert.IsType<DailyClosingHistoryViewModel>(Assert.IsType<ViewResult>(result).Model);
        using var db = _host.CreateDbContext();
        var info = (await DayInfoStore.LoadAsync(db, date, date))[date];
        var text = Assert.Single(model.Rows).DayText;
        Assert.Equal(DayLabels.Summary(info, HolidayCalendar.For(date)), text);
        Assert.Contains("西洋情人節", text);
        Assert.Contains(DayLabels.Text(Weather.Rain), text);
    }

    [Fact]
    public async Task EditDay_UpdatesDayInfoWithoutTouchingClosing()
    {
        await CreateController().Close(Command(counted: 15000m));
        var before = LoadClosings();

        var result = await CreateController().EditDay(new EditDayInfoCommand(Today, Weather.Typhoon, Feel.Hot, [2]));

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(DailyClosingController.Details), redirect.ActionName);
        var info = LoadDayInfo(Today)!;
        Assert.Equal(Weather.Typhoon, info.Weather);
        Assert.Equal(Feel.Hot, info.Feel);
        Assert.Equal([2], info.EventTags.Select(t => t.EventTagId).ToList());
        var after = LoadClosings();
        Assert.Equal(before.Select(c => (c.Id, c.Revenue, c.CountedCash)), after.Select(c => (c.Id, c.Revenue, c.CountedCash)));
    }

    [Fact]
    public async Task EditDay_WeatherIsOptional()
    {
        await CreateController().Close(Command(counted: 15000m));

        await CreateController().EditDay(new EditDayInfoCommand(Today, null, null, []));

        var info = LoadDayInfo(Today)!;
        Assert.Null(info.Weather);
        Assert.Null(info.Feel);
    }

    [Fact]
    public async Task EditDay_NoClosing_NotFound()
    {
        Assert.IsType<NotFoundResult>(await CreateController().EditDay(Today));
        Assert.IsType<NotFoundResult>(await CreateController().EditDay(new EditDayInfoCommand(Today, Weather.Sunny, null, [])));
        Assert.Null(LoadDayInfo(Today));
    }

    [Fact]
    public async Task EditDay_KeepsInactiveTag()
    {
        await CreateController().Close(Command(counted: 15000m) with { EventTagIds = [1] });
        using (var db = _host.CreateDbContext())
        {
            db.EventTags.Single(t => t.Id == 1).IsActive = false;
            await db.SaveChangesAsync();
        }

        var get = Assert.IsType<ViewResult>(await CreateController().EditDay(Today));
        var model = Assert.IsType<EditDayInfoViewModel>(get.Model);
        Assert.Contains(model.TagOptions, t => t.Id == 1);
        Assert.Contains(1, model.Form.EventTagIds!);

        await CreateController().EditDay(new EditDayInfoCommand(Today, Weather.Sunny, null, [1]));

        Assert.Contains(LoadDayInfo(Today)!.EventTags, t => t.EventTagId == 1);
    }

    [Fact]
    public void EditDay_RequiresManagerRole()
    {
        var actions = typeof(DailyClosingController).GetMethods().Where(m => m.Name == nameof(DailyClosingController.EditDay)).ToList();

        Assert.Equal(2, actions.Count);
        foreach (var action in actions)
        {
            var attribute = action.GetCustomAttribute<AuthorizeAttribute>();
            Assert.NotNull(attribute);
            Assert.Equal(AppRoles.Manager, attribute.Roles);
        }
    }

    // ── 員工餐成本在日結填（v42） ─────────────────────────

    [Fact]
    public async Task Index_ListsThatDaysStaffMeals_AndTheirCostDoesNotAffectCash()
    {
        using (var db = _host.CreateDbContext())
        {
            StaffMeal Meal(DateTime date, decimal? cost) => new()
            {
                BusinessDate = date,
                CreatedByEmployeeId = EmployeeId,
                Cost = cost,
                Items = [new StaffMealItem { MenuItemId = SimpleItemId, MenuItemName = "酸梅湯", Quantity = 1 }]
            };
            db.StaffMeals.AddRange(Meal(Today, 150m), Meal(Today, null), Meal(Today.AddDays(-1), null));
            db.SaveChanges();
        }
        SeedExpense(Today, 120m);

        var model = await IndexAsync();

        // 員工餐成本沒有從抽屜付現金，不能算進日結的支出，否則應有現金會變少、出現假的溢收
        Assert.Equal(120m, model.Summary.ExpenseTotal);
        Assert.Equal(2, model.StaffMeals.Count);
        Assert.Equal(1, model.PendingStaffMealCount);
    }
}
