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

    private int SeedMeal(decimal? cost = null, int quantity = 2, DateTime? businessDate = null)
    {
        using var db = _host.CreateDbContext();
        var meal = new StaffMeal
        {
            BusinessDate = businessDate ?? TaipeiTime.BusinessToday,
            CreatedByEmployeeId = OrderControllerTestHost.EmployeeId,
            Cost = cost,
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
        Assert.Null(meal.Cost);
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
            Command((OrderControllerTestHost.SimpleItemId, int.MaxValue), (OrderControllerTestHost.SimpleItemId, int.MaxValue)),  // 合併份數不可溢位成錯誤頁（2026-12-07）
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
    public async Task Delete_ManagerCanDeleteEvenWhenCostFilled()
    {
        // v42 起成本只記在員工餐本身、不產生支出，刪除不會留下孤兒資料
        var pendingId = SeedMeal();
        var filledId = SeedMeal(cost: 150m);

        await CreateController(manager: true).Delete(pendingId);
        await CreateController(manager: true).Delete(filledId);

        using var db = _host.CreateDbContext();
        Assert.Empty(db.StaffMeals);
        Assert.Empty(db.StaffMealItems);
    }

    [Fact]
    public async Task Delete_FromDailyClosing_ReturnsToThatDaysClosingPage()
    {
        // 日結頁可刪前幾天送錯的員工餐（員工餐頁只列今天），刪完回到同一天的日結頁
        var yesterday = TaipeiTime.BusinessToday.AddDays(-1);
        var mealId = SeedMeal(businessDate: yesterday);

        var result = await CreateController(manager: true).Delete(mealId, returnDate: yesterday);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(("Index", "DailyClosing"), (redirect.ActionName, redirect.ControllerName));
        Assert.Equal(yesterday.ToString("yyyy-MM-dd"), redirect.RouteValues!["date"]);
        using var db = _host.CreateDbContext();
        Assert.Empty(db.StaffMeals);
    }

    [Fact]
    public void Permissions_AnyoneCanOrder_OnlyManagerCanDeleteAndSaveCosts()
    {
        Assert.Null(typeof(StaffMealController).GetCustomAttribute<AuthorizeAttribute>()!.Roles);
        foreach (var action in new[] { nameof(StaffMealController.Delete), nameof(StaffMealController.SaveCosts) })
        {
            var method = typeof(StaffMealController).GetMethod(action)!;
            Assert.Equal(AppRoles.Manager, method.GetCustomAttribute<AuthorizeAttribute>()!.Roles);
        }
    }

    // ── 日結時填成本（v42） ─────────────────────────────

    private static List<StaffMealCostInput> Costs(params (int Id, decimal? Cost)[] costs) =>
        costs.Select(c => new StaffMealCostInput(c.Id, c.Cost)).ToList();

    [Fact]
    public async Task SaveCosts_SavesFilledOnes_BlankStaysPending_AndRecordsWho()
    {
        var firstId = SeedMeal();
        var secondId = SeedMeal();

        var result = await CreateController(manager: true).SaveCosts(TaipeiTime.BusinessToday, Costs((firstId, 150m), (secondId, null)));

        // 回到該營業日的日結頁，不必重新日結
        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(("Index", "DailyClosing"), (redirect.ActionName, redirect.ControllerName));
        Assert.Equal(TaipeiTime.BusinessToday.ToString("yyyy-MM-dd"), redirect.RouteValues!["date"]);
        using var db = _host.CreateDbContext();
        var first = db.StaffMeals.Single(m => m.Id == firstId);
        Assert.Equal(150m, first.Cost);
        Assert.Equal(OrderControllerTestHost.EmployeeId, first.CostFilledByEmployeeId);
        Assert.NotNull(first.CostFilledAt);
        Assert.Null(db.StaffMeals.Single(m => m.Id == secondId).Cost);
    }

    [Fact]
    public async Task SaveCosts_CanCorrectFilledCost_AndOnlyTouchesThatBusinessDate()
    {
        var todayId = SeedMeal(cost: 100m);
        var yesterdayId = SeedMeal(businessDate: TaipeiTime.BusinessToday.AddDays(-1));

        // 送來其他營業日的員工餐（竄改或頁面過期）一律不動
        await CreateController(manager: true).SaveCosts(TaipeiTime.BusinessToday, Costs((todayId, 120m), (yesterdayId, 80m)));

        using var db = _host.CreateDbContext();
        Assert.Equal(120m, db.StaffMeals.Single(m => m.Id == todayId).Cost);
        Assert.Null(db.StaffMeals.Single(m => m.Id == yesterdayId).Cost);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10.5)]
    [InlineData(10000001)]
    public async Task SaveCosts_InvalidAmount_RejectsWholeBatch(decimal invalid)
    {
        var firstId = SeedMeal();
        var secondId = SeedMeal();
        var controller = CreateController(manager: true);

        await controller.SaveCosts(TaipeiTime.BusinessToday, Costs((firstId, 150m), (secondId, invalid)));

        Assert.NotNull(controller.TempData["Error"]);
        using var db = _host.CreateDbContext();
        Assert.All(db.StaffMeals, m => Assert.Null(m.Cost));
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
}
