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
        // 拉回合理範圍（v40）：9999-12-31 原本在下方加一天時丟例外
        var startDate = QueryDates.Clamp(start ?? TaipeiTime.BusinessToday)!.Value;
        var endDate = QueryDates.Clamp(end ?? TaipeiTime.BusinessToday)!.Value;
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

        // 外送品項份數（v35）：同樣只取每個營業日最後一次日結；v39 起併入下方品項排行的「外送」欄，
        // 店長看同一張表就能算出每個品項總共賣了幾份（叫貨用）。外送沒有單價資料，只計份數、不計金額與占比
        var latestClosingIds = latestClosings.Select(c => c.Id).ToList();
        var deliveryByItem = (await _db.DailyClosingDeliveryItems
            .Where(i => latestClosingIds.Contains(i.DailyClosingId))
            .ToListAsync())
            .GroupBy(i => i.MenuItemId)
            .ToDictionary(g => g.Key, g => g.Sum(i => i.UberEatsQuantity + i.FoodpandaQuantity));

        // 分類分段（v30）：期間內有賣出的品項（含已下架；v39 起含只有外送賣出的）＋未售出的上架品項，分類依店長設定的順序
        // 員工餐份數（v41）：依營業日統計，只計份數不計金額；只有員工吃過的已下架品項也列出，叫貨時看得到消耗
        var staffMealItems = await _db.StaffMealItems
            .Where(i => i.StaffMeal!.BusinessDate >= startDate && i.StaffMeal.BusinessDate < endExclusive)
            .Select(i => new { i.MenuItemId, i.Quantity })
            .ToListAsync();
        var staffMealByItem = staffMealItems.GroupBy(i => i.MenuItemId).ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));
        // 員工餐成本（v42）只記錄、不算支出與淨利；待填的提醒店長到日結頁補填。筆數少，取回後在記憶體彙總（SQLite 測試不支援 decimal 彙總）
        var staffMealCosts = await _db.StaffMeals
            .Where(m => m.BusinessDate >= startDate && m.BusinessDate < endExclusive)
            .Select(m => new { m.BusinessDate, m.Cost })
            .ToListAsync();
        var pendingStaffMealCount = staffMealCosts.Count(m => m.Cost is null);
        var firstPendingStaffMealDate = staffMealCosts.Where(m => m.Cost is null).Select(m => (DateTime?)m.BusinessDate).Min();
        var staffMealCostTotal = staffMealCosts.Sum(m => m.Cost ?? 0);

        var soldItemIds = soldByItem.Keys.Union(deliveryByItem.Where(d => d.Value > 0).Select(d => d.Key)).Union(staffMealByItem.Keys).ToList();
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
                return new MenuItemSales(m.Name, sold.Quantity, sold.Amount, deliveryByItem.GetValueOrDefault(m.Id), staffMealByItem.GetValueOrDefault(m.Id));
            }), sort, i => i.TotalQuantity, i => i.Amount, i => i.MenuItemName)))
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

        // 天氣、節日與活動比較（v45）：只算有日結的營業日，營收取每日最後一次日結的總營業額（含外送）
        var dayInfos = await DayInfoStore.LoadAsync(_db, startDate, endDate);
        var tagOrder = await _db.EventTags.OrderBy(t => t.SortOrder).ThenBy(t => t.Id).Select(t => t.Name).ToListAsync();
        var impactDays = latestClosings
            .OrderBy(c => c.BusinessDate)
            .Select(c =>
            {
                dayInfos.TryGetValue(c.BusinessDate.Date, out var info);
                return new DayFacts(c.BusinessDate.Date, c.TotalSales, info?.Weather, info?.Feel,
                    HolidayCalendar.For(c.BusinessDate.Date),
                    info?.EventTags.Where(t => t.EventTag is not null).Select(t => t.EventTag!.Name).ToList() ?? []);
            })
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
            UnclosedDayCount = unclosedDayCount,
            PendingStaffMealCount = pendingStaffMealCount,
            FirstPendingStaffMealDate = firstPendingStaffMealDate,
            StaffMealCostTotal = staffMealCostTotal,
            ChannelBreakdown = channelBreakdown,
            ItemRanking = itemRanking,
            AddOnRanking = addOnRanking,
            ItemRankingByCategory = itemRankingByCategory,
            ItemSort = sort,
            AddOnSort = addOnSort,
            ImpactRows = ImpactAnalysis.Compute(impactDays, tagOrder),
            ImpactOverallAverage = ImpactAnalysis.OverallAverage(impactDays)
        });
    }

    /// <summary>品項（分類段落內）與加料排行共用的排序；同值時依名稱，畫面順序才穩定。品項的份數排序用店內＋外送合計（v39）。</summary>
    private static List<T> Sort<T>(IEnumerable<T> rows, ItemSort sort, Func<T, int> quantity, Func<T, decimal> amount, Func<T, string> name) => (sort switch
    {
        ItemSort.AmountAsc => rows.OrderBy(amount),
        ItemSort.QuantityDesc => rows.OrderByDescending(quantity),
        ItemSort.QuantityAsc => rows.OrderBy(quantity),
        _ => rows.OrderByDescending(amount)
    }).ThenBy(name).ToList();
}
