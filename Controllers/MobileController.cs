using ManTingEats.Data;
using ManTingEats.Models;
using ManTingEats.Models.Commands;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Security.Cryptography;

namespace ManTingEats.Controllers;

/// <summary>
/// 顧客手機點餐入口（v44.1）。整個 Controller 匿名（全站預設需登入，見 Program.cs FallbackPolicy），
/// 因此每個新增的 action 都必須同步列入 AccountPermissionTests 的匿名白名單。
/// 注意：不記錄金鑰或 k 參數到日誌。
/// </summary>
[AllowAnonymous]
[Route("m")]
public sealed class MobileController(
    MobileOrderSettings settings,
    MobileDevice device,
    TimeProvider time,
    IWebHostEnvironment env,
    MobileOrderBuilder orderBuilder,
    AppDbContext db) : Controller
{
    public const string InvalidMessage = "QR Code 已失效，請重新掃描店內 QR Code";
    public const string ClosedMessage = "目前不受理手機點餐，請到櫃台點餐";

    /// <summary>取件代碼撞到唯一索引（兩人同時抽到同一組）時最多重取的次數。</summary>
    private const int MaxSubmitAttempts = 3;

    [HttpGet("")]
    public async Task<IActionResult> Index(string? k)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var current = device.Unprotect(Request.Cookies[MobileDevice.CookieName]);

        if (k is not null)
        {
            var version = await settings.VerifyKeyAsync(k);
            if (version is null) return Invalid(InvalidMessage);

            // 同一支手機重掃同版本 QR 時沿用原票（手機代碼不變，已送出的點單上限才算得準）；否則發新票
            var ticket = current is { } c && c.KeyVersion == version
                ? c
                : new MobileDeviceTicket(
                    WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(16)),
                    version.Value,
                    TaipeiTime.BusinessDayStartUtc(TaipeiTime.BusinessDateOfUtc(now).AddDays(1)));

            Response.Cookies.Append(MobileDevice.CookieName, device.Protect(ticket), new CookieOptions
            {
                HttpOnly = true,
                // 與 Program.cs 的 cookieSecurePolicy 一致：正式環境一律 Secure，本機開發跟著請求走（http://localhost）
                Secure = !env.IsDevelopment() || Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                Path = "/m",
                Expires = new DateTimeOffset(DateTime.SpecifyKind(ticket.ExpiresUtc, DateTimeKind.Utc))
            });
            // 303 導向去掉 k：金鑰在網址上只出現一次
            Response.Headers.Location = "/m";
            return StatusCode(StatusCodes.Status303SeeOther);
        }

        var (_, failure) = await RequireTicketAsync(now, requireAccepting: true);
        if (failure is not null) return failure;

        return View("Menu", await LoadMenuAsync(now, null));
    }

    /// <summary>
    /// 顧客送出點單。每次送出都重驗 cookie 與受理狀態：顧客可能開著舊頁面，期間店長已暫停或換了金鑰。
    /// 失敗時重新顯示點餐頁並帶錯誤訊息；購物車存在顧客手機的 localStorage，不會因此消失。
    /// </summary>
    [HttpPost("Submit")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Submit(MobileSubmitCommand? cmd)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var (ticket, failure) = await RequireTicketAsync(now, requireAccepting: true);
        if (failure is not null) return failure;

        // 先清掉逾時單，待確認上限才不會被已逾時的單卡住
        await MobileOrderExpiry.ExpireDueAsync(db, now);

        if (cmd is null || !ModelState.IsValid)
            return View("Menu", await LoadMenuAsync(now, "送出內容有誤，請重新整理頁面後再試"));

        var deviceHash = MobileDevice.Hash(ticket!.DeviceId);
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();

        for (var attempt = 1; ; attempt++)
        {
            var (order, error) = await orderBuilder.BuildAsync(cmd, deviceHash, ip, ticket.KeyVersion, now);
            if (order is null) return View("Menu", await LoadMenuAsync(now, error));

            db.MobileOrders.Add(order);
            try
            {
                await db.SaveChangesAsync();
                return RedirectToAction(nameof(Order), new { id = order.Id });
            }
            // 只有外帶單有取件代碼，才可能是代碼衝突；其他失敗（或重試用盡）照常往外丟，不吞錯誤
            catch (DbUpdateException) when (order.PickupCode is not null && attempt < MaxSubmitAttempts)
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    /// <summary>
    /// 點單狀態頁。只有送出該單的手機（手機代碼雜湊相同）看得到，別人猜 id 也只會得到 404；
    /// 暫停受理時仍可查看，顧客要能看到自己的單被怎麼處理。
    /// </summary>
    [HttpGet("Order/{id:int}")]
    public async Task<IActionResult> Order(int id)
    {
        var (o, failure) = await LoadOwnOrderAsync(id);
        if (failure is not null) return failure;
        return o is null ? NotFound() : View("Status", o);
    }

    /// <summary>狀態頁每 5 秒輪詢；dailyNumber 只有確認後才有，isPaid 供之後加點／已結帳顯示判斷。</summary>
    [HttpGet("Order/{id:int}/State")]
    public async Task<IActionResult> State(int id)
    {
        var (o, failure) = await LoadOwnOrderAsync(id);
        if (failure is not null) return failure;
        if (o is null) return NotFound();
        return Json(new
        {
            status = o.Status.ToString().ToLowerInvariant(),
            dailyNumber = o.Status == MobileOrderStatus.Confirmed ? o.ResultOrder?.DailyNumber : null,
            pickupCode = o.PickupCode,
            isPaid = o.ResultOrder?.Status == OrderStatus.Completed
        });
    }

    /// <summary>顧客取消待確認的點單。條件式更新確保只有 Pending 能被取消（店員同時確認時不會被蓋掉）。</summary>
    [HttpPost("Order/{id:int}/Cancel")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id)
    {
        var (o, failure) = await LoadOwnOrderAsync(id);
        if (failure is not null) return failure;
        if (o is null) return NotFound();

        // LoadOwnOrderAsync 已先清逾時單，逾時的這裡條件不符，維持 Expired
        await db.MobileOrders
            .Where(x => x.Id == id && x.Status == MobileOrderStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, MobileOrderStatus.CustomerCancelled));
        return RedirectToAction(nameof(Order), new { id });
    }

    /// <summary>驗票、清逾時單，再取出「這支手機送出的」點單；不是自己的一律當不存在。</summary>
    private async Task<(MobileOrder? Order, IActionResult? Failure)> LoadOwnOrderAsync(int id)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var (ticket, failure) = await RequireTicketAsync(now, requireAccepting: false);
        if (failure is not null) return (null, failure);

        await MobileOrderExpiry.ExpireDueAsync(db, now);
        var hash = MobileDevice.Hash(ticket!.DeviceId);
        var order = await db.MobileOrders.AsNoTracking()
            .Include(o => o.ResultOrder)
            .FirstOrDefaultAsync(o => o.Id == id && o.DeviceHash == hash);
        return (order, null);
    }


    /// <summary>驗證 cookie 票（含金鑰版本）與受理狀態；失敗時回傳要顯示的頁面。</summary>
    private async Task<(MobileDeviceTicket? Ticket, ViewResult? Failure)> RequireTicketAsync(DateTime now, bool requireAccepting)
    {
        var current = device.Unprotect(Request.Cookies[MobileDevice.CookieName]);
        if (current is null || current.KeyVersion != await settings.CurrentKeyVersionAsync())
            return (null, Invalid(InvalidMessage));
        if (requireAccepting && !await settings.IsAcceptingAsync(now))
            return (null, Invalid(ClosedMessage));
        return (current, null);
    }

    /// <summary>顧客點餐頁資料：啟用的分類與品項、啟用的加料、快選備註（含共用）。沒有品項的分類不顯示。</summary>
    private async Task<MobileMenuViewModel> LoadMenuAsync(DateTime now, string? error)
    {
        var categories = await db.MenuCategories.AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Id)
            .Select(c => new MobileMenuCategory(c.Id, c.Name,
                db.MenuItems.Where(m => m.CategoryId == c.Id && m.IsActive)
                    .OrderBy(m => m.SortOrder).ThenBy(m => m.Id)
                    .Select(m => new MobileMenuItem(m.Id, m.Name, m.Price, m.SupportsAddOns, m.SupportsSpiceLevel))
                    .ToList()))
            .ToListAsync();

        var addOns = await db.AddOns.AsNoTracking()
            .Where(a => a.IsActive)
            .OrderBy(a => a.Id)
            .Select(a => new MobileMenuAddOn(a.Id, a.Name, a.Price))
            .ToListAsync();

        var quickNotes = await db.QuickNotes.AsNoTracking()
            .OrderBy(q => q.SortOrder).ThenBy(q => q.Id)
            .Select(q => new MobileMenuQuickNote(q.Id, q.Text, q.CategoryId))
            .ToListAsync();

        return new MobileMenuViewModel
        {
            Categories = categories.Where(c => c.Items.Count > 0).ToList(),
            AddOns = addOns,
            QuickNotes = quickNotes,
            BusinessDate = TaipeiTime.BusinessDateOfUtc(now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Error = error,
        };
    }

    private ViewResult Invalid(string message) => View("Invalid", message);
}
