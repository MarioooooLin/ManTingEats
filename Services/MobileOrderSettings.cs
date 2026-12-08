using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ManTingEats.Data;
using ManTingEats.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;

namespace ManTingEats.Services;

/// <summary>手機點餐設定（v44.1）：金鑰（只存 SHA-256）、店員手動「開始受理」到隔天 06:00 自動停止。存在 AppSetting 鍵值表。</summary>
public sealed class MobileOrderSettings(AppDbContext db, IDataProtectionProvider dataProtection)
{
    private const string KeyHashName = "MobileOrder.KeyHash";
    private const string KeyVersionName = "MobileOrder.KeyVersion";
    private const string OpenUntilName = "MobileOrder.OpenUntil";
    private const string KeyProtectedName = "MobileOrder.KeyProtected";

    // 加密副本只為了讓店長隨時能補印 QR；驗證仍只比對雜湊，不依賴它。
    // 提供者為必填：若誤用暫時性的，重啟後加密副本就解不開、QR 無法顯示；測試請明確傳入 EphemeralDataProtectionProvider
    private readonly IDataProtector _protector = dataProtection.CreateProtector("MobileOrder.Key");

    private static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();

    private async Task<string?> GetAsync(string name) =>
        await db.AppSettings.Where(s => s.Key == name).Select(s => s.Value).FirstOrDefaultAsync();

    private async Task SetAsync(string name, string value)
    {
        var row = await db.AppSettings.FirstOrDefaultAsync(s => s.Key == name);
        if (row is null) db.AppSettings.Add(new AppSetting { Key = name, Value = value });
        else row.Value = value;
    }

    /// <summary>產生新金鑰（16 bytes = 128-bit），舊金鑰與舊 cookie 立即失效。明文只回傳這一次，資料庫只留雜湊。</summary>
    public async Task<string> RotateKeyAsync()
    {
        var key = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(16));
        var version = await CurrentKeyVersionAsync() + 1;
        await SetAsync(KeyHashName, Hash(key));
        await SetAsync(KeyProtectedName, _protector.Protect(key));
        await SetAsync(KeyVersionName, version.ToString(CultureInfo.InvariantCulture));
        await db.SaveChangesAsync();
        return key;
    }

    /// <summary>金鑰正確回傳目前版本，否則 null。用固定時間比對，避免從回應時間猜出雜湊。</summary>
    public async Task<int?> VerifyKeyAsync(string key)
    {
        var stored = await GetAsync(KeyHashName);
        if (string.IsNullOrEmpty(stored) || string.IsNullOrEmpty(key)) return null;
        var ok = CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(stored), Encoding.ASCII.GetBytes(Hash(key)));
        return ok ? await CurrentKeyVersionAsync() : null;
    }

    /// <summary>取回目前金鑰明文（供設定頁補印 QR）。沒有加密副本或解密失敗（如主機加密金鑰檔遺失）回 null，不丟例外，由畫面提示重新產生。</summary>
    public async Task<string?> GetKeyAsync()
    {
        var protectedValue = await GetAsync(KeyProtectedName);
        if (string.IsNullOrEmpty(protectedValue)) return null;
        try { return _protector.Unprotect(protectedValue); }
        catch (CryptographicException) { return null; }
    }

    public async Task<int> CurrentKeyVersionAsync() =>
        int.TryParse(await GetAsync(KeyVersionName), CultureInfo.InvariantCulture, out var v) ? v : 0;

    public async Task<bool> HasKeyAsync() => !string.IsNullOrEmpty(await GetAsync(KeyHashName));

    /// <summary>受理中時回傳自動停止的 UTC 時間，未開始（或已過期）回傳 null；畫面依實際時間顯示，不寫死「明天」。</summary>
    public async Task<DateTime?> OpenUntilAsync(DateTime utcNow)
    {
        var raw = await GetAsync(OpenUntilName);
        if (!DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var until)) return null;
        until = until.ToUniversalTime();
        return utcNow < until ? until : null;
    }

    /// <summary>
    /// 開始受理，到下一個營業日 06:00（台北）自動停止。營業時間每天不同（週末、假日較長），
    /// 所以改由店員每天手動開始；忘了關也會在隔天 06:00 自動停止，不會整夜無人處理。
    /// </summary>
    public async Task StartAcceptingAsync(DateTime utcNow)
    {
        var until = TaipeiTime.BusinessDayStartUtc(TaipeiTime.BusinessDateOfUtc(utcNow).AddDays(1));
        await SetAsync(OpenUntilName, DateTime.SpecifyKind(until, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture));
        await db.SaveChangesAsync();
    }

    /// <summary>停止受理（太忙或打烊），之後可再按開始。</summary>
    public async Task StopAcceptingAsync()
    {
        var row = await db.AppSettings.FirstOrDefaultAsync(s => s.Key == OpenUntilName);
        if (row is null) return;
        db.AppSettings.Remove(row);
        await db.SaveChangesAsync();
    }

    /// <summary>已產生金鑰且在店員開始受理的期限內；兩者缺一，顧客端都顯示暫不受理。</summary>
    public async Task<bool> IsAcceptingAsync(DateTime utcNow) =>
        await HasKeyAsync() && await OpenUntilAsync(utcNow) is not null;
}
