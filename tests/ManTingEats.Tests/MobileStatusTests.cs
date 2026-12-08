using System.Security.Claims;
using System.Text.Json;
using ManTingEats.Controllers;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ManTingEats.Tests;

/// <summary>顧客點單狀態頁、取消與逾時（v44.1 Task 1.6）。</summary>
public sealed class MobileStatusTests : IDisposable
{
    private readonly OrderControllerTestHost _host = new();
    private readonly IDataProtectionProvider _dp = new EphemeralDataProtectionProvider();

    // 台北 2026-12-08 18:00 = UTC 10:00
    private static readonly DateTime EveningUtc = new(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime NextBusinessDayUtc = new(2026, 12, 8, 22, 0, 0, DateTimeKind.Utc);

    public MobileStatusTests()
    {
        using var db = _host.CreateDbContext();
        new MobileOrderSettings(db, new EphemeralDataProtectionProvider()).RotateKeyAsync().GetAwaiter().GetResult();
    }

    public void Dispose() => _host.Dispose();

    private sealed class FixedTime(DateTime utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utc, TimeSpan.Zero);
    }

    private sealed class TestEnv : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "t";
        public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } = null!;
        public string WebRootPath { get; set; } = "";
        public string EnvironmentName { get; set; } = "Production";
        public string ContentRootPath { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    private MobileController Create(string deviceId = "dev1", DateTime? now = null)
    {
        var time = new FixedTime(now ?? EveningUtc);
        var device = new MobileDevice(_dp, time);
        var cookie = device.Protect(new MobileDeviceTicket(deviceId, 1, NextBusinessDayUtc));
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) };
        http.Request.Headers.Cookie = $"{MobileDevice.CookieName}={Uri.EscapeDataString(cookie)}";
        var db = _host.CreateDbContext();
        return new MobileController(new MobileOrderSettings(db, new EphemeralDataProtectionProvider()), device, time, new TestEnv(), new MobileOrderBuilder(db), db)
        {
            ControllerContext = new ControllerContext { HttpContext = http }
        };
    }

    private async Task<int> AddOrderAsync(string deviceId = "dev1", OrderChannel ch = OrderChannel.DineIn,
        MobileOrderStatus status = MobileOrderStatus.Pending, DateTime? submittedAt = null, int? resultOrderId = null,
        string? pickupCode = null)
    {
        var at = submittedAt ?? EveningUtc;
        await using var db = _host.CreateDbContext();
        var o = new MobileOrder
        {
            Channel = ch,
            Status = status,
            SubmittedAt = at,
            ExpiresAt = at + (ch == OrderChannel.Takeout ? MobileOrderLimits.TakeoutTimeout : MobileOrderLimits.DineInTimeout),
            BusinessDate = TaipeiTime.BusinessDateOfUtc(at),
            DeviceHash = MobileDevice.Hash(deviceId),
            KeyVersion = 1,
            ResultOrderId = resultOrderId,
            PickupCode = pickupCode,
        };
        db.MobileOrders.Add(o);
        await db.SaveChangesAsync();
        return o.Id;
    }

    private async Task<MobileOrderStatus> StatusOfAsync(int id)
    {
        await using var db = _host.CreateDbContext();
        return await db.MobileOrders.Where(o => o.Id == id).Select(o => o.Status).SingleAsync();
    }

    private static JsonElement Json(IActionResult r) =>
        JsonSerializer.SerializeToElement(Assert.IsType<JsonResult>(r).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    [Fact]
    public async Task Status_OtherDevice_404()
    {
        var id = await AddOrderAsync("dev1");
        Assert.IsType<NotFoundResult>(await Create("dev2").Order(id));
        Assert.IsType<NotFoundResult>(await Create("dev2").State(id));
        Assert.IsType<NotFoundResult>(await Create("dev2").Cancel(id));
        Assert.Equal(MobileOrderStatus.Pending, await StatusOfAsync(id));
        Assert.IsType<ViewResult>(await Create("dev1").Order(id));
    }

    [Fact]
    public async Task State_ConfirmedShowsDailyNumber()
    {
        int orderId;
        await using (var db = _host.CreateDbContext())
        {
            var order = new Order
            {
                DailyNumber = 17,
                BusinessDate = TaipeiTime.BusinessDateOfUtc(EveningUtc),
                CreatedByEmployeeId = OrderControllerTestHost.EmployeeId,
                Status = OrderStatus.Open
            };
            db.Orders.Add(order);
            await db.SaveChangesAsync();
            orderId = order.Id;
        }
        var mid = await AddOrderAsync(status: MobileOrderStatus.Confirmed, resultOrderId: orderId);

        var json = Json(await Create().State(mid));
        Assert.Equal("confirmed", json.GetProperty("status").GetString());
        Assert.Equal(17, json.GetProperty("dailyNumber").GetInt32());
        Assert.False(json.GetProperty("isPaid").GetBoolean());

        await using (var db = _host.CreateDbContext())
        {
            var order = await db.Orders.SingleAsync(o => o.Id == orderId);
            order.Status = OrderStatus.Completed;
            await db.SaveChangesAsync();
        }
        json = Json(await Create().State(mid));
        Assert.True(json.GetProperty("isPaid").GetBoolean());
    }

    [Fact]
    public async Task State_PendingShowsPickupCodeAndNoNumber()
    {
        var id = await AddOrderAsync(ch: OrderChannel.Takeout, pickupCode: "A5");
        var json = Json(await Create().State(id));
        Assert.Equal("pending", json.GetProperty("status").GetString());
        Assert.Equal("A5", json.GetProperty("pickupCode").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("dailyNumber").ValueKind);
    }

    [Fact]
    public async Task Cancel_OnlyWhenPending()
    {
        var pending = await AddOrderAsync();
        Assert.IsType<RedirectToActionResult>(await Create().Cancel(pending));
        Assert.Equal(MobileOrderStatus.CustomerCancelled, await StatusOfAsync(pending));

        foreach (var s in new[] { MobileOrderStatus.Confirmed, MobileOrderStatus.StoreDeleted, MobileOrderStatus.Expired })
        {
            var id = await AddOrderAsync(status: s);
            await Create().Cancel(id);
            Assert.Equal(s, await StatusOfAsync(id));
        }

        // 已逾時但尚未被清理的單，取消時視同逾時，不改成「顧客取消」
        var due = await AddOrderAsync(submittedAt: EveningUtc.AddMinutes(-11));
        await Create().Cancel(due);
        Assert.Equal(MobileOrderStatus.Expired, await StatusOfAsync(due));
    }

    [Fact]
    public async Task Expire_DineIn10Min_Takeout20Min()
    {
        var dine = await AddOrderAsync(ch: OrderChannel.DineIn);
        var take = await AddOrderAsync(ch: OrderChannel.Takeout);

        await using (var db = _host.CreateDbContext())
            Assert.Equal(0, await MobileOrderExpiry.ExpireDueAsync(db, EveningUtc.AddMinutes(9).AddSeconds(59)));

        await using (var db = _host.CreateDbContext())
            Assert.Equal(1, await MobileOrderExpiry.ExpireDueAsync(db, EveningUtc.AddMinutes(10)));
        Assert.Equal(MobileOrderStatus.Expired, await StatusOfAsync(dine));
        Assert.Equal(MobileOrderStatus.Pending, await StatusOfAsync(take));

        await using (var db = _host.CreateDbContext())
            Assert.Equal(1, await MobileOrderExpiry.ExpireDueAsync(db, EveningUtc.AddMinutes(20)));
        Assert.Equal(MobileOrderStatus.Expired, await StatusOfAsync(take));
    }

    [Fact]
    public async Task Expire_AcrossBusinessDayBoundary_UsesUtc()
    {
        // 台北 05:55 = UTC 21:55（前一天）；06:05 已跨營業日，仍照 UTC 送出時間逾時
        var submitted = new DateTime(2026, 12, 7, 21, 55, 0, DateTimeKind.Utc);
        var id = await AddOrderAsync(submittedAt: submitted);
        await using (var db = _host.CreateDbContext())
            await MobileOrderExpiry.ExpireDueAsync(db, submitted.AddMinutes(10));
        Assert.Equal(MobileOrderStatus.Expired, await StatusOfAsync(id));
    }

    [Fact]
    public async Task State_ExpiresDueOrderBeforeReporting()
    {
        var id = await AddOrderAsync(submittedAt: EveningUtc.AddMinutes(-11));
        Assert.Equal("expired", Json(await Create().State(id)).GetProperty("status").GetString());
    }
}
