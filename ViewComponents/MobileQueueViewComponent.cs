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
        return View(new MobileQueueViewModel(orders, now, openUntil,
            await DeletedTodayIdsAsync(orders), await IpBurstIdsAsync(orders)));
    }

    /// <summary>
    /// 「這支手機今天被刪過單」（v44.3，spec §4）：同手機、同營業日已有被店家刪除的點單。
    /// 營業日以卡片自己的 BusinessDate 比對：06:00 前送出、06:00 後還在佇列的卡片仍屬前一個營業日。
    /// 所有卡片一次查完，不逐張查詢。
    /// </summary>
    private async Task<IReadOnlySet<int>> DeletedTodayIdsAsync(List<MobileOrder> orders)
    {
        if (orders.Count == 0) return new HashSet<int>();
        var hashes = orders.Select(o => o.DeviceHash).Distinct().ToList();
        var dates = orders.Select(o => o.BusinessDate).Distinct().ToList();
        var deleted = (await db.MobileOrders.AsNoTracking()
                .Where(o => o.Status == MobileOrderStatus.StoreDeleted && hashes.Contains(o.DeviceHash) && dates.Contains(o.BusinessDate))
                .Select(o => new { o.DeviceHash, o.BusinessDate })
                .ToListAsync())
            .Select(d => (d.DeviceHash, d.BusinessDate.Date))
            .ToHashSet();
        return orders.Where(o => deleted.Contains((o.DeviceHash, o.BusinessDate.Date))).Select(o => o.Id).ToHashSet();
    }

    /// <summary>
    /// 「同 IP 10 分鐘內多張」（v44.3，spec §4）：與送出頻率限制（MobileOrderBuilder）同一種算法——同一個 IP 鍵、不分狀態、
    /// 視窗 (t − 10 分, t]——只要卡片落在任何一個達 3 張的視窗內就標示，所以同一波的第一張也會標，不只第 3 張。
    /// IP 為 null（取不到或 7 天後已清除）不比對，否則所有沒有 IP 的單會被當成同一來源。
    /// 一次取回卡片前後 10 分鐘內同 IP 的送出時間，在記憶體計算（每個 IP 頂多幾張，量很小）。
    /// </summary>
    private async Task<IReadOnlySet<int>> IpBurstIdsAsync(List<MobileOrder> orders)
    {
        var withIp = orders.Where(o => o.IpAddress != null).ToList();
        if (withIp.Count == 0) return new HashSet<int>();
        var window = MobileOrderLimits.IpSubmitWindow;
        var ips = withIp.Select(o => o.IpAddress!).Distinct().ToList();
        var from = withIp.Min(o => o.SubmittedAt) - window;
        var to = withIp.Max(o => o.SubmittedAt) + window;
        var nearby = await db.MobileOrders.AsNoTracking()
            .Where(o => o.IpAddress != null && ips.Contains(o.IpAddress) && o.SubmittedAt > from && o.SubmittedAt < to)
            .Select(o => new { o.Id, o.IpAddress, o.SubmittedAt })
            .ToListAsync();

        var flagged = new HashSet<int>();
        foreach (var group in nearby.GroupBy(o => o.IpAddress))
        {
            foreach (var end in group)
            {
                var inWindow = group.Where(o => o.SubmittedAt > end.SubmittedAt - window && o.SubmittedAt <= end.SubmittedAt).ToList();
                if (inWindow.Count >= MobileOrderLimits.IpBurstFlagCount) flagged.UnionWith(inWindow.Select(o => o.Id));
            }
        }
        return withIp.Where(o => flagged.Contains(o.Id)).Select(o => o.Id).ToHashSet();
    }
}

/// <param name="DeletedTodayIds">「這支手機今天被刪過單」的卡片 Id。</param>
/// <param name="IpBurstIds">「同 IP 10 分鐘內多張」的卡片 Id。</param>
public sealed record MobileQueueViewModel(IReadOnlyList<MobileOrder> Orders, DateTime NowUtc, DateTime? OpenUntilTaipei,
    IReadOnlySet<int> DeletedTodayIds, IReadOnlySet<int> IpBurstIds)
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

    /// <summary>
    /// 卡片的提醒標示（v44.3，spec §4），提醒店員確認前多看一眼；只是提醒，不擋確認。金額超過 NT$2,000 另以紅框與 ⚠ 標示（v44.1）。
    /// </summary>
    public IReadOnlyList<string> RiskFlags(MobileOrder order)
    {
        var flags = new List<string>();
        if (DeletedTodayIds.Contains(order.Id)) flags.Add("這支手機今天被刪過單");
        if (IpBurstIds.Contains(order.Id)) flags.Add("同 IP 10 分鐘內多張");
        return flags;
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
