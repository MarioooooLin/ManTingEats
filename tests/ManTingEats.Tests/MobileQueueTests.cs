using Microsoft.AspNetCore.DataProtection;
using System.Reflection;
using System.Security.Claims;
using ManTingEats.Controllers;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using ManTingEats.ViewComponents;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static ManTingEats.Tests.OrderControllerTestHost;

namespace ManTingEats.Tests;

/// <summary>iPad 手機點單提醒、佇列、確認與刪除（v44.1 Task 1.8）。</summary>
public sealed class MobileQueueTests : IDisposable
{
    private readonly OrderControllerTestHost _host = new();
    private readonly DateTime _now = DateTime.UtcNow;

    public void Dispose() => _host.Dispose();

    private sealed class FixedTime(DateTime utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utc, TimeSpan.Zero);
    }

    private MobileQueueController Create(string? userAgent = null)
    {
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, EmployeeId.ToString())], "Test"))
        };
        if (userAgent is not null) http.Request.Headers.UserAgent = userAgent;
        var db = _host.CreateDbContext();
        return new MobileQueueController(db,
            new MobileOrderConfirmer(db, new OrderItemFactory(db), new OrderCreator(db, NullLogger<OrderCreator>.Instance)),
            new MobileOrderSettings(db, new EphemeralDataProtectionProvider()), new FixedTime(_now))
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new TempDataDictionary(http, new NullTempDataProvider())
        };
    }

    private int AddMobile(MobileOrderStatus status = MobileOrderStatus.Pending, DateTime? expiresAt = null)
    {
        var at = _now.AddMinutes(-2);
        using var db = _host.CreateDbContext();
        var order = new MobileOrder
        {
            Channel = OrderChannel.DineIn, Status = status, SubmittedAt = at,
            ExpiresAt = expiresAt ?? _now.AddMinutes(8), BusinessDate = TaipeiTime.BusinessDateOfUtc(at),
            DeviceHash = MobileDevice.Hash("dev1"), KeyVersion = 1, TotalAmount = 100m,
        };
        order.Items.Add(new MobileOrderItem { MenuItemId = SimpleItemId, MenuItemName = "酸梅湯", UnitPrice = 100m, Quantity = 1 });
        db.MobileOrders.Add(order);
        db.SaveChanges();
        return order.Id;
    }

    private MobileOrder Load(int id)
    {
        using var db = _host.CreateDbContext();
        return db.MobileOrders.AsNoTracking().Single(o => o.Id == id);
    }

    [Fact]
    public async Task Count_ExcludesExpired()
    {
        AddMobile();
        var overdue = AddMobile(expiresAt: _now.AddMinutes(-1));
        AddMobile(MobileOrderStatus.Confirmed);

        var json = Assert.IsType<JsonResult>(await Create().Count());

        Assert.Equal(1, json.Value!.GetType().GetProperty("count")!.GetValue(json.Value));
        // 順手把逾時的改成 Expired
        Assert.Equal(MobileOrderStatus.Expired, Load(overdue).Status);
    }

    [Fact]
    public async Task Confirm_RedirectsToDetailsWithAutoPrint()
    {
        var id = AddMobile();
        var controller = Create("Mozilla/5.0 (iPad; CPU OS 17_0 like Mac OS X)");

        var redirect = Assert.IsType<RedirectToActionResult>(await controller.Confirm(id));

        Assert.Equal("Order", redirect.ControllerName);
        Assert.Equal("Details", redirect.ActionName);
        var mobile = Load(id);
        Assert.Equal(MobileOrderStatus.Confirmed, mobile.Status);
        Assert.Equal(mobile.ResultOrderId, redirect.RouteValues!["id"]);
        Assert.Equal(true, controller.TempData["AutoPrint"]);
    }

    [Fact]
    public async Task Confirm_FromPhone_NoAutoPrint()
    {
        var id = AddMobile();
        var controller = Create("Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) Mobile");

        var redirect = Assert.IsType<RedirectToActionResult>(await controller.Confirm(id));

        Assert.Equal("Details", redirect.ActionName);
        Assert.False(controller.TempData.ContainsKey("AutoPrint"));
        Assert.Contains("iPad", (string)controller.TempData["Success"]!);
    }

    [Fact]
    public async Task Confirm_Failure_BackToIndexWithError()
    {
        var id = AddMobile(MobileOrderStatus.Confirmed);
        var controller = Create();

        var redirect = Assert.IsType<RedirectToActionResult>(await controller.Confirm(id));

        Assert.Equal("Index", redirect.ActionName);
        Assert.Equal("Order", redirect.ControllerName);
        Assert.Equal(MobileOrderConfirmer.AlreadyHandledMessage, controller.TempData["Error"]);
    }

    [Fact]
    public async Task Delete_MarksStoreDeleted()
    {
        var id = AddMobile();
        var done = AddMobile(MobileOrderStatus.Confirmed);

        await Create().Delete(id);
        await Create().Delete(done);

        var deleted = Load(id);
        Assert.Equal(MobileOrderStatus.StoreDeleted, deleted.Status);
        Assert.Equal(EmployeeId, deleted.DeletedByEmployeeId);
        // 已確認的單不能被刪除覆蓋
        Assert.Equal(MobileOrderStatus.Confirmed, Load(done).Status);
        Assert.Null(Load(done).DeletedByEmployeeId);
    }

    [Fact]
    public void Queue_RequiresLogin()
    {
        var attribute = typeof(MobileQueueController).GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(attribute);
        Assert.Null(attribute.Roles);
        Assert.Null(typeof(MobileQueueController).GetCustomAttribute<AllowAnonymousAttribute>());
    }

    [Fact]
    public async Task StartStopAcceptingFromQueue_StaffAllowed()
    {
        await Create().StartAccepting();
        await using (var db = _host.CreateDbContext())
            Assert.NotNull(await new MobileOrderSettings(db, new EphemeralDataProtectionProvider()).OpenUntilAsync(_now));

        await Create().StopAccepting();
        await using var db2 = _host.CreateDbContext();
        Assert.Null(await new MobileOrderSettings(db2, new EphemeralDataProtectionProvider()).OpenUntilAsync(_now));
    }

    [Fact]
    public async Task AlertComponent_CountsPendingOnly()
    {
        AddMobile();
        AddMobile(expiresAt: _now.AddMinutes(-1));
        await using var db = _host.CreateDbContext();

        var result = await new MobileOrderAlertViewComponent(db, new FixedTime(_now)).InvokeAsync();

        var model = Assert.IsType<int>(Assert.IsType<Microsoft.AspNetCore.Mvc.ViewComponents.ViewViewComponentResult>(result).ViewData!.Model);
        Assert.Equal(1, model);
    }

    [Fact]
    public async Task QueueComponent_ListsPendingOldestFirst_WithOpenState()
    {
        var first = AddMobile();
        AddMobile(MobileOrderStatus.Confirmed);
        await using var db = _host.CreateDbContext();
        var settings = new MobileOrderSettings(db, new EphemeralDataProtectionProvider());
        await settings.RotateKeyAsync();
        await settings.StartAcceptingAsync(_now);

        var result = await new MobileQueueViewComponent(db, settings, new FixedTime(_now)).InvokeAsync();

        var model = Assert.IsType<MobileQueueViewModel>(Assert.IsType<Microsoft.AspNetCore.Mvc.ViewComponents.ViewViewComponentResult>(result).ViewData!.Model);
        Assert.Equal(first, Assert.Single(model.Orders).Id);
        Assert.NotNull(model.OpenUntilTaipei);
        Assert.StartsWith("受理中（到 ", model.StatusText);
    }

    private static readonly DateTime InHoursUtc = new(2026, 12, 8, 11, 0, 0, DateTimeKind.Utc);   // 台北 19:00

    private async Task<IViewComponentResult> InvokeQueueAsync(DateTime now, bool withKey, bool open = false)
    {
        var db = _host.CreateDbContext();
        var settings = new MobileOrderSettings(db, new EphemeralDataProtectionProvider());
        if (withKey) await settings.RotateKeyAsync();
        if (open) await settings.StartAcceptingAsync(now);
        return await new MobileQueueViewComponent(db, settings, new FixedTime(now)).InvokeAsync();
    }

    private static MobileQueueViewModel ModelOf(IViewComponentResult r) =>
        Assert.IsType<MobileQueueViewModel>(Assert.IsType<Microsoft.AspNetCore.Mvc.ViewComponents.ViewViewComponentResult>(r).ViewData!.Model);

    [Fact]
    public async Task QueueComponent_NoKey_RendersNothing()
    {
        var result = await InvokeQueueAsync(InHoursUtc, withKey: false);

        Assert.IsType<Microsoft.AspNetCore.Mvc.ViewComponents.ContentViewComponentResult>(result); // 不是 View，等於什麼都不輸出
    }

    [Fact]
    public async Task Queue_StatusText_OpenAndClosed()
    {
        // 同一個測試資料庫：先看未開始，再開始
        var closed = ModelOf(await InvokeQueueAsync(InHoursUtc, withKey: true));
        Assert.False(closed.IsOpen);
        Assert.Equal("未開始受理", closed.StatusText);

        var open = ModelOf(await InvokeQueueAsync(InHoursUtc, withKey: false, open: true));
        Assert.True(open.IsOpen);
        Assert.Equal("受理中（到 12/09 06:00 自動停止）", open.StatusText);
    }
}
