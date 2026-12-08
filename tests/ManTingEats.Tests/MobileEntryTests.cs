using System.Security.Claims;
using ManTingEats.Controllers;
using ManTingEats.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace ManTingEats.Tests;

public sealed class MobileEntryTests : IDisposable
{
    private readonly OrderControllerTestHost _host = new();
    private readonly IDataProtectionProvider _dp = new EphemeralDataProtectionProvider();

    public void Dispose() => _host.Dispose();

    // 台北 2026-12-08 18:00 = UTC 10:00（受理時間內）；隔天 06:00 台北 = 2026-12-08 22:00 UTC
    private static readonly DateTime EveningUtc = new(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime NextBusinessDayUtc = new(2026, 12, 8, 22, 0, 0, DateTimeKind.Utc);

    private sealed class FixedTime(DateTime utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utc, TimeSpan.Zero);
    }

    private sealed class TestEnv(string name) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "t";
        public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } = null!;
        public string WebRootPath { get; set; } = "";
        public string EnvironmentName { get; set; } = name;
        public string ContentRootPath { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    private MobileController Create(string? cookie = null, DateTime? now = null, string env = "Production")
    {
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) };
        if (cookie is not null) http.Request.Headers.Cookie = $"{MobileDevice.CookieName}={Uri.EscapeDataString(cookie)}";
        var time = new FixedTime(now ?? EveningUtc);
        var db = _host.CreateDbContext();
        return new MobileController(new MobileOrderSettings(db, new EphemeralDataProtectionProvider()), new MobileDevice(_dp, time), time, new TestEnv(env), new MobileOrderBuilder(db), db)
        {
            ControllerContext = new ControllerContext { HttpContext = http }
        };
    }

    private MobileDevice Device(DateTime? now = null) => new(_dp, new FixedTime(now ?? EveningUtc));

    // 預設同時「開始受理」：受理狀態改為店員手動開關，沒開始就不受理
    private async Task<string> SeedKeyAsync(bool accepting = true)
    {
        var settings = new MobileOrderSettings(_host.CreateDbContext(), new EphemeralDataProtectionProvider());
        var key = await settings.RotateKeyAsync();
        if (accepting) await settings.StartAcceptingAsync(EveningUtc);
        return key;
    }

    private static string? Message(IActionResult r) => Assert.IsType<ViewResult>(r) is { ViewName: "Invalid" } v ? (string?)v.Model : null;

    [Fact]
    public async Task Entry_ValidKey_SetsCookieAnd303WithoutQuery()
    {
        var key = await SeedKeyAsync();
        var c = Create();

        var result = await c.Index(key);

        var status = Assert.IsType<StatusCodeResult>(result);
        Assert.Equal(303, status.StatusCode);
        Assert.Equal("/m", c.Response.Headers.Location.ToString());
        var setCookie = c.Response.Headers.SetCookie.ToString();
        Assert.StartsWith("mte_m=", setCookie);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/m", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("expires=Tue, 08 Dec 2026 22:00:00 GMT", setCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Entry_ValidKey_ReusesExistingTicketOfSameVersion()
    {
        var key = await SeedKeyAsync();
        var first = Create();
        await first.Index(key);
        var value = Uri.UnescapeDataString(first.Response.Headers.SetCookie.ToString().Split(';')[0]["mte_m=".Length..]);
        var ticket = Device().Unprotect(value)!;

        var second = Create(cookie: value);
        await second.Index(key);
        var value2 = Uri.UnescapeDataString(second.Response.Headers.SetCookie.ToString().Split(';')[0]["mte_m=".Length..]);

        Assert.Equal(ticket.DeviceId, Device().Unprotect(value2)!.DeviceId);
    }

    [Fact]
    public async Task Entry_InvalidKey_InvalidPage()
    {
        await SeedKeyAsync();
        var c = Create();

        var result = await c.Index("wrong-key");

        Assert.Equal(MobileController.InvalidMessage, Message(result));
        Assert.True(string.IsNullOrEmpty(c.Response.Headers.SetCookie.ToString()));
    }

    [Fact]
    public async Task Menu_NoCookie_InvalidPage()
    {
        await SeedKeyAsync();
        Assert.Equal("QR Code 已失效，請重新掃描店內 QR Code", Message(await Create().Index(null)));
    }

    [Fact]
    public async Task Menu_TamperedCookie_InvalidPage()
    {
        await SeedKeyAsync();
        var good = Device().Protect(new MobileDeviceTicket("dev", 1, NextBusinessDayUtc));
        var tampered = good[..^3] + (good.EndsWith("AAA") ? "BBB" : "AAA");

        Assert.Equal(MobileController.InvalidMessage, Message(await Create(cookie: tampered).Index(null)));
        Assert.Equal(MobileController.InvalidMessage, Message(await Create(cookie: "not-a-cookie").Index(null)));
    }

    [Fact]
    public async Task Menu_OldKeyVersion_InvalidPage()
    {
        await SeedKeyAsync();
        await SeedKeyAsync(); // 版本 2
        var old = Device().Protect(new MobileDeviceTicket("dev", 1, NextBusinessDayUtc));

        Assert.Equal(MobileController.InvalidMessage, Message(await Create(cookie: old).Index(null)));
    }

    [Fact]
    public async Task Menu_ExpiredTicket_InvalidPage()
    {
        await SeedKeyAsync();
        var expired = Device().Protect(new MobileDeviceTicket("dev", 1, EveningUtc.AddMinutes(-1)));

        Assert.Equal(MobileController.InvalidMessage, Message(await Create(cookie: expired).Index(null)));
    }

    [Fact]
    public async Task Menu_NotAccepting_ClosedMessage()
    {
        await SeedKeyAsync(accepting: false);
        var cookie = Device().Protect(new MobileDeviceTicket("dev", 1, NextBusinessDayUtc));

        Assert.Equal(MobileController.ClosedMessage, Message(await Create(cookie: cookie).Index(null)));
    }

    [Fact]
    public async Task Menu_ValidAndAccepting_ShowsMenu()
    {
        await SeedKeyAsync();
        var cookie = Device().Protect(new MobileDeviceTicket("dev", 1, NextBusinessDayUtc));

        var view = Assert.IsType<ViewResult>(await Create(cookie: cookie).Index(null));
        Assert.Equal("Menu", view.ViewName);
    }

    [Fact]
    public void MobileDevice_Hash_IsSha256Hex()
    {
        Assert.Equal(64, MobileDevice.Hash("abc").Length);
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", MobileDevice.Hash("abc"));
    }
}
