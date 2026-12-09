using ManTingEats.Data;
using ManTingEats.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace ManTingEats.Services;

/// <summary>
/// 手機點單逾時處理（v44.1）。不開背景服務：誰先來看（狀態查詢、送出、佇列、提醒）就順手把逾時的待確認單改成 Expired。
/// 逾時時間在送出時已算成 UTC 的 ExpiresAt，所以跨營業日（06:00）也只看絕對時間，不受營業日切換影響。
/// </summary>
public static class MobileOrderExpiry
{
    /// <summary>7 天清除的最短間隔（Ruling 11）：提醒每 10 秒輪詢，不必每次都跑全表 UPDATE/DELETE，延遲 1 小時清除無妨。</summary>
    internal static readonly TimeSpan PurgeInterval = TimeSpan.FromHours(1);

    // 程序共用的節流狀態；多台主機或重啟各自計算，最多多清幾次，無害
    private static readonly PurgeThrottle SharedThrottle = new();

    /// <summary>
    /// 把 Pending 且 ExpiresAt &lt;= utcNow 的點單改為 Expired，回傳受影響張數。
    /// 同時做 7 天清除（v44.3，spec §7）：同樣沒有背景服務，搭逾時的呼叫時機最不會漏，但節流為至多每小時一次。
    /// logger 取自 DbContext 所用的 ILoggerFactory（即應用程式的），不必改動各呼叫端的建構。
    /// </summary>
    public static Task<int> ExpireDueAsync(AppDbContext db, DateTime utcNow) =>
        ExpireDueAsync(db, utcNow, SharedThrottle, db.GetService<ILoggerFactory>().CreateLogger(typeof(MobileOrderExpiry)));

    /// <summary>可指定節流狀態與 logger 的版本：測試用獨立的節流狀態，才不會被其他平行測試用掉額度。</summary>
    internal static async Task<int> ExpireDueAsync(AppDbContext db, DateTime utcNow, PurgeThrottle throttle, ILogger logger)
    {
        // 逾時不包 try：失敗就該讓呼叫端知道，否則逾時單會留在佇列與上限計算裡
        var expired = await db.MobileOrders
            .Where(o => o.Status == MobileOrderStatus.Pending && o.ExpiresAt <= utcNow)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, MobileOrderStatus.Expired));

        if (throttle.TryBegin(utcNow))
        {
            var purged = false;
            try
            {
                await PurgeOldIpAsync(db, utcNow);
                purged = true;
            }
            catch (Exception ex)
            {
                // Ruling 12：清除是背景維護，失敗不該讓佇列、提醒、狀態頁顯示錯誤；記 Warning 並在下次呼叫重試
                logger.LogWarning(ex, "手機點單 IP 7 天清除失敗，下次呼叫時重試");
            }
            finally
            {
                throttle.End(utcNow, purged);
            }
        }
        return expired;
    }

    /// <summary>
    /// 清空送出超過 7 天的點單 IP，並刪除到期超過 7 天的封鎖紀錄（Ruling 10）。
    /// IP 只用於 10 分鐘頻率限制、同 IP 標示與 1 小時封鎖，7 天後已無用途，留著只增加外洩風險。
    /// </summary>
    private static async Task PurgeOldIpAsync(AppDbContext db, DateTime utcNow)
    {
        var cutoff = utcNow - MobileOrderLimits.IpRetention;
        await db.MobileOrders
            .Where(o => o.IpAddress != null && o.SubmittedAt < cutoff)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.IpAddress, (string?)null));
        await db.MobileOrderBlocks.Where(b => b.ExpiresAt < cutoff).ExecuteDeleteAsync();
    }

    /// <summary>
    /// 清除節流：上次成功清除後 PurgeInterval 內不再清除；同時只讓一個請求執行，並行的輪詢不會重複跑。
    /// 只在成功後記時間，失敗的話下一次呼叫就重試。以呼叫端傳入的 utcNow 判斷（與逾時同一個時鐘，測試可控制）。
    /// </summary>
    internal sealed class PurgeThrottle
    {
        private readonly Lock _gate = new();
        private DateTime? _lastPurgedAt;
        private bool _running;

        public bool TryBegin(DateTime utcNow)
        {
            lock (_gate)
            {
                // 時間倒退（主機校時）時不跳過，免得清除停擺到時鐘追上
                if (_running || (_lastPurgedAt is { } last && utcNow >= last && utcNow - last < PurgeInterval)) return false;
                _running = true;
                return true;
            }
        }

        public void End(DateTime utcNow, bool succeeded)
        {
            lock (_gate)
            {
                _running = false;
                if (succeeded) _lastPurgedAt = utcNow;
            }
        }
    }
}
