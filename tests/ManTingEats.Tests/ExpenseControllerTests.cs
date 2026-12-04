using ManTingEats.Controllers;
using ManTingEats.Models;
using ManTingEats.Models.Commands;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Xunit;

namespace ManTingEats.Tests;

public sealed class ExpenseControllerTests : IDisposable
{
    // 沿用 OrderController 的測試環境，只用到其中的資料庫
    private readonly OrderControllerTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private ExpenseController CreateController()
    {
        var httpContext = new DefaultHttpContext();
        return new ExpenseController(_host.CreateDbContext())
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
            TempData = new TempDataDictionary(httpContext, new OrderControllerTestHost.NullTempDataProvider())
        };
    }

    private static CreateExpenseCommand Command(DateTime date) => new(date, ExpenseCategory.Ingredients, 500m, null);

    [Fact]
    public void Create_Get_DefaultsToBusinessToday()
    {
        // 凌晨記帳時應帶入前一晚的營業日（v12），報表才會與同晚的營收對上
        var result = CreateController().Create();

        var command = Assert.IsType<CreateExpenseCommand>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(TaipeiTime.BusinessToday, command.Date);
    }

    [Fact]
    public async Task Create_BusinessToday_Saves()
    {
        var result = await CreateController().Create(Command(TaipeiTime.BusinessToday));

        Assert.IsType<RedirectToActionResult>(result);
        using var db = _host.CreateDbContext();
        Assert.Equal(TaipeiTime.BusinessToday, Assert.Single(db.Expenses).Date);
    }

    [Fact]
    public async Task Create_AfterBusinessToday_ReturnsError()
    {
        var controller = CreateController();

        var result = await controller.Create(Command(TaipeiTime.BusinessToday.AddDays(1)));

        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
        using var db = _host.CreateDbContext();
        Assert.Empty(db.Expenses);
    }

    [Fact]
    public async Task Index_PagedByTen_TotalCoversAllPages()
    {
        using (var db = _host.CreateDbContext())
        {
            for (var i = 1; i <= 12; i++)
            {
                db.Expenses.Add(new Expense { Date = TaipeiTime.BusinessToday.AddDays(-i), Category = ExpenseCategory.Other, Amount = 100m });
            }
            db.SaveChanges();
        }

        var result = await CreateController().Index(null, null, null, page: 2);

        var model = Assert.IsType<ExpenseSearchViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(2, model.Results.TotalPages);
        Assert.Equal(2, model.Results.Items.Count);
        Assert.Equal(1200m, model.TotalAmount);
    }

    [Fact]
    public async Task Index_CategoryTotals_IgnoreCategoryFilterButRespectDates()
    {
        var today = TaipeiTime.BusinessToday;
        using (var db = _host.CreateDbContext())
        {
            db.Expenses.AddRange(
                new Expense { Date = today, Category = ExpenseCategory.Ingredients, Amount = 300m },
                new Expense { Date = today, Category = ExpenseCategory.Ingredients, Amount = 200m },
                new Expense { Date = today, Category = ExpenseCategory.Utilities, Amount = 150m },
                new Expense { Date = today.AddDays(-10), Category = ExpenseCategory.Rent, Amount = 9000m });
            db.SaveChanges();
        }

        // 選了「食材」：總額只算食材，但小計仍列出區間內所有分類，方便切換（v35）
        var result = await CreateController().Index(today, today, ExpenseCategory.Ingredients);

        var model = Assert.IsType<ExpenseSearchViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(500m, model.TotalAmount);
        Assert.Equal(
            [new ExpenseCategoryTotal(ExpenseCategory.Ingredients, 500m), new ExpenseCategoryTotal(ExpenseCategory.Utilities, 150m)],
            model.CategoryTotals);
    }

    // ── 員工餐待填成本提醒（v42：成本改在日結填，支出頁只提醒） ─────

    private void SeedStaffMeal(DateTime businessDate, decimal? cost = null)
    {
        using var db = _host.CreateDbContext();
        db.StaffMeals.Add(new StaffMeal
        {
            BusinessDate = businessDate,
            CreatedByEmployeeId = OrderControllerTestHost.EmployeeId,
            Cost = cost,
            Items = [new StaffMealItem { MenuItemId = OrderControllerTestHost.SimpleItemId, MenuItemName = "酸梅湯", Quantity = 1 }]
        });
        db.SaveChanges();
    }

    [Fact]
    public async Task Index_ListsDistinctPendingStaffMealDates_RegardlessOfFilter()
    {
        var today = TaipeiTime.BusinessToday;
        SeedStaffMeal(today);
        SeedStaffMeal(today);                         // 同一天兩筆只列一次
        SeedStaffMeal(today.AddDays(-40));            // 很久以前忘了填的也要提醒
        SeedStaffMeal(today.AddDays(-1), cost: 150m); // 已填不列

        var result = await CreateController().Index(today, today, null);

        var model = Assert.IsType<ExpenseSearchViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal([today.AddDays(-40), today], model.PendingStaffMealDates);
    }

    [Fact]
    public void StaffMealNote_ListsItemsInSubmittedOrder()
    {
        // 資料庫 Include 回來的順序不固定，摘要要依送出順序（Id）排列
        var items = new[]
        {
            new StaffMealItem { Id = 2, MenuItemName = "味噌湯", Quantity = 1 },
            new StaffMealItem { Id = 1, MenuItemName = "凍檸茶", Quantity = 2 },
        };

        Assert.Equal("凍檸茶×2、味噌湯×1", StaffMealNote.Summary(items));
    }
}
