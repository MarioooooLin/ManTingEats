using System.Reflection;
using ManTingEats.Controllers;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ManTingEats.Tests;

public sealed class MobileOrderSettingsTests : IDisposable
{
    private readonly OrderControllerTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private readonly IDataProtectionProvider _dp = new EphemeralDataProtectionProvider();

    private MobileOrderSettings Create() => new(_host.CreateDbContext(), _dp);

    // 台北 2026-12-08 18:00 = UTC 10:00
    private static readonly DateTime EveningUtc = new(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task RotateKey_StoresHashOnly_VersionIncrements()
    {
        var key = await Create().RotateKeyAsync();
        Assert.False(string.IsNullOrWhiteSpace(key));
        Assert.Equal(1, await Create().CurrentKeyVersionAsync());

        using (var db = _host.CreateDbContext())
        {
            Assert.DoesNotContain(db.AppSettings.ToList(), s => s.Value.Contains(key));
            Assert.Equal(64, db.AppSettings.Single(s => s.Key == "MobileOrder.KeyHash").Value.Length);
        }

        await Create().RotateKeyAsync();
        Assert.Equal(2, await Create().CurrentKeyVersionAsync());
    }

    [Fact]
    public async Task VerifyKey_WrongOrOldKey_Null()
    {
        Assert.Null(await Create().VerifyKeyAsync("anything"));
        var oldKey = await Create().RotateKeyAsync();
        Assert.Equal(1, await Create().VerifyKeyAsync(oldKey));
        Assert.Null(await Create().VerifyKeyAsync("wrong"));
        Assert.Null(await Create().VerifyKeyAsync(""));
        var newKey = await Create().RotateKeyAsync();
        Assert.Null(await Create().VerifyKeyAsync(oldKey));
        Assert.Equal(2, await Create().VerifyKeyAsync(newKey));
    }

    [Fact]
    public async Task StartAccepting_OpenUntilNext0600()
    {
        await Create().RotateKeyAsync();
        await Create().StartAcceptingAsync(EveningUtc);
        Assert.True(await Create().IsAcceptingAsync(EveningUtc));
        // 隔天 06:00 台北 = 12-09 06:00 -> UTC 12-08 22:00
        var next0600Utc = new DateTime(2026, 12, 8, 22, 0, 0, DateTimeKind.Utc);
        Assert.Equal(next0600Utc, await Create().OpenUntilAsync(EveningUtc));
        Assert.True(await Create().IsAcceptingAsync(next0600Utc.AddSeconds(-1)));
        Assert.False(await Create().IsAcceptingAsync(next0600Utc));
        Assert.Null(await Create().OpenUntilAsync(next0600Utc));
    }

    [Fact]
    public async Task StartAccepting_AfterMidnight_SameDay0600()
    {
        // 台北 12/09 00:30 開始：營業日仍是 12/08，到 12/09 06:00（不是 12/10）
        await Create().RotateKeyAsync();
        var utc = new DateTime(2026, 12, 8, 16, 30, 0, DateTimeKind.Utc);
        await Create().StartAcceptingAsync(utc);
        Assert.Equal(new DateTime(2026, 12, 8, 22, 0, 0, DateTimeKind.Utc), await Create().OpenUntilAsync(utc));
    }

    [Fact]
    public async Task StopAccepting_NotAccepting()
    {
        await Create().RotateKeyAsync();
        Assert.False(await Create().IsAcceptingAsync(EveningUtc));   // 有金鑰但尚未按開始
        await Create().StartAcceptingAsync(EveningUtc);
        await Create().StopAcceptingAsync();
        Assert.False(await Create().IsAcceptingAsync(EveningUtc));
        Assert.Null(await Create().OpenUntilAsync(EveningUtc));
        await Create().StopAcceptingAsync();   // 沒開始就停止不應出錯
    }

    [Fact]
    public async Task IsAccepting_NoKey_False()
    {
        await Create().StartAcceptingAsync(EveningUtc);
        Assert.False(await Create().IsAcceptingAsync(EveningUtc));
        await Create().RotateKeyAsync();
        Assert.True(await Create().IsAcceptingAsync(EveningUtc));
    }

    [Fact]
    public void Admin_RequiresManager()
    {
        var attribute = typeof(MobileOrderAdminController).GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(attribute);
        Assert.Equal(AppRoles.Manager, attribute.Roles);
    }

    [Fact]
    public async Task RotateKey_StoresProtectedCopy_GetKeyRoundTrips()
    {
        Assert.Null(await Create().GetKeyAsync());
        var key = await Create().RotateKeyAsync();
        Assert.Equal(key, await Create().GetKeyAsync());

        using var db = _host.CreateDbContext();
        var protectedValue = db.AppSettings.Single(s => s.Key == "MobileOrder.KeyProtected").Value;
        Assert.DoesNotContain(key, protectedValue);

        // 換金鑰後取得的是新金鑰，驗證仍只靠雜湊
        var newKey = await Create().RotateKeyAsync();
        Assert.Equal(newKey, await Create().GetKeyAsync());
        Assert.Equal(2, await Create().VerifyKeyAsync(newKey));
    }

    [Fact]
    public async Task GetKey_MissingOrUndecryptable_Null()
    {
        var key = await Create().RotateKeyAsync();

        // 解密失敗（例如主機加密金鑰檔遺失，等同換了一組 DataProtection 金鑰）
        var otherKeyRing = new MobileOrderSettings(_host.CreateDbContext(), new EphemeralDataProtectionProvider());
        Assert.Null(await otherKeyRing.GetKeyAsync());

        // 舊資料：只有雜湊、沒有加密副本
        using (var db = _host.CreateDbContext())
        {
            db.AppSettings.RemoveRange(db.AppSettings.Where(s => s.Key == "MobileOrder.KeyProtected"));
            db.SaveChanges();
        }
        Assert.Null(await Create().GetKeyAsync());
        // 驗證不受影響
        Assert.Equal(1, await Create().VerifyKeyAsync(key));
    }

    private MobileOrderAdminController CreateAdmin()
    {
        var http = new DefaultHttpContext();
        http.Request.Scheme = "https";
        http.Request.Host = new HostString("shop.example");
        var db = _host.CreateDbContext();
        return new MobileOrderAdminController(new MobileOrderSettings(db, _dp), db, TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<MobileOrderAdminController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new Microsoft.AspNetCore.Mvc.ViewFeatures.TempDataDictionary(http, new OrderControllerTestHost.NullTempDataProvider())
        };
    }

    [Fact]
    public async Task RotateKey_FirstTime_RedirectsToIndex_WithQrAndMessage()
    {
        var admin = CreateAdmin();
        var redirect = Assert.IsType<RedirectToActionResult>(await admin.RotateKey());
        Assert.Equal(nameof(MobileOrderAdminController.Index), redirect.ActionName);
        Assert.Equal(1, await Create().CurrentKeyVersionAsync());
        Assert.Contains("已產生金鑰", (string)admin.TempData["Success"]!);

        // 回到主頁即可看到 QR，不需要獨立列印頁
        var model = (MobileOrderAdminViewModel)((ViewResult)await CreateAdmin().Index()).Model!;
        Assert.Contains("<svg", model.Svg);
    }

    [Fact]
    public async Task RotateKey_Replace_RedirectsToIndex_VersionPlusOne_OldQrInvalid()
    {
        var oldKey = await Create().RotateKeyAsync();
        var admin = CreateAdmin();
        var redirect = Assert.IsType<RedirectToActionResult>(await admin.RotateKey());
        Assert.Equal(nameof(MobileOrderAdminController.Index), redirect.ActionName);
        Assert.Equal(2, await Create().CurrentKeyVersionAsync());
        Assert.Null(await Create().VerifyKeyAsync(oldKey));
        Assert.Contains("舊的 QR 已失效", (string)admin.TempData["Success"]!);

        var model = (MobileOrderAdminViewModel)((ViewResult)await CreateAdmin().Index()).Model!;
        Assert.Contains("<svg", model.Svg);
        Assert.DoesNotContain(Uri.EscapeDataString(oldKey), model.Url!);
    }

    [Fact]
    public async Task Index_WithKey_ShowsQr()
    {
        var key = await Create().RotateKeyAsync();
        var model = (MobileOrderAdminViewModel)((ViewResult)await CreateAdmin().Index()).Model!;
        Assert.Equal($"https://shop.example/m?k={Uri.EscapeDataString(key)}", model.Url);
        Assert.Contains("<svg", model.Svg);
        Assert.False(model.KeyUnavailable);
    }

    [Fact]
    public async Task Index_NoKey_NoQr()
    {
        var model = (MobileOrderAdminViewModel)((ViewResult)await CreateAdmin().Index()).Model!;
        Assert.Null(model.Url);
        Assert.Null(model.Svg);
        Assert.False(model.KeyUnavailable);

        // 有雜湊但無加密副本：無法顯示
        await Create().RotateKeyAsync();
        using (var db = _host.CreateDbContext())
        {
            db.AppSettings.RemoveRange(db.AppSettings.Where(s => s.Key == "MobileOrder.KeyProtected"));
            db.SaveChanges();
        }
        model = (MobileOrderAdminViewModel)((ViewResult)await CreateAdmin().Index()).Model!;
        Assert.Null(model.Svg);
        Assert.True(model.KeyUnavailable);
    }

    [Fact]
    public void Index_IsNoStore()
    {
        var a = typeof(MobileOrderAdminController).GetMethod("Index")!.GetCustomAttribute<ResponseCacheAttribute>();
        Assert.NotNull(a);
        Assert.True(a.NoStore);
    }

    [Fact]
    public async Task Admin_StartStopAccepting_ManagerOnlyController()
    {
        await Create().RotateKeyAsync();
        await CreateAdmin().StartAccepting();
        var model = (MobileOrderAdminViewModel)((ViewResult)await CreateAdmin().Index()).Model!;
        Assert.True(model.IsAccepting);
        Assert.NotNull(model.OpenUntilTaipei);

        await CreateAdmin().StopAccepting();
        model = (MobileOrderAdminViewModel)((ViewResult)await CreateAdmin().Index()).Model!;
        Assert.False(model.IsAccepting);
        Assert.Null(model.OpenUntilTaipei);
        // 類別層級 [Authorize(Roles = Manager)]（見 Admin_RequiresManager），動作本身須驗證防偽權杖
        Assert.NotNull(typeof(MobileOrderAdminController).GetMethod("StartAccepting")!.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>());
        Assert.NotNull(typeof(MobileOrderAdminController).GetMethod("StopAccepting")!.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>());
    }

    [Fact]
    public async Task Admin_StartAccepting_NoKey_NotSaved()
    {
        // 畫面在沒有金鑰時不顯示開始受理；偽造的 POST 也不可寫入，免得之後產生金鑰時就直接開放
        var admin = CreateAdmin();
        await admin.StartAccepting();

        Assert.NotNull(admin.TempData["Error"]);
        Assert.Null(admin.TempData["Success"]);
        Assert.Null(await Create().OpenUntilAsync(DateTime.UtcNow));
    }
}
