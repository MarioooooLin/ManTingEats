using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace ManTingEats.Services;

/// <summary>手機 cookie 內的票（v44.1）：手機代碼、發票時的金鑰版本、到期時間（UTC）。</summary>
public sealed record MobileDeviceTicket(string DeviceId, int KeyVersion, DateTime ExpiresUtc);

/// <summary>
/// 手機 cookie 內容的保護與驗證（v44.1）。用 DataProtection 加密並簽章，顧客無法自行改手機代碼、金鑰版本或到期時間；
/// 資料庫只存手機代碼的 SHA-256（見 <see cref="Hash"/>），cookie 外洩以外的管道都拿不到明文代碼。
/// </summary>
public sealed class MobileDevice(IDataProtectionProvider dp, TimeProvider? time = null)
{
    public const string CookieName = "mte_m";

    private readonly IDataProtector _protector = dp.CreateProtector("MobileOrder.Device");
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public string Protect(MobileDeviceTicket t) =>
        _protector.Protect(string.Join('|', t.DeviceId, t.KeyVersion.ToString(CultureInfo.InvariantCulture),
            t.ExpiresUtc.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture)));

    /// <summary>竄改、格式錯誤（含別台機器或舊金鑰環產生的）或已過期都回 null，不丟例外：顧客端只需要顯示「已失效」。</summary>
    public MobileDeviceTicket? Unprotect(string? cookie)
    {
        if (string.IsNullOrEmpty(cookie)) return null;
        string plain;
        try { plain = _protector.Unprotect(cookie); }
        catch (CryptographicException) { return null; }

        var parts = plain.Split('|');
        if (parts.Length != 3
            || parts[0].Length == 0
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var version)
            || !long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            || ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks)
            return null;

        var expires = new DateTime(ticks, DateTimeKind.Utc);
        return expires <= _time.GetUtcNow().UtcDateTime ? null : new MobileDeviceTicket(parts[0], version, expires);
    }

    /// <summary>手機代碼的 SHA-256（小寫 hex），資料庫只存這個。</summary>
    public static string Hash(string deviceId) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(deviceId))).ToLowerInvariant();
}
