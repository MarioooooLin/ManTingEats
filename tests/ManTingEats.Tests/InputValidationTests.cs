using System.ComponentModel.DataAnnotations;
using ManTingEats.Controllers;
using ManTingEats.Models;
using ManTingEats.Models.Commands;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Xunit;

namespace ManTingEats.Tests;

/// <summary>v40 查詢條件與表單檢查補強：日期範圍、起訖對調、列舉值、支出日期下限、訂位時段、備註去空白。</summary>
public sealed class InputValidationTests : IDisposable
{
    private readonly OrderControllerTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private static readonly DateTime FarFuture = new(9999, 12, 31);

    // ── QueryDates ─────────────────────────────────────────

    [Fact]
    public void Clamp_PullsOutOfRangeDatesBackToBounds()
    {
        Assert.Equal(QueryDates.MaxDate, QueryDates.Clamp(FarFuture));
        Assert.Equal(QueryDates.MinDate, QueryDates.Clamp(new DateTime(202, 1, 1)));
        Assert.Null(QueryDates.Clamp(null));
        Assert.Equal(new DateTime(2026, 11, 1), QueryDates.Clamp(new DateTime(2026, 11, 1, 15, 30, 0)));   // 只取日期
    }

    [Fact]
    public void Normalize_SwapsWhenStartIsAfterEnd()
    {
        var (start, end) = QueryDates.Normalize(new DateTime(2026, 11, 30), new DateTime(2026, 11, 1));
        Assert.Equal((new DateTime(2026, 11, 1), new DateTime(2026, 11, 30)), (start!.Value, end!.Value));

        var (onlyStart, noEnd) = QueryDates.Normalize(new DateTime(2026, 11, 30), null);   // 只填一端不對調
        Assert.Equal(new DateTime(2026, 11, 30), onlyStart);
        Assert.Null(noEnd);
    }

    [Fact]
    public void Defined_TreatsUndefinedEnumAsNoFilter()
    {
        Assert.Null(QueryDates.Defined((OrderStatus?)99));
        Assert.Equal(OrderStatus.Completed, QueryDates.Defined((OrderStatus?)OrderStatus.Completed));
    }

    // ── 查詢頁：9999 年不再 500、起訖顛倒仍查得到 ─────────────────

    [Fact]
    public async Task OrderSearch_FarFutureEnd_DoesNotThrow_AndReversedRangeStillFindsOrders()
    {
        _host.SeedOrder(OrderStatus.Open);
        var today = TaipeiTime.BusinessToday;

        var farFuture = await _host.CreateController().Search(today, FarFuture, null);
        Assert.Equal(1, Assert.IsType<OrderSearchViewModel>(Assert.IsType<ViewResult>(farFuture).Model).Results.TotalCount);

        var reversed = await _host.CreateController().Search(today.AddDays(1), today.AddDays(-1), (OrderStatus)99);
        var model = Assert.IsType<OrderSearchViewModel>(Assert.IsType<ViewResult>(reversed).Model);
        Assert.Equal(1, model.Results.TotalCount);
        Assert.True(model.Start < model.End);
        Assert.Null(model.Status);
    }

    private ExpenseController CreateExpenseController()
    {
        var httpContext = new DefaultHttpContext();
        return new ExpenseController(_host.CreateDbContext())
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
            TempData = new TempDataDictionary(httpContext, new OrderControllerTestHost.NullTempDataProvider())
        };
    }

    [Fact]
    public async Task ExpenseIndex_FarFutureEnd_DoesNotThrow_AndReversedRangeIsSwapped()
    {
        var today = TaipeiTime.BusinessToday;
        await CreateExpenseController().Create(new CreateExpenseCommand(today, ExpenseCategory.Ingredients, 100m, null));

        var result = await CreateExpenseController().Index(today.AddDays(1), today.AddDays(-1), (ExpenseCategory)99);
        var model = Assert.IsType<ExpenseSearchViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(1, model.Results.TotalCount);
        Assert.Null(model.Category);

        var farFuture = await CreateExpenseController().Index(null, FarFuture, null);
        Assert.Equal(100m, Assert.IsType<ExpenseSearchViewModel>(Assert.IsType<ViewResult>(farFuture).Model).TotalAmount);
    }

    [Fact]
    public async Task ReportAndReservationIndex_FarFutureDate_DoesNotThrow()
    {
        Assert.IsType<ViewResult>(await new ReportController(_host.CreateDbContext()).Index(null, FarFuture));
        Assert.IsType<ViewResult>(await CreateReservationController().Index(null, FarFuture));
    }

    // ── 支出：日期下限、備註去空白、分類只接受已定義值 ─────────────

    [Fact]
    public async Task ExpenseCreate_DateBeforeMinDate_ReturnsError()
    {
        var controller = CreateExpenseController();

        var result = await controller.Create(new CreateExpenseCommand(new DateTime(202, 11, 1), ExpenseCategory.Ingredients, 100m, null));

        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
    }

    [Fact]
    public async Task ExpenseCreate_WhitespaceNote_SavedAsNull_AndNoteIsTrimmed()
    {
        var today = TaipeiTime.BusinessToday;
        await CreateExpenseController().Create(new CreateExpenseCommand(today, ExpenseCategory.Ingredients, 100m, "   "));
        await CreateExpenseController().Create(new CreateExpenseCommand(today, ExpenseCategory.Ingredients, 100m, "  青菜  "));

        using var db = _host.CreateDbContext();
        Assert.Equal(new string?[] { null, "青菜" }, db.Expenses.OrderBy(e => e.Id).Select(e => e.Note).ToArray());
    }

    [Fact]
    public void Commands_RejectUndefinedEnumValues()
    {
        // 檢查屬性掛在記錄的建構式參數上（MVC 模型繫結會讀取），直接取出驗證：竄改送入 99 時要擋下
        Assert.False(EnumAttribute<CreateExpenseCommand>("Category").IsValid((ExpenseCategory)99));
        Assert.True(EnumAttribute<CreateExpenseCommand>("Category").IsValid(ExpenseCategory.Ingredients));
        Assert.False(EnumAttribute<UpdateExpenseCommand>("Category").IsValid((ExpenseCategory)99));
        Assert.False(EnumAttribute<CreateOrderCommand>("Channel").IsValid((OrderChannel)99));
        Assert.True(EnumAttribute<CreateOrderCommand>("Channel").IsValid(OrderChannel.Takeout));
    }

    private static EnumDataTypeAttribute EnumAttribute<T>(string parameterName) =>
        typeof(T).GetConstructors().Single().GetParameters().Single(p => p.Name == parameterName)
            .GetCustomAttributes(typeof(EnumDataTypeAttribute), false).Cast<EnumDataTypeAttribute>().Single();

    // ── 訂位時段 17:30～01:00 ─────────────────────────────

    [Theory]
    [InlineData(17, 29, false)]
    [InlineData(17, 30, true)]
    [InlineData(23, 59, true)]
    [InlineData(0, 30, true)]
    [InlineData(1, 0, true)]
    [InlineData(1, 1, false)]
    [InlineData(12, 0, false)]
    public void BusinessHours_ReservableWindowWrapsMidnight(int hour, int minute, bool expected)
    {
        Assert.Equal(expected, BusinessHours.IsReservable(new DateTime(2026, 12, 10, hour, minute, 0)));
    }

    private ReservationController CreateReservationController()
    {
        var httpContext = new DefaultHttpContext();
        return new ReservationController(_host.CreateDbContext())
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
            TempData = new TempDataDictionary(httpContext, new OrderControllerTestHost.NullTempDataProvider())
        };
    }

    [Fact]
    public async Task ReservationCreate_OutsideHours_ReturnsError_InsideHoursSavesTrimmedName()
    {
        var tomorrow = TaipeiTime.Today.AddDays(1);
        var controller = CreateReservationController();

        var rejected = await controller.Create(new CreateReservationCommand("王小明", "0912345678", 2, tomorrow.AddHours(15)));
        Assert.IsType<ViewResult>(rejected);
        Assert.False(controller.ModelState.IsValid);

        var accepted = await CreateReservationController().Create(new CreateReservationCommand("  王小明 ", "0912345678", 2, tomorrow.AddHours(19)));
        Assert.IsType<RedirectToActionResult>(accepted);
        using var db = _host.CreateDbContext();
        Assert.Equal("王小明", Assert.Single(db.Reservations).CustomerName);
    }
}
