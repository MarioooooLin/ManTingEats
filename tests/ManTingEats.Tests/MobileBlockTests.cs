using System.Net;
using System.Reflection;
using System.Security.Claims;
using ManTingEats.Controllers;
using ManTingEats.Models;
using ManTingEats.Models.Commands;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static ManTingEats.Tests.OrderControllerTestHost;

namespace ManTingEats.Tests;

/// <summary>刪除手機點單時封鎖手機／IP、顧客端被擋、「手機點餐」頁封鎖名單與解除（v44.3 Task 3.2，spec §6）。</summary>
public sealed class MobileBlockTests : IDisposable
{
    private readonly OrderControllerTestHost _host = new();
    private readonly IDataProtectionProvider _dp = new EphemeralDataProtectionProvider();

    // 台北 2026-12-08 18:00 = UTC 10:00；下一個營業日切換（台北 12-09 06:00）= UTC 12-08 22:00
    private static readonly DateTime EveningUtc = new(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Next0600Utc = new(2026, 12, 8, 22, 0, 0, DateTimeKind.Utc);
    private const string CustomerIp = "203.0.113.7";

    public MobileBlockTests()
    {
        using var db = _host.CreateDbContext();
        var settings = new MobileOrderSettings(db, new EphemeralDataProtectionProvider());
        settings.RotateKeyAsync().GetAwaiter().GetResult();
        settings.StartAcceptingAsync(EveningUtc).GetAwaiter().GetResult();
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

    private static ClaimsPrincipal Staff() =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, EmployeeId.ToString())], "Test"));

    private MobileQueueController CreateQueue(DateTime now)
    {
        var http = new DefaultHttpContext { User = Staff() };
        var db = _host.CreateDbContext();
        return new MobileQueueController(db,
            new MobileOrderConfirmer(db, new OrderItemFactory(db), new OrderCreator(db, NullLogger<OrderCreator>.Instance), NullLogger<MobileOrderConfirmer>.Instance),
            new MobileOrderSettings(db, new EphemeralDataProtectionProvider()), new FixedTime(now), NullLogger<MobileQueueController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new TempDataDictionary(http, new NullTempDataProvider())
        };
    }

    /// <summary>顧客手機：cookie 有效到 cookieExpires（跨過 06:00 的測試要另外給），金鑰版本 1。</summary>
    private MobileController CreateMobile(string deviceId, DateTime now, string? ip = CustomerIp, DateTime? cookieExpires = null)
    {
        var time = new FixedTime(now);
        var device = new MobileDevice(_dp, time);
        var cookie = device.Protect(new MobileDeviceTicket(deviceId, 1, cookieExpires ?? Next0600Utc));
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) };
        http.Request.Headers.Cookie = $"{MobileDevice.CookieName}={Uri.EscapeDataString(cookie)}";
        if (ip is not null) http.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        var db = _host.CreateDbContext();
        return new MobileController(new MobileOrderSettings(db, new EphemeralDataProtectionProvider()), device, time, new TestEnv(), new MobileOrderBuilder(db), db)
        {
            ControllerContext = new ControllerContext { HttpContext = http }
        };
    }

    private MobileOrderAdminController CreateAdmin(DateTime now, ILogger<MobileOrderAdminController>? logger = null)
    {
        var http = new DefaultHttpContext { User = Staff() };
        http.Request.Scheme = "https";
        http.Request.Host = new HostString("shop.example");
        var db = _host.CreateDbContext();
        return new MobileOrderAdminController(new MobileOrderSettings(db, _dp), db, new FixedTime(now), logger ?? NullLogger<MobileOrderAdminController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new TempDataDictionary(http, new NullTempDataProvider())
        };
    }

    private static MobileSubmitCommand Cmd() =>
        new(OrderChannel.DineIn, [new MobileSubmitItem(SimpleItemId, 1, null, null, null, null)]);

    /// <summary>顧客送出一張待確認的點單（走真正的送出流程，DeviceHash 與 IP 鍵和正式環境一致）。</summary>
    private async Task<int> SubmitAsync(string deviceId, DateTime now, string? ip = CustomerIp)
    {
        var r = await CreateMobile(deviceId, now, ip).Submit(Cmd());
        return (int)Assert.IsType<RedirectToActionResult>(r).RouteValues!["id"]!;
    }

    private static void AssertBlocked(IActionResult r)
    {
        var view = Assert.IsType<ViewResult>(r);
        Assert.Equal("Invalid", view.ViewName);
        Assert.Equal(MobileController.BlockedMessage, view.Model);
    }

    private List<MobileOrderBlock> Blocks()
    {
        using var db = _host.CreateDbContext();
        return db.MobileOrderBlocks.AsNoTracking().OrderBy(b => b.Id).ToList();
    }

    [Fact]
    public async Task Delete_Default_DeletesWithoutBlocking()
    {
        var id = await SubmitAsync("dev1", EveningUtc);

        // v44.5：刪除表單兩個封鎖選項都預設不勾，未勾的 checkbox 不會送出值，
        // 所以不帶參數就是表單預設：只刪單、不封鎖（避免店員刪測試單或點錯的單時誤封）
        await CreateQueue(EveningUtc).Delete(id);

        Assert.Empty(Blocks());
        using var db = _host.CreateDbContext();
        Assert.Equal(MobileOrderStatus.StoreDeleted, db.MobileOrders.AsNoTracking().Single(o => o.Id == id).Status);
        // 沒被封鎖：同一支手機可以馬上再點
        Assert.IsType<RedirectToActionResult>(await CreateMobile("dev1", EveningUtc).Submit(Cmd()));
    }

    [Fact]
    public async Task Delete_DeviceChecked_BlocksDeviceOnly()
    {
        var id = await SubmitAsync("dev1", EveningUtc);

        // 店員判斷惡作劇、勾了「刪除時一併封鎖這支手機」才封鎖；「封鎖 IP」沒勾就不封 IP
        await CreateQueue(EveningUtc).Delete(id, blockDevice: true);

        var block = Assert.Single(Blocks());
        Assert.Equal(MobileBlockKind.Device, block.Kind);
        Assert.Equal(MobileDevice.Hash("dev1"), block.ValueHash);
        Assert.Equal(Next0600Utc, block.ExpiresAt);
        Assert.Equal(EmployeeId, block.CreatedByEmployeeId);

        // 同一支手機再被刪單封鎖：更新原本那筆的到期時間，不重複新增
        var later = EveningUtc.AddHours(1);
        var second = await SubmitAsync("dev2", later, ip: "198.51.100.1");
        using (var db = _host.CreateDbContext())
            await db.MobileOrders.Where(o => o.Id == second).ExecuteUpdateAsync(s => s.SetProperty(o => o.DeviceHash, MobileDevice.Hash("dev1")));
        await CreateQueue(later).Delete(second, blockDevice: true);
        Assert.Equal(Next0600Utc, Assert.Single(Blocks()).ExpiresAt);

        // 都不勾就只刪不封鎖；已處理（非待確認）的單不會因為刪除失敗而留下封鎖
        var third = await SubmitAsync("dev3", later, ip: "198.51.100.2");
        await CreateQueue(later).Delete(third);
        var confirmed = await SubmitAsync("dev4", later, ip: "198.51.100.3");
        using (var db = _host.CreateDbContext())
            await db.MobileOrders.Where(o => o.Id == confirmed).ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, MobileOrderStatus.Confirmed));
        await CreateQueue(later).Delete(confirmed, blockDevice: true, blockIp: true);
        Assert.Single(Blocks());
    }

    [Fact]
    public async Task BlockedDevice_SubmitRejected_UntilNext0600()
    {
        var id = await SubmitAsync("dev1", EveningUtc);
        await CreateQueue(EveningUtc).Delete(id, blockDevice: true);

        // 換了 IP（例如從行動網路切到別處）仍擋：封鎖的是手機
        var justBefore = Next0600Utc.AddMinutes(-1);
        AssertBlocked(await CreateMobile("dev1", justBefore, ip: "198.51.100.9").Submit(Cmd()));
        // 狀態頁與輪詢也顯示同一句；別支手機不受影響
        AssertBlocked(await CreateMobile("dev1", EveningUtc).Order(id));
        AssertBlocked(await CreateMobile("dev1", EveningUtc).State(id));
        AssertBlocked(await CreateMobile("dev1", EveningUtc).Index(null));
        Assert.IsType<RedirectToActionResult>(await CreateMobile("dev-other", EveningUtc, ip: "198.51.100.10").Submit(Cmd()));

        // 06:00 營業日切換後自動解除（受理時間也在 06:00 結束，重新開始受理；cookie 也要是新的一天）
        var after = Next0600Utc.AddHours(12);
        await new MobileOrderSettings(_host.CreateDbContext(), new EphemeralDataProtectionProvider()).StartAcceptingAsync(after);
        var r = await CreateMobile("dev1", after, ip: "198.51.100.11", cookieExpires: after.AddHours(6)).Submit(Cmd());
        Assert.IsType<RedirectToActionResult>(r);
    }

    [Fact]
    public async Task IpBlock_OneHour()
    {
        var id = await SubmitAsync("dev1", EveningUtc);

        await CreateQueue(EveningUtc).Delete(id, blockDevice: false, blockIp: true);

        var block = Assert.Single(Blocks());
        Assert.Equal(MobileBlockKind.Ip, block.Kind);
        Assert.Equal(EveningUtc.AddHours(1), block.ExpiresAt);
        // 只存 SHA-256(正規化鍵)，不存 IP 明文
        Assert.Equal(MobileOrderBlocks.IpHash(CustomerIp), block.ValueHash);
        Assert.Equal(64, block.ValueHash.Length);
        Assert.DoesNotContain(CustomerIp, block.ValueHash);

        // 同 IP 的別支手機在 1 小時內被擋，IPv4-mapped IPv6 視同同一來源；別的 IP 不受影響
        AssertBlocked(await CreateMobile("dev2", EveningUtc.AddMinutes(59)).Submit(Cmd()));
        AssertBlocked(await CreateMobile("dev3", EveningUtc.AddMinutes(59), ip: "::ffff:" + CustomerIp).Submit(Cmd()));
        Assert.IsType<RedirectToActionResult>(await CreateMobile("dev4", EveningUtc.AddMinutes(59), ip: "198.51.100.1").Submit(Cmd()));
        // 沒勾封鎖手機：原手機換了網路就能再點
        Assert.IsType<RedirectToActionResult>(await CreateMobile("dev1", EveningUtc.AddMinutes(59), ip: "198.51.100.2").Submit(Cmd()));

        // 1 小時後解除
        Assert.IsType<RedirectToActionResult>(await CreateMobile("dev5", EveningUtc.AddHours(1)).Submit(Cmd()));
    }

    [Fact]
    public async Task IpBlock_OrderWithoutIp_Ignored()
    {
        // 取不到來源 IP（或已清除）的單：勾了封鎖 IP 也不建空值封鎖，免得擋到其他同樣取不到 IP 的人
        var id = await SubmitAsync("dev1", EveningUtc, ip: null);

        await CreateQueue(EveningUtc).Delete(id, blockDevice: false, blockIp: true);

        Assert.Empty(Blocks());
        Assert.IsType<RedirectToActionResult>(await CreateMobile("dev2", EveningUtc, ip: null).Submit(Cmd()));
    }

    [Fact]
    public async Task Unblock_RemovesBlock()
    {
        var id = await SubmitAsync("dev1", EveningUtc);
        await CreateQueue(EveningUtc).Delete(id, blockDevice: true, blockIp: true);
        Assert.Equal(2, Blocks().Count);

        // 名單只顯示未到期的，值只露雜湊前 8 碼，到期時間用台北時間
        var model = (MobileOrderAdminViewModel)((ViewResult)await CreateAdmin(EveningUtc).Index()).Model!;
        Assert.Equal(2, model.Blocks.Count);
        var device = model.Blocks.Single(b => b.Kind == MobileBlockKind.Device);
        Assert.Equal(MobileDevice.Hash("dev1")[..8], device.HashPrefix);
        Assert.Equal(new DateTime(2026, 12, 9, 6, 0, 0), device.ExpiresAtTaipei);
        Assert.Equal("admin", device.CreatedBy);
        var ip = model.Blocks.Single(b => b.Kind == MobileBlockKind.Ip);
        Assert.Equal(MobileOrderBlocks.IpHash(CustomerIp)[..8], ip.HashPrefix);
        var afterIpExpiry = (MobileOrderAdminViewModel)((ViewResult)await CreateAdmin(EveningUtc.AddHours(2)).Index()).Model!;
        Assert.Equal(MobileBlockKind.Device, Assert.Single(afterIpExpiry.Blocks).Kind);

        await CreateAdmin(EveningUtc).Unblock(device.Id);
        await CreateAdmin(EveningUtc).Unblock(ip.Id);

        Assert.Empty(Blocks());
        Assert.IsType<RedirectToActionResult>(await CreateMobile("dev1", EveningUtc.AddMinutes(1)).Submit(Cmd()));
    }

    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    [Fact]
    public async Task Unblock_LogsOperatorKindHashPrefixAndExpiry_WithoutIp()
    {
        // 提早解除要留紀錄（誰、哪一類、哪一筆、原本何時到期），但只記雜湊前 8 碼，不記 IP 明文
        var id = await SubmitAsync("dev1", EveningUtc);
        await CreateQueue(EveningUtc).Delete(id, blockDevice: false, blockIp: true);
        var block = Assert.Single(Blocks());
        var logger = new ListLogger<MobileOrderAdminController>();

        await CreateAdmin(EveningUtc, logger).Unblock(block.Id);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Contains($"員工 {EmployeeId}", entry.Message);
        Assert.Contains(MobileBlockKind.Ip.ToString(), entry.Message);
        Assert.Contains(MobileOrderBlocks.IpHash(CustomerIp)[..8], entry.Message);
        Assert.Contains(block.ExpiresAt.ToString("o"), entry.Message);
        Assert.DoesNotContain(CustomerIp, entry.Message);

        // 已被解除（找不到那一筆）時不再記
        await CreateAdmin(EveningUtc, logger).Unblock(block.Id);
        Assert.Single(logger.Entries);
    }

    [Fact]
    public void Blocklist_RequiresManager()
    {
        var attribute = typeof(MobileOrderAdminController).GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(attribute);
        Assert.Equal(AppRoles.Manager, attribute.Roles);
        Assert.Null(typeof(MobileOrderAdminController).GetCustomAttribute<AllowAnonymousAttribute>());

        var unblock = typeof(MobileOrderAdminController).GetMethod(nameof(MobileOrderAdminController.Unblock))!;
        Assert.NotNull(unblock.GetCustomAttribute<HttpPostAttribute>());
        Assert.NotNull(unblock.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>());
        Assert.Null(unblock.GetCustomAttribute<AllowAnonymousAttribute>());
    }
}
