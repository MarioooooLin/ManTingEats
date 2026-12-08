using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QRCoder;

namespace ManTingEats.Controllers;

/// <summary>手機點餐設定（v44.1）：產生／更換金鑰與 QR、開始／停止受理。店長限定。</summary>
[Authorize(Roles = AppRoles.Manager)]
public sealed class MobileOrderAdminController(MobileOrderSettings settings) : Controller
{
    /// <summary>設定頁隨時顯示 QR 與網址（金鑰從加密副本取回）；含明文金鑰，所以不可被瀏覽器快取。</summary>
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Index()
    {
        var now = DateTime.UtcNow;
        var hasKey = await settings.HasKeyAsync();
        var key = hasKey ? await settings.GetKeyAsync() : null;
        var (url, svg) = key is null ? (null, null) : BuildQr(key);
        return View(new MobileOrderAdminViewModel(
            hasKey,
            await settings.CurrentKeyVersionAsync(),
            await settings.OpenUntilAsync(now) is { } until
                ? TimeZoneInfo.ConvertTimeFromUtc(until, TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei"))
                : null,
            await settings.IsAcceptingAsync(now),
            url,
            svg));
    }

    private (string Url, string Svg) BuildQr(string key)
    {
        var url = $"{Request.Scheme}://{Request.Host}/m?k={Uri.EscapeDataString(key)}";
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.Q);
        var svg = new SvgQRCode(data).GetGraphic(8, "#000000", "#ffffff", drawQuietZones: true, SvgQRCode.SizingMode.ViewBoxAttribute);
        return (url, svg);
    }

    /// <summary>換金鑰並顯示新 QR；舊 QR 與舊 cookie 立即失效。金鑰不寫日誌。</summary>
    [HttpPost, ValidateAntiForgeryToken]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> RotateKey()
    {
        var (url, svg) = BuildQr(await settings.RotateKeyAsync());
        return View("Key", new MobileOrderKeyViewModel(url, svg, await settings.CurrentKeyVersionAsync()));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> StartAccepting()
    {
        // 畫面在沒有金鑰時不顯示開始受理；擋下偽造的請求，免得產生金鑰當下就已是受理中
        if (!await settings.HasKeyAsync())
        {
            TempData["Error"] = "請先產生金鑰，再開始受理。";
            return RedirectToAction(nameof(Index));
        }
        await settings.StartAcceptingAsync(DateTime.UtcNow);
        TempData["Success"] = "已開始受理手機點餐，到下一個 06:00 自動停止。";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> StopAccepting()
    {
        await settings.StopAcceptingAsync();
        TempData["Success"] = "已停止受理手機點餐。";
        return RedirectToAction(nameof(Index));
    }
}

public sealed record MobileOrderAdminViewModel(bool HasKey, int KeyVersion, DateTime? OpenUntilTaipei, bool IsAccepting, string? Url = null, string? Svg = null)
{
    /// <summary>已有金鑰但取不回明文（舊資料或加密金鑰遺失），無法顯示 QR。</summary>
    public bool KeyUnavailable => HasKey && Svg is null;
}

public sealed record MobileOrderKeyViewModel(string Url, string Svg, int KeyVersion);
