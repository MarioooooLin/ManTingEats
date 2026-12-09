using System.Security.Cryptography;
using System.Text;
using ManTingEats.Data;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace ManTingEats.Services;

/// <summary>
/// 手機點餐封鎖名單（v44.3，spec §6）：店員刪單時可封鎖該手機（到營業日結束）與 IP（1 小時）。
/// 比照 MobileOrderExpiry 不開背景服務：到期的封鎖不刪，判斷時只看 ExpiresAt 是否已過，到期就等於自動解除。
/// 名單只存雜湊（手機代碼與 IP 都不存明文）：手機代碼不可還原；IP 雜湊只避免畫面與名單直接露出明文（IPv4 可被暴力還原）。
/// </summary>
public static class MobileOrderBlocks
{
    /// <summary>
    /// 封鎖 IP 只擋 1 小時：電信業者常讓多支手機共用對外 IP，擋太久會誤傷同一基地台的其他客人。
    /// </summary>
    public static readonly TimeSpan IpBlockDuration = TimeSpan.FromHours(1);

    /// <summary>封鎖手機到下一個營業日切換（06:00）：手機 cookie 也在那時失效，之後本來就是新的手機代碼。</summary>
    public static DateTime DeviceBlockUntil(DateTime utcNow) =>
        TaipeiTime.BusinessDayStartUtc(TaipeiTime.BusinessDateOfUtc(utcNow).AddDays(1));

    /// <summary>
    /// IP 封鎖值：SHA-256(MobileIp.Normalize 的鍵)，小寫 hex。用正規化鍵而非原始位址，IPv6 同 /64、IPv4-mapped 才會與頻率限制一樣視為同一來源。
    /// </summary>
    public static string IpHash(string ipKey) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ipKey))).ToLowerInvariant();

    /// <summary>
    /// 新增或延長封鎖（呼叫端負責 SaveChanges）。同一個值已有紀錄（含已到期的）時更新那一筆，不重複新增：
    /// 名單不會因同一支手機被刪多次而出現好幾列，解除時也只要按一次。到期時間取較晚者，不會因再次封鎖反而縮短。
    /// </summary>
    public static async Task BlockAsync(AppDbContext db, MobileBlockKind kind, string valueHash, DateTime expiresAt, int employeeId, DateTime utcNow)
    {
        var existing = await db.MobileOrderBlocks.FirstOrDefaultAsync(b => b.Kind == kind && b.ValueHash == valueHash);
        if (existing is null)
        {
            db.MobileOrderBlocks.Add(new MobileOrderBlock
            {
                Kind = kind, ValueHash = valueHash, ExpiresAt = expiresAt, CreatedByEmployeeId = employeeId, CreatedAt = utcNow
            });
            return;
        }

        // 已到期的舊紀錄視同新封鎖；仍有效時保留較晚的到期時間。建立者記最後一次封鎖的人，名單上看得到是誰剛擋的
        existing.ExpiresAt = existing.ExpiresAt > utcNow && existing.ExpiresAt > expiresAt ? existing.ExpiresAt : expiresAt;
        existing.CreatedByEmployeeId = employeeId;
        existing.CreatedAt = utcNow;
    }

    /// <summary>
    /// 這支手機或這個來源 IP 是否有未到期的封鎖。ipKey 為 MobileIp.Normalize 的結果；空字串（取不到來源）不比對 IP，
    /// 否則所有取不到 IP 的連線會被當成同一來源一起擋。
    /// </summary>
    public static Task<bool> IsBlockedAsync(AppDbContext db, string deviceHash, string ipKey, DateTime utcNow)
    {
        var ipHash = ipKey.Length == 0 ? null : IpHash(ipKey);
        return db.MobileOrderBlocks.AnyAsync(b => b.ExpiresAt > utcNow
            && ((b.Kind == MobileBlockKind.Device && b.ValueHash == deviceHash)
                || (ipHash != null && b.Kind == MobileBlockKind.Ip && b.ValueHash == ipHash)));
    }
}
