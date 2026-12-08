using ManTingEats.Data;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ManTingEats.ViewComponents;

/// <summary>
/// 點餐頁的手機點單佇列（v44.1）。用 ViewComponent 自己查資料，不必改動 OrderController 與其測試的建構。
/// 依送出時間由舊到新排，先送的先處理。
/// </summary>
public sealed class MobileQueueViewComponent(AppDbContext db, MobileOrderSettings settings, TimeProvider time) : ViewComponent
{
    private static readonly TimeZoneInfo TaipeiZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");

    public async Task<IViewComponentResult> InvokeAsync()
    {
        // 還沒產生金鑰＝手機點餐尚未上線（v44.1 部署後的狀態），整個區塊不顯示，免得店員誤以為已開放
        if (!await settings.HasKeyAsync()) return Content(string.Empty);

        var now = time.GetUtcNow().UtcDateTime;
        await MobileOrderExpiry.ExpireDueAsync(db, now);
        var orders = await db.MobileOrders
            .AsNoTracking()
            .Include(o => o.Items).ThenInclude(i => i.AddOns)
            .Where(o => o.Status == MobileOrderStatus.Pending)
            .OrderBy(o => o.SubmittedAt)
            .ToListAsync();
        var until = await settings.OpenUntilAsync(now);
        var openUntil = until is { } u ? TimeZoneInfo.ConvertTimeFromUtc(u, TaipeiZone) : (DateTime?)null;
        return View(new MobileQueueViewModel(orders, now, openUntil));
    }
}

public sealed record MobileQueueViewModel(IReadOnlyList<MobileOrder> Orders, DateTime NowUtc, DateTime? OpenUntilTaipei)
{
    public bool IsOpen => OpenUntilTaipei is not null;

    /// <summary>狀態標籤文字：受理中（到 MM/dd HH:mm 自動停止）／未開始受理。</summary>
    public string StatusText => IsOpen
        ? $"受理中（到 {OpenUntilTaipei!.Value:MM/dd HH:mm} 自動停止）"
        : "未開始受理";
}
