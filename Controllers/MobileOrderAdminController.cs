using System.Security.Claims;
using ManTingEats.Data;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QRCoder;

namespace ManTingEats.Controllers;

/// <summary>手機點餐設定（v44.1）：產生／更換金鑰與 QR、開始／停止受理、封鎖名單（v44.3）。店長限定。</summary>
[Authorize(Roles = AppRoles.Manager)]
public sealed class MobileOrderAdminController(
    MobileOrderSettings settings, AppDbContext db, TimeProvider time, ILogger<MobileOrderAdminController> logger) : Controller
{
    private int CurrentEmployeeId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private static readonly TimeZoneInfo TaipeiZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");

    /// <summary>設定頁隨時顯示 QR 與網址（金鑰從加密副本取回）；含明文金鑰，所以不可被瀏覽器快取。</summary>
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Index()
    {
        var now = time.GetUtcNow().UtcDateTime;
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
            svg)
        {
            Blocks = await LoadBlocksAsync(now)
        });
    }

    /// <summary>
    /// 未到期的封鎖（v44.3）。到期的不顯示：判斷時本來就不算，留在名單上只會讓店長以為還擋著。
    /// 值只露雜湊前 8 碼，足以分辨是不是同一筆，畫面上又不會出現 IP 或手機代碼。
    /// </summary>
    private async Task<IReadOnlyList<MobileBlockListItem>> LoadBlocksAsync(DateTime now)
    {
        var rows = await db.MobileOrderBlocks.AsNoTracking()
            .Where(b => b.ExpiresAt > now)
            .OrderBy(b => b.ExpiresAt).ThenBy(b => b.Id)
            .Select(b => new { b.Id, b.Kind, b.ValueHash, b.ExpiresAt, CreatedBy = b.CreatedByEmployee!.Username })
            .ToListAsync();
        return rows.Select(b => new MobileBlockListItem(b.Id, b.Kind, b.ValueHash[..Math.Min(8, b.ValueHash.Length)],
                TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(b.ExpiresAt, DateTimeKind.Utc), TaipeiZone), b.CreatedBy))
            .ToList();
    }

    /// <summary>提早解除封鎖（v44.3）。已到期或已被別人解除時找不到那一筆，結果一樣是「沒有封鎖」，照樣回報成功。</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Unblock(int id)
    {
        // 先讀出要記錄的內容再刪：提早解除會讓被擋的人立刻能再點，事後要查得到是誰、解了哪一筆。只記雜湊前 8 碼，不記 IP
        var block = await db.MobileOrderBlocks.AsNoTracking()
            .Where(b => b.Id == id)
            .Select(b => new { b.Kind, b.ValueHash, b.ExpiresAt })
            .SingleOrDefaultAsync();
        var affected = await db.MobileOrderBlocks.Where(b => b.Id == id).ExecuteDeleteAsync();
        if (block is not null && affected > 0)
            logger.LogInformation("員工 {EmployeeId} 解除封鎖 {Kind} {HashPrefix}，原到期 {ExpiresAt:o}（UTC）",
                CurrentEmployeeId, block.Kind, block.ValueHash[..Math.Min(8, block.ValueHash.Length)], block.ExpiresAt);
        TempData["Success"] = "已解除封鎖。";
        return RedirectToAction(nameof(Index));
    }

    private (string Url, string Svg) BuildQr(string key)
    {
        var url = $"{Request.Scheme}://{Request.Host}/m?k={Uri.EscapeDataString(key)}";
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.Q);
        var svg = new SvgQRCode(data).GetGraphic(8, "#000000", "#ffffff", drawQuietZones: true, SvgQRCode.SizingMode.ViewBoxAttribute);
        return (url, svg);
    }

    /// <summary>產生／更換金鑰後直接回「手機點餐」頁，QR、列印、開始受理都在同一頁；舊 QR 與舊 cookie 立即失效。金鑰不寫日誌、不放 TempData。</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RotateKey()
    {
        var hadKey = await settings.HasKeyAsync();
        await settings.RotateKeyAsync();
        TempData["Success"] = hadKey
            ? "已產生新金鑰，請列印 QR Code 貼到各桌與櫃台；舊的 QR 已失效。"
            : "已產生金鑰，請列印 QR Code 貼到各桌與櫃台。";
        return RedirectToAction(nameof(Index));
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

    /// <summary>未到期的封鎖名單（v44.3），依到期時間先後排列。</summary>
    public IReadOnlyList<MobileBlockListItem> Blocks { get; init; } = [];
}

public sealed record MobileOrderKeyViewModel(string Url, string Svg, int KeyVersion);

/// <summary>封鎖名單一列（v44.3）：HashPrefix 為雜湊前 8 碼（不顯示 IP 或手機代碼明文），ExpiresAtTaipei 為台北時間。</summary>
public sealed record MobileBlockListItem(int Id, MobileBlockKind Kind, string HashPrefix, DateTime ExpiresAtTaipei, string CreatedBy)
{
    public string KindText => Kind == MobileBlockKind.Ip ? "IP" : "手機";
}
