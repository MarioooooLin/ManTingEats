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
using Xunit;

namespace ManTingEats.Tests;

/// <summary>員工餐（v41）：員工自己點、只記品項與份數，店長事後在支出記錄逐筆補成本。</summary>
public sealed class StaffMealControllerTests : IDisposable
{
    private readonly OrderControllerTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private int SeedMeal(int? expenseId = null, int quantity = 2)
    {
        using var db = _host.CreateDbContext();
        var meal = new StaffMeal
        {
            BusinessDate = TaipeiTime.BusinessToday,
            CreatedByEmployeeId = OrderControllerTestHost.EmployeeId,
            ExpenseId = expenseId,
            Items = [new StaffMealItem { MenuItemId = OrderControllerTestHost.SimpleItemId, MenuItemName = "酸梅湯", Quantity = quantity }]
        };
        db.StaffMeals.Add(meal);
        db.SaveChanges();
        return meal.Id;
    }

    private StaffMealController CreateController(bool manager = false)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, OrderControllerTestHost.EmployeeId.ToString()) };
        if (manager)
        {
            claims.Add(new Claim(ClaimTypes.Role, AppRoles.Manager));
        }
        var httpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")) };
        return new StaffMealController(_host.CreateDbContext())
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
            TempData = new TempDataDictionary(httpContext, new OrderControllerTestHost.NullTempDataProvider())
        };
    }

    private static CreateStaffMealCommand Command(params (int MenuItemId, int Quantity)[] lines) =>
        new(lines.Select(l => new StaffMealLine(l.MenuItemId, l.Quantity)).ToList());

    // ── 送出 ─────────────────────────────────────────

    [Fact]
    public async Task Create_SavesItemsWithNameSnapshot_BusinessDate_AndEmployee()
    {
        var controller = CreateController();

        var result = await controller.Create(Command((OrderControllerTestHost.SimpleItemId, 2), (OrderControllerTestHost.CustomItemId, 1)));

        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Contains("3 份", controller.TempData["Success"] as string);
        using var db = _host.CreateDbContext();
        var meal = db.StaffMeals.Include(m => m.Items).Single();
        Assert.Equal(TaipeiTime.BusinessToday, meal.BusinessDate);
        Assert.Equal(OrderControllerTestHost.EmployeeId, meal.CreatedByEmployeeId);
        Assert.Null(meal.ExpenseId);
        var names = db.MenuItems.ToDictionary(m => m.Id, m => m.Name);
        Assert.Equal(
            [(names[OrderControllerTestHost.SimpleItemId], 2), (names[OrderControllerTestHost.CustomItemId], 1)],
            meal.Items.OrderBy(i => i.MenuItemId).Select(i => (i.MenuItemName, i.Quantity)));
    }

    [Fact]
    public async Task Create_DuplicateLines_AreMerged_AndInvalidRejected()
    {
        await CreateController().Create(Command((OrderControllerTestHost.SimpleItemId, 1), (OrderControllerTestHost.SimpleItemId, 2)));
        using (var db = _host.CreateDbContext())
        {
            Assert.Equal(3, db.StaffMealItems.Single().Quantity);
        }

        // 竄改或前端漏擋的內容整筆不存：0 份、下架、不存在、空清單、超過份數與品項種類上限
        var manyItems = Enumerable.Range(1000, StaffMealLimits.MaxLines + 1).Select(id => (id, 1)).ToArray();
        CreateStaffMealCommand[] invalid =
        [
            Command((OrderControllerTestHost.SimpleItemId, 0)),
            Command((OrderControllerTestHost.InactiveItemId, 1)),
            Command((999, 1)),
            Command(),
            Command((OrderControllerTestHost.SimpleItemId, StaffMealLimits.MaxQuantity), (OrderControllerTestHost.SimpleItemId, 1)),
            Command(manyItems),
        ];
        foreach (var command in invalid)
        {
            var controller = CreateController();
            await controller.Create(command);
            Assert.NotNull(controller.TempData["Error"]);
        }

        using var check = _host.CreateDbContext();
        Assert.Equal(1, check.StaffMeals.Count());
    }

    [Fact]
    public async Task Delete_PendingMeal_Removes_LinkedMeal_IsBlocked()
    {
        var pendingId = SeedMeal();
        await CreateController(manager: true).Delete(pendingId);
        using (var db = _host.CreateDbContext())
        {
            Assert.Empty(db.StaffMeals);
            Assert.Empty(db.StaffMealItems);
        }

        int expenseId;
        using (var db = _host.CreateDbContext())
        {
            var expense = new Expense { Date = TaipeiTime.BusinessToday, Category = ExpenseCategory.StaffMeal, Amount = 150m };
            db.Expenses.Add(expense);
            db.SaveChanges();
            expenseId = expense.Id;
        }
        var linkedId = SeedMeal(expenseId);
        var controller = CreateController(manager: true);
        await controller.Delete(linkedId);

        Assert.NotNull(controller.TempData["Error"]);
        using var check = _host.CreateDbContext();
        Assert.Single(check.StaffMeals);
    }

    [Fact]
    public void Permissions_AnyoneCanOrder_OnlyManagerCanDelete()
    {
        Assert.Null(typeof(StaffMealController).GetCustomAttribute<AuthorizeAttribute>()!.Roles);
        var delete = typeof(StaffMealController).GetMethod(nameof(StaffMealController.Delete))!;
        Assert.Equal(AppRoles.Manager, delete.GetCustomAttribute<AuthorizeAttribute>()!.Roles);
    }

    [Fact]
    public async Task Index_ListsActiveItems_AndOnlyTodaysMeals()
    {
        SeedMeal();
        using (var db = _host.CreateDbContext())
        {
            db.StaffMeals.Add(new StaffMeal
            {
                BusinessDate = TaipeiTime.BusinessToday.AddDays(-1),
                CreatedByEmployeeId = OrderControllerTestHost.EmployeeId,
                Items = [new StaffMealItem { MenuItemId = OrderControllerTestHost.SimpleItemId, MenuItemName = "酸梅湯", Quantity = 1 }]
            });
            db.SaveChanges();
        }

        var model = Assert.IsType<StaffMealViewModel>(Assert.IsType<ViewResult>(await CreateController().Index()).Model);

        Assert.DoesNotContain(model.MenuItems, m => m.Id == OrderControllerTestHost.InactiveItemId);
        Assert.Single(model.Today);
    }

    // ── 資料表 ─────────────────────────────────────────

    [Fact]
    public void DeletingLinkedExpense_ReturnsStaffMealToPending()
    {
        int expenseId;
        using (var db = _host.CreateDbContext())
        {
            var expense = new Expense { Date = TaipeiTime.BusinessToday, Category = ExpenseCategory.StaffMeal, Amount = 150m };
            db.Expenses.Add(expense);
            db.SaveChanges();
            expenseId = expense.Id;
        }
        SeedMeal(expenseId);

        using (var db = _host.CreateDbContext())
        {
            db.Expenses.Remove(db.Expenses.Single());
            db.SaveChanges();
        }

        // 刪掉支出只代表成本要重填，員工吃掉的份數仍要留著（報表叫貨用）
        using var check = _host.CreateDbContext();
        Assert.Null(check.StaffMeals.Single().ExpenseId);
        Assert.Equal(1, check.StaffMealItems.Count());
    }
}
