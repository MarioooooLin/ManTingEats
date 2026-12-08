using ManTingEats.Data;
using ManTingEats.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace ManTingEats.Services;

/// <summary>
/// 手機點單逾時處理（v44.1）。不開背景服務：誰先來看（狀態查詢、送出、佇列、提醒）就順手把逾時的待確認單改成 Expired。
/// 逾時時間在送出時已算成 UTC 的 ExpiresAt，所以跨營業日（06:00）也只看絕對時間，不受營業日切換影響。
/// </summary>
public static class MobileOrderExpiry
{
    /// <summary>把 Pending 且 ExpiresAt &lt;= utcNow 的點單改為 Expired，回傳受影響張數。</summary>
    public static Task<int> ExpireDueAsync(AppDbContext db, DateTime utcNow) =>
        db.MobileOrders
            .Where(o => o.Status == MobileOrderStatus.Pending && o.ExpiresAt <= utcNow)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, MobileOrderStatus.Expired));
}
