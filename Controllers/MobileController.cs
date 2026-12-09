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
    public const string BlockedMessage = "目前無法受理手機點餐，請洽櫃台";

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
    /// 加點頁（v44.2）：從狀態頁的「加點」按鈕進來，與點餐頁相同，但送出時併入原單、可勾「這次要打包帶走」。
    /// 原單不屬於這支手機、已結帳或不是內用時，改顯示一般點餐頁並說明，客人可以直接點新的一張。
    /// </summary>
    [HttpGet("AddOn/{orderId:int}")]
    public async Task<IActionResult> AddOn(int orderId)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var (ticket, failure) = await RequireTicketAsync(now, requireAccepting: true);
        if (failure is not null) return failure;

        var deviceHash = MobileDevice.Hash(ticket!.DeviceId);
        var dailyNumber = await orderBuilder.AddOnTargetNumberAsync(orderId, deviceHash);
        return dailyNumber is null
            ? View("Menu", await LoadMenuAsync(now, MobileOrderBuilder.AddOnNotAllowedMessage))
            : View("Menu", await LoadMenuAsync(now, null, (orderId, dailyNumber.Value, await AddOnReturnMobileOrderIdAsync(orderId, deviceHash))));
    }

    /// <summary>
    /// 加點頁「回到我的單」的目的地：這支手機併入該訂單的手機點單中最早的一張（原本那張，有加點按鈕並持續顯示結帳狀態）。
    /// 呼叫端已用 AddOnTargetNumberAsync 驗證過一定存在。
    /// </summary>
    private Task<int> AddOnReturnMobileOrderIdAsync(int orderId, string deviceHash) =>
        db.MobileOrders.AsNoTracking()
            .Where(m => m.ResultOrderId == orderId && m.DeviceHash == deviceHash && m.Status == MobileOrderStatus.Confirmed)
            .OrderBy(m => m.Id)
            .Select(m => m.Id)
            .FirstAsync();

    /// <summary>
    /// 顧客送出點單（含加點）。每次送出都重驗 cookie 與受理狀態：顧客可能開著舊頁面，期間店員已停止受理或店長換了金鑰。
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
        // 存正規化鍵而非原始位址：IP 只用於頻率限制與封鎖（spec §7），IPv6 同 /64 要在資料庫直接合併計算
        var ipKey = MobileIp.Normalize(HttpContext.Connection.RemoteIpAddress);
        var ip = ipKey.Length == 0 ? null : ipKey;

        for (var attempt = 1; ; attempt++)
        {
            var (order, error) = await orderBuilder.BuildAsync(cmd, deviceHash, ip, ticket.KeyVersion, now);
            if (order is null)
            {
                // 加點送出失敗（如備註太長）時留在加點頁，客人改完可以再送；原單已不能加點時才退回一般點餐頁
                var addOnNumber = cmd.TargetOrderId is { } t ? await orderBuilder.AddOnTargetNumberAsync(t, deviceHash) : null;
                return View("Menu", await LoadMenuAsync(now, error,
                    addOnNumber is { } n ? (cmd.TargetOrderId!.Value, n, await AddOnReturnMobileOrderIdAsync(cmd.TargetOrderId!.Value, deviceHash)) : null));
            }

            db.MobileOrders.Add(order);
            try
            {
                await db.SaveChangesAsync();
                // 帶一次性標記：狀態頁只在剛送出後第一次載入時清購物車；狀態頁也是加點入口，從加點頁返回時不能清掉客人正在挑的品項
                return RedirectToAction(nameof(Order), new { id = order.Id, submitted = 1 });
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
    /// 停止受理時仍可查看，顧客要能看到自己的單被怎麼處理。
    /// </summary>
    [HttpGet("Order/{id:int}")]
    public async Task<IActionResult> Order(int id)
    {
        var (o, failure) = await LoadOwnOrderAsync(id);
        if (failure is not null) return failure;
        return o is null ? NotFound() : View("Status", o);
    }

    /// <summary>
    /// 狀態頁每 5 秒輪詢；dailyNumber 只有確認後才有。isPaid／canReorder／keepPolling 與頁面繪製用同一組規則（MobileOrder），
    /// keepPolling 變成 false 時頁面重載一次顯示「已結帳」或其他終態。
    /// </summary>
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
            isPaid = o.IsPaid,
            isVoided = o.IsVoided,
            canReorder = o.CanReorder,
            keepPolling = o.KeepsPolling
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


    /// <summary>
    /// 驗證 cookie 票（含金鑰版本）、封鎖與受理狀態；失敗時回傳要顯示的頁面。
    /// 封鎖（v44.3）放在這裡，點餐頁、送出、狀態頁與輪詢都一起擋；輪詢拿到的不是 JSON，狀態頁會重載並顯示同一句文案。
    /// 封鎖先於受理狀態判斷：被擋的客人看到「請洽櫃台」，不會以為等店家開始受理就能點。
    /// </summary>
    private async Task<(MobileDeviceTicket? Ticket, ViewResult? Failure)> RequireTicketAsync(DateTime now, bool requireAccepting)
    {
        var current = device.Unprotect(Request.Cookies[MobileDevice.CookieName]);
        if (current is null || current.KeyVersion != await settings.CurrentKeyVersionAsync())
            return (null, Invalid(InvalidMessage));
        if (await MobileOrderBlocks.IsBlockedAsync(db, MobileDevice.Hash(current.DeviceId),
                MobileIp.Normalize(HttpContext.Connection.RemoteIpAddress), now))
            return (null, Invalid(BlockedMessage));
        if (requireAccepting && !await settings.IsAcceptingAsync(now))
            return (null, Invalid(ClosedMessage));
        return (current, null);
    }

    /// <summary>
    /// 顧客點餐頁資料：啟用的分類與品項、啟用的加料、快選備註（含共用）。沒有品項的分類不顯示。
    /// addOn 有值時為加點模式（原單 Id、單號與「回到我的單」的手機點單 Id，呼叫端須已驗證）。
    /// </summary>
    private async Task<MobileMenuViewModel> LoadMenuAsync(DateTime now, string? error, (int OrderId, int DailyNumber, int ReturnMobileOrderId)? addOn = null)
    {
        var categories = await db.MenuCategories.AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Id)
            .Select(c => new MobileMenuCategory(c.Id, c.Name,
                db.MenuItems.Where(m => m.CategoryId == c.Id && m.IsActive)
                    .OrderBy(m => m.SortOrder).ThenBy(m => m.Id)
                    .Select(m => new MobileMenuItem(m.Id, m.Name, m.Price, m.SupportsAddOns, m.SupportsSpiceLevel, m.DineInOnly))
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
            AddOnTargetOrderId = addOn?.OrderId,
            AddOnDailyNumber = addOn?.DailyNumber,
            AddOnReturnMobileOrderId = addOn?.ReturnMobileOrderId,
        };
    }

    private ViewResult Invalid(string message) => View("Invalid", message);
}
