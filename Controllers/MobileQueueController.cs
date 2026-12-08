using System.Security.Claims;
using ManTingEats.Data;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ManTingEats.Controllers;

/// <summary>
/// iPad 手機點單佇列（v44.1）：提醒張數、確認並出單、刪除、開始／停止受理。
/// 任何登入的店員都能操作（含停止受理），因為太忙時要能立刻停止，不必等店長。
/// </summary>
[Authorize]
public sealed class MobileQueueController(
    AppDbContext db, MobileOrderConfirmer confirmer, MobileOrderSettings settings, TimeProvider time) : Controller
{
    private int CurrentEmployeeId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    /// <summary>手機不接印表機：確認後不自動出單，改提示到 iPad 按「確認訂單」（與 OrderController.AddItems 一致）。</summary>
    private bool IsPhoneRequest => PrintDevice.IsPhone(Request.Headers.UserAgent);

    /// <summary>全站提醒每 10 秒輪詢；先處理逾時，逾時的單才不會被算進張數。</summary>
    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Count()
    {
        await MobileOrderExpiry.ExpireDueAsync(db, time.GetUtcNow().UtcDateTime);
        var count = await db.MobileOrders.CountAsync(o => o.Status == MobileOrderStatus.Pending);
        return Json(new { count });
    }

    /// <summary>
    /// 點餐頁佇列區的部分更新（v44.2）：張數變動時前端抓這段 HTML 取代 #mobile-queue，不整頁重載，
    /// 提示音（只存在頁面記憶體）才不會因新單進來而消失。
    /// </summary>
    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult Queue() => ViewComponent("MobileQueue");

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Confirm(int id) =>
        AfterConfirm(await confirmer.ConfirmAsync(id, CurrentEmployeeId, time.GetUtcNow().UtcDateTime));

    /// <summary>加點的原單已結帳或作廢時改開新的一張內用單（v44.2）；成功後的導向與自動出單比照一般新單。</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmAsNew(int id) =>
        AfterConfirm(await confirmer.ConfirmAsNewAsync(id, CurrentEmployeeId, time.GetUtcNow().UtcDateTime));

    private IActionResult AfterConfirm(ConfirmResult result)
    {
        if (!result.Success)
        {
            TempData["Error"] = result.Error;
            return RedirectToAction("Index", "Order", null, "mobile-queue");
        }

        if (IsPhoneRequest)
        {
            TempData["Success"] = "已確認，請到 iPad 按「確認訂單」出單。";
        }
        else
        {
            // 由訂單頁自動送出「確認訂單」出單（沿用 v14 流程）；外帶出單後自動開結帳也沿用 MarkPrinted
            TempData["AutoPrint"] = true;
        }
        return RedirectToAction("Details", "Order", new { id = result.OrderId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        // 條件式更新：只有仍是待確認的才能刪，避免蓋掉剛被另一台 iPad 確認的單
        var employeeId = CurrentEmployeeId;
        var affected = await db.MobileOrders
            .Where(o => o.Id == id && o.Status == MobileOrderStatus.Pending)
            .ExecuteUpdateAsync(s => s
                .SetProperty(o => o.Status, MobileOrderStatus.StoreDeleted)
                .SetProperty(o => o.DeletedByEmployeeId, employeeId));
        if (affected == 0) TempData["Error"] = MobileOrderConfirmer.AlreadyHandledMessage;
        return RedirectToAction("Index", "Order", null, "mobile-queue");
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> StartAccepting()
    {
        // 沒有金鑰時佇列不顯示、按鈕也不存在；擋下偽造的請求，免得店長之後產生金鑰時就已是受理中
        if (!await settings.HasKeyAsync())
        {
            TempData["Error"] = "尚未產生手機點餐金鑰，請店長先到「手機點餐」頁產生。";
            return RedirectToAction("Index", "Order", null, "mobile-queue");
        }
        await settings.StartAcceptingAsync(time.GetUtcNow().UtcDateTime);
        TempData["Success"] = "已開始受理手機點餐，到下一個 06:00 自動停止。";
        return RedirectToAction("Index", "Order", null, "mobile-queue");
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> StopAccepting()
    {
        await settings.StopAcceptingAsync();
        TempData["Success"] = "已停止受理手機點餐。";
        return RedirectToAction("Index", "Order", null, "mobile-queue");
    }
}
