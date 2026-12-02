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
}
