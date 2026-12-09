using ManTingEats.Data;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ManTingEats.ViewComponents;

/// <summary>
/// 全站手機點單提醒（v44.1）：顧客送出後店員不一定停在點餐頁，所以每頁頂端提醒有幾張待確認。
/// 沒有待確認時 view 仍輸出隱藏容器，讓前端輪詢在張數從 0 變多時能直接顯示。
/// v44.2：提示音控制項只在有金鑰（手機點餐已啟用）時輸出，判斷來源與佇列相同（MobileOrderSettings.HasKeyAsync）。
/// v47：提示音控制項只在點餐頁（Order/Index）常駐；其他頁沒有待確認點單時不顯示，避免每換一頁（開啟狀態就重置）都看到按鈕。
/// 是否為點餐頁由伺服器端從路由判斷（IsOrderPage），不在前端比對網址字串。
/// </summary>
public sealed class MobileOrderAlertViewComponent(AppDbContext db, MobileOrderSettings settings, TimeProvider time) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        await MobileOrderExpiry.ExpireDueAsync(db, time.GetUtcNow().UtcDateTime);
        var count = await db.MobileOrders.CountAsync(o => o.Status == MobileOrderStatus.Pending);
        var route = ViewContext?.RouteData?.Values;
        var isOrderPage = string.Equals(route?["controller"] as string, "Order", StringComparison.OrdinalIgnoreCase)
            && string.Equals(route?["action"] as string, "Index", StringComparison.OrdinalIgnoreCase);
        return View(new MobileOrderAlertViewModel(count, await settings.HasKeyAsync(), isOrderPage));
    }
}

public sealed record MobileOrderAlertViewModel(int Count, bool HasKey, bool IsOrderPage);
