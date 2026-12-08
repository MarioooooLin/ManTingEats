using ManTingEats.Data;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ManTingEats.ViewComponents;

/// <summary>
/// 全站手機點單提醒（v44.1）：顧客送出後店員不一定停在點餐頁，所以每頁頂端提醒有幾張待確認。
/// 沒有待確認時 view 仍輸出隱藏容器，讓前端輪詢在張數從 0 變多時能直接顯示。
/// </summary>
public sealed class MobileOrderAlertViewComponent(AppDbContext db, TimeProvider time) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        await MobileOrderExpiry.ExpireDueAsync(db, time.GetUtcNow().UtcDateTime);
        return View(await db.MobileOrders.CountAsync(o => o.Status == MobileOrderStatus.Pending));
    }
}
