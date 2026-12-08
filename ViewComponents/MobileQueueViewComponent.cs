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
            // 加點卡片要標示「加點 #N」（原單單號）
            .Include(o => o.TargetOrder)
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

    /// <summary>卡片倒數剩幾分鐘內變紅（v44.2，spec §4）。全站提醒腳本有同一個常數，兩邊要一起改。</summary>
    public static readonly TimeSpan UrgentWithin = TimeSpan.FromMinutes(3);

    /// <summary>逾時時間輸出給前端的 UTC ISO 字串；DB 取回的 Kind 可能是 Unspecified，明確標成 UTC 才不會被瀏覽器當本地時間。</summary>
    public static string ExpiresAtIso(MobileOrder order) =>
        DateTime.SpecifyKind(order.ExpiresAt, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'");

    /// <summary>卡片倒數文字：進位到分鐘（剩 2 分 10 秒顯示「剩 3 分」），已到期顯示「即將逾時」。</summary>
    public static string RemainingText(MobileOrder order, DateTime nowUtc)
    {
        var minutes = (int)Math.Ceiling((order.ExpiresAt - nowUtc).TotalMinutes);
        return minutes <= 0 ? "即將逾時" : $"剩 {minutes} 分";
    }

    public static bool IsUrgent(MobileOrder order, DateTime nowUtc) => order.ExpiresAt - nowUtc <= UrgentWithin;

    /// <summary>
    /// 加點的原單已不能併入時的卡片標示（v44.2，spec §5 第 4 點），此時卡片改提供「改開新單」；可併入（或不是加點）回 null。
    /// 以目標單目前的狀態判斷，不依賴確認失敗的錯誤訊息（Ruling 2）：店員不必先按一次確認失敗才看得到。
    /// </summary>
    public static string? TargetClosedText(MobileOrder order) => order.TargetOrder switch
    {
        null => null,
        { Status: OrderStatus.Completed } => "原單已結帳",
        { Status: OrderStatus.Voided } => "原單已作廢",
        // 送出時已驗證內用；非內用只會是資料異常，一樣不能併入
        { Channel: not OrderChannel.DineIn } => "原單無法加點",
        _ => null
    };
}
