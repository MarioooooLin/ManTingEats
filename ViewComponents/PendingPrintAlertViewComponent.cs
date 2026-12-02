using ManTingEats.Data;
using ManTingEats.Models.Enums;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ManTingEats.ViewComponents;

/// <summary>
/// 全站待出單提醒（v35）：送出後沒出單成功（印表機缺紙、沒連線、手機點的單）時，只在該訂單標「待出單」容易漏看，
/// 廚房就不會做這份餐。改在每頁頂端列出有待出單品項的未結帳訂單，點一下進去按「確認訂單」。
/// 正在看的那張訂單本身頁面已有出單按鈕，不重複提醒。
/// </summary>
public sealed class PendingPrintAlertViewComponent : ViewComponent
{
    private readonly AppDbContext _db;

    public PendingPrintAlertViewComponent(AppDbContext db)
    {
        _db = db;
    }

    public async Task<IViewComponentResult> InvokeAsync(int? excludeOrderId)
    {
        var pending = await _db.Orders
            .Where(o => o.Status == OrderStatus.Open && o.Id != excludeOrderId && o.Items.Any(i => !i.IsPrinted))
            .OrderBy(o => o.CreatedAt)
            .Select(o => new PendingPrintOrder(o.Id, o.DailyNumber, o.Items.Where(i => !i.IsPrinted).Sum(i => i.Quantity)))
            .ToListAsync();
        return View(pending);
    }
}

public sealed record PendingPrintOrder(int Id, int DailyNumber, int Servings);
