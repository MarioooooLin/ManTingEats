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

    // ── 員工餐填成本（v41） ─────────────────────────────

    private int SeedStaffMeal(DateTime businessDate, params (string Name, int Quantity)[] items)
    {
        using var db = _host.CreateDbContext();
        var meal = new StaffMeal
        {
            BusinessDate = businessDate,
            CreatedByEmployeeId = OrderControllerTestHost.EmployeeId,
            Items = items.Select(i => new StaffMealItem { MenuItemId = OrderControllerTestHost.SimpleItemId, MenuItemName = i.Name, Quantity = i.Quantity }).ToList()
        };
        db.StaffMeals.Add(meal);
        db.SaveChanges();
        return meal.Id;
    }

    [Fact]
    public async Task FillStaffMealCost_CreatesStaffMealExpense_OnMealBusinessDate()
    {
        // 凌晨或隔天才填成本，支出仍記在員工餐的營業日，報表才與當天份數對得上
        var mealDate = TaipeiTime.BusinessToday.AddDays(-1);
        var mealId = SeedStaffMeal(mealDate, ("酸梅湯", 2), ("爆辣冷麵", 1));

        var result = await CreateController().FillStaffMealCost(mealId, 150m);

        Assert.IsType<RedirectToActionResult>(result);
        using var db = _host.CreateDbContext();
        var expense = Assert.Single(db.Expenses);
        Assert.Equal(mealDate, expense.Date);
        Assert.Equal(ExpenseCategory.StaffMeal, expense.Category);
        Assert.Equal(150m, expense.Amount);
        Assert.Equal("員工餐：酸梅湯×2、爆辣冷麵×1", expense.Note);
        Assert.Equal(expense.Id, db.StaffMeals.Single().ExpenseId);
    }

    [Fact]
    public async Task FillStaffMealCost_Twice_CreatesOneExpense()
    {
        var mealId = SeedStaffMeal(TaipeiTime.BusinessToday, ("酸梅湯", 1));

        await CreateController().FillStaffMealCost(mealId, 150m);
        var second = CreateController();
        await second.FillStaffMealCost(mealId, 200m);

        Assert.Equal("此筆員工餐已填成本。", second.TempData["Error"]);
        using var db = _host.CreateDbContext();
        Assert.Equal(150m, Assert.Single(db.Expenses).Amount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10.5)]
    [InlineData(10000001)]
    public async Task FillStaffMealCost_InvalidAmount_Rejected(decimal amount)
    {
        var mealId = SeedStaffMeal(TaipeiTime.BusinessToday, ("酸梅湯", 1));
        var controller = CreateController();

        await controller.FillStaffMealCost(mealId, amount);

        Assert.NotNull(controller.TempData["Error"]);
        using var db = _host.CreateDbContext();
        Assert.Empty(db.Expenses);
        Assert.Null(db.StaffMeals.Single().ExpenseId);
    }

    [Fact]
    public async Task Create_StaffMealCategory_IsRejected()
    {
        var controller = CreateController();

        var result = await controller.Create(new CreateExpenseCommand(TaipeiTime.BusinessToday, ExpenseCategory.StaffMeal, 100m, null));

        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
        using var db = _host.CreateDbContext();
        Assert.Empty(db.Expenses);
    }

    [Fact]
    public async Task Edit_ToStaffMealCategory_IsRejected_KeepingStaffMealIsAllowed()
    {
        int normalId, staffMealId;
        using (var db = _host.CreateDbContext())
        {
            var normal = new Expense { Date = TaipeiTime.BusinessToday, Category = ExpenseCategory.Ingredients, Amount = 100m };
            var staffMeal = new Expense { Date = TaipeiTime.BusinessToday, Category = ExpenseCategory.StaffMeal, Amount = 150m };
            db.Expenses.AddRange(normal, staffMeal);
            db.SaveChanges();
            (normalId, staffMealId) = (normal.Id, staffMeal.Id);
        }

        var rejected = CreateController();
        Assert.IsType<ViewResult>(await rejected.Edit(new UpdateExpenseCommand(normalId, TaipeiTime.BusinessToday, ExpenseCategory.StaffMeal, 100m, null)));
        Assert.False(rejected.ModelState.IsValid);

        // 自動產生的員工餐支出可以改金額，分類維持員工餐
        Assert.IsType<RedirectToActionResult>(await CreateController().Edit(
            new UpdateExpenseCommand(staffMealId, TaipeiTime.BusinessToday, ExpenseCategory.StaffMeal, 180m, "員工餐：酸梅湯×1")));
        using var check = _host.CreateDbContext();
        Assert.Equal(180m, check.Expenses.Single(e => e.Id == staffMealId).Amount);
    }

    [Fact]
    public void StaffMealNote_TruncatesTo200WithEllipsis()
    {
        var items = Enumerable.Range(1, 30).Select(i => new StaffMealItem { MenuItemName = $"特選海鮮雞蛋玉米麵{i}", Quantity = 1 });

        var note = StaffMealNote.Build(items);

        Assert.Equal(200, note.Length);
        Assert.StartsWith("員工餐：", note);
        Assert.EndsWith("…", note);
    }

    [Fact]
    public async Task Index_ListsOnlyPendingStaffMeals_RegardlessOfFilter()
    {
        var pendingId = SeedStaffMeal(TaipeiTime.BusinessToday.AddDays(-40), ("酸梅湯", 1));
        var filledId = SeedStaffMeal(TaipeiTime.BusinessToday, ("酸梅湯", 1));
        await CreateController().FillStaffMealCost(filledId, 150m);

        // 待填區塊不受查詢期間影響：40 天前忘記填的也要看得到
        var result = await CreateController().Index(TaipeiTime.BusinessToday, TaipeiTime.BusinessToday, null);

        var model = Assert.IsType<ExpenseSearchViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal([pendingId], model.PendingStaffMeals.Select(m => m.Id));
    }

    [Fact]
    public void StaffMealNote_ListsItemsInSubmittedOrder()
    {
        // 資料庫 Include 回來的順序不固定，備註要依送出順序（Id）排列，和員工餐紀錄一致
        var items = new[]
        {
            new StaffMealItem { Id = 2, MenuItemName = "味噌湯", Quantity = 1 },
            new StaffMealItem { Id = 1, MenuItemName = "凍檸茶", Quantity = 2 },
        };

        Assert.Equal("員工餐：凍檸茶×2、味噌湯×1", StaffMealNote.Build(items));
    }

    [Fact]
    public void StaffMealNote_TruncationDoesNotSplitEmoji()
    {
        // 截斷點剛好落在 emoji（兩個 UTF-16 字元）中間時，留下半個字元會讓 MySQL utf8mb4 寫入失敗
        var name = new string('甲', 194) + "🍋凍檸茶";   // 「員工餐：」4 字＋194 字後，emoji 佔第 199～200 個字元
        var note = StaffMealNote.Build([new StaffMealItem { MenuItemName = name, Quantity = 1 }]);

        Assert.True(note.Length <= 200);
        Assert.EndsWith("…", note);
        Assert.False(char.IsHighSurrogate(note[^2]), "「…」前面不可留下半個 emoji");
    }
}
