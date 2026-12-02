using ManTingEats.Data;
using ManTingEats.Models;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ManTingEats.Controllers;

// 店長限定（v7）：員工只能使用訂單與訂位
[Authorize(Roles = AppRoles.Manager)]
public sealed class ReportController : Controller
{
    private readonly AppDbContext _db;

    public ReportController(AppDbContext db)
    {
        _db = db;
    }

    public async Task<IActionResult> Index(DateTime? start, DateTime? end, ItemSort sort = ItemSort.AmountDesc, ItemSort addOnSort = ItemSort.AmountDesc)
    {
        var startDate = (start ?? TaipeiTime.BusinessToday).Date;
        var endDate = (end ?? TaipeiTime.BusinessToday).Date;
        if (endDate < startDate)
        {
            (startDate, endDate) = (endDate, startDate);
        }

        var endExclusive = endDate.AddDays(1);

        // CompletedAt 存 UTC，需將台灣營業日邊界換算為 UTC 再比對；營業日以 06:00 切換（v9），凌晨結帳的訂單算進前一晚的營業日
        var startUtc = TaipeiTime.BusinessDayStartUtc(startDate);
        var endExclusiveUtc = TaipeiTime.BusinessDayStartUtc(endExclusive);

        // 報表僅計入已結帳訂單，不含已作廢訂單
        var completedOrders = await _db.Orders
            .Where(o => o.Status == OrderStatus.Completed && o.CompletedAt >= startUtc && o.CompletedAt < endExclusiveUtc)
            .Include(o => o.Items)
                .ThenInclude(i => i.MenuItem)
            .Include(o => o.Items)
                .ThenInclude(i => i.AddOns)
            .ToListAsync();

        // 營收以實收（原價 − 折扣，v8）計算；折扣總額另列，品項與加料排行仍為原價
        var totalRevenue = completedOrders.Sum(o => o.AmountDue);
        var totalDiscount = completedOrders.Sum(o => o.DiscountAmount);

        var totalExpense = await _db.Expenses
            .Where(e => e.Date >= startDate && e.Date < endExclusive)
            .SumAsync(e => e.Amount);

        var channelBreakdown = completedOrders
            .GroupBy(o => o.Channel)
            .Select(g => new ChannelRevenue(g.Key, g.Sum(o => o.AmountDue), g.Count()))
            .OrderByDescending(c => c.Amount)
            .ToList();

        // 依品項 ID 加總（同名品項不會被合併）；分類取品項目前所屬分類，品項換過分類時歷史銷售也算到新分類
        var soldByItem = completedOrders
            .SelectMany(o => o.Items)
            .GroupBy(i => i.MenuItemId)
            .ToDictionary(g => g.Key, g => (Quantity: g.Sum(i => i.Quantity), Amount: g.Sum(i => i.UnitPrice * i.Quantity)));

        var itemRanking = completedOrders
            .SelectMany(o => o.Items)
            .GroupBy(i => i.MenuItemId)
            .Select(g => new MenuItemSales(g.First().MenuItem!.Name, soldByItem[g.Key].Quantity, soldByItem[g.Key].Amount))
            .OrderByDescending(i => i.Amount)
            .ToList();

        // 分類分段（v30）：期間內有賣出的品項（含已下架）＋未售出的上架品項，分類依店長設定的順序
        var soldItemIds = soldByItem.Keys.ToList();
        var rankedItems = await _db.MenuItems
            .Include(m => m.Category)
            .Where(m => m.IsActive || soldItemIds.Contains(m.Id))
            .ToListAsync();
        var itemRankingByCategory = rankedItems
            .GroupBy(m => m.Category)
            .OrderBy(g => g.Key.SortOrder).ThenBy(g => g.Key.Id)
            .Select(g => new CategorySales(g.Key.Name, Sort(g.Select(m =>
            {
                var sold = soldByItem.GetValueOrDefault(m.Id);
                return new MenuItemSales(m.Name, sold.Quantity, sold.Amount);
            }), sort, i => i.Quantity, i => i.Amount, i => i.MenuItemName)))
            .ToList();

        // 加料以下單當下的名稱快照分組，加料日後改名或停用仍對得上歷史金額；
        // 加料數量為每份的量（v10），需乘以品項份數；金額算法與 OrderItem.AddOnsTotal 一致，
        // 品項與加料兩張排行相加、再減去折扣總額，才會等於總營收
        var addOnRanking = Sort(completedOrders
            .SelectMany(o => o.Items)
            .SelectMany(i => i.AddOns.Select(a => (a.AddOnName, Quantity: a.Quantity * i.Quantity, a.UnitPrice)))
            .GroupBy(a => a.AddOnName)
            .Select(g => new AddOnSales(g.Key, g.Sum(a => a.Quantity), g.Sum(a => a.UnitPrice * a.Quantity))),
            addOnSort, a => a.Quantity, a => a.Amount, a => a.AddOnName);

        // 外送（v18）金流不經過本系統，數字來自日結時手動填寫；同一營業日重結多次時只取最後一筆（與日結紀錄相同）
        var latestClosings = await _db.DailyClosings
            .Where(c => c.BusinessDate >= startDate && c.BusinessDate < endExclusive)
            .Where(c => c.Id == _db.DailyClosings.Where(x => x.BusinessDate == c.BusinessDate).Max(x => x.Id))
            .ToListAsync();

        var deliveryBreakdown = new List<DeliveryRevenue>
        {
            new("Uber Eats", latestClosings.Sum(c => c.UberEatsOrderCount), latestClosings.Sum(c => c.UberEatsSales), latestClosings.Sum(c => c.UberEatsPayout)),
            new("foodpanda", latestClosings.Sum(c => c.FoodpandaOrderCount), latestClosings.Sum(c => c.FoodpandaSales), latestClosings.Sum(c => c.FoodpandaPayout))
        };

        // 外送品項份數（v35）：同樣只取每個營業日最後一次日結；外送沒有單價資料，只列份數，不併入上方品項排行金額
        var latestClosingIds = latestClosings.Select(c => c.Id).ToList();
        var deliveryItemRows = await _db.DailyClosingDeliveryItems
            .Where(i => latestClosingIds.Contains(i.DailyClosingId))
            .Include(i => i.MenuItem)
            .ToListAsync();
        var deliveryItemSales = deliveryItemRows
            .GroupBy(i => i.MenuItemId)
            .Select(g => new DeliveryItemSales(g.First().MenuItem!.Name, g.Sum(i => i.UberEatsQuantity), g.Sum(i => i.FoodpandaQuantity)))
            .OrderByDescending(i => i.TotalQuantity).ThenBy(i => i.MenuItemName)
            .ToList();

        // 未來的營業日還不可能日結，不算進「尚未日結」
        var lastCountableDate = endDate < TaipeiTime.BusinessToday ? endDate : TaipeiTime.BusinessToday;
        var countableDays = Math.Max(0, (lastCountableDate - startDate).Days + 1);
        var unclosedDayCount = countableDays - latestClosings.Count(c => c.BusinessDate <= lastCountableDate);

        return View(new ReportViewModel
        {
            StartDate = startDate,
            EndDate = endDate,
            TotalRevenue = totalRevenue,
            TotalDiscount = totalDiscount,
            TotalExpense = totalExpense,
            DeliveryBreakdown = deliveryBreakdown,
            DeliveryItemSales = deliveryItemSales,
            UnclosedDayCount = unclosedDayCount,
            ChannelBreakdown = channelBreakdown,
            ItemRanking = itemRanking,
            AddOnRanking = addOnRanking,
            ItemRankingByCategory = itemRankingByCategory,
            ItemSort = sort,
            AddOnSort = addOnSort
        });
    }

    /// <summary>品項（分類段落內）與加料排行共用的排序；同值時依名稱，畫面順序才穩定。</summary>
    private static List<T> Sort<T>(IEnumerable<T> rows, ItemSort sort, Func<T, int> quantity, Func<T, decimal> amount, Func<T, string> name) => (sort switch
    {
        ItemSort.AmountAsc => rows.OrderBy(amount),
        ItemSort.QuantityDesc => rows.OrderByDescending(quantity),
        ItemSort.QuantityAsc => rows.OrderBy(quantity),
        _ => rows.OrderByDescending(amount)
    }).ThenBy(name).ToList();
}
