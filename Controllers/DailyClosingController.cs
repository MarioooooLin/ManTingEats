using System.Security.Claims;
using ManTingEats.Data;
using ManTingEats.Models;
using ManTingEats.Models.Commands;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ManTingEats.Controllers;

/// <summary>
/// 日結（v13）：打烊時點收現金並與系統金額對帳。店長與員工都能日結（打烊時店長不一定在場），
/// 日結紀錄只有店長能看。
/// </summary>
[Authorize]
public sealed class DailyClosingController : Controller
{
    /// <summary>未設定 DailyClosing:DefaultOpeningCash 時的零用金（收銀機與抽屜共 15,000）。</summary>
    public const decimal FallbackOpeningCash = 15000m;

    private readonly AppDbContext _db;
    private readonly decimal _defaultOpeningCash;

    public DailyClosingController(AppDbContext db, IConfiguration configuration)
    {
        _db = db;
        _defaultOpeningCash = configuration.GetValue<decimal?>("DailyClosing:DefaultOpeningCash") ?? FallbackOpeningCash;
    }

    private int CurrentEmployeeId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public async Task<IActionResult> Index(DateTime? date)
    {
        // 拉回合理範圍（v40），年份打錯時不會查到不存在的營業日
        var businessDate = QueryDates.Clamp(date ?? TaipeiTime.BusinessToday)!.Value;
        if (businessDate > TaipeiTime.BusinessToday)
        {
            TempData["Error"] = "不能日結未來的營業日。";
            return RedirectToAction(nameof(Index));
        }

        var model = await BuildViewModelAsync(businessDate, form: null);
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Close([Bind(Prefix = "Form")] CloseDayCommand command)
    {
        var businessDate = command.BusinessDate.Date;
        if (businessDate > TaipeiTime.BusinessToday)
        {
            TempData["Error"] = "不能日結未來的營業日。";
            return RedirectToAction(nameof(Index));
        }
        // 營業日為隱藏欄位，正常操作不會超出；被竄改成遠古日期時擋下（v40）
        if (businessDate < QueryDates.MinDate)
        {
            TempData["Error"] = $"營業日不可早於 {QueryDates.MinDate:yyyy-MM-dd}。";
            return RedirectToAction(nameof(Index));
        }

        var model = await BuildViewModelAsync(businessDate, command);
        var deliveryItems = await ToDeliveryItemsAsync(command.DeliveryItems);

        // 未結帳的單沒有收錢，硬結會讓當天數字不完整；畫面已列出這些單，這裡再擋一次避免同時有人開單
        if (model.OpenOrders.Count > 0)
        {
            ModelState.AddModelError(string.Empty, $"還有 {model.OpenOrders.Count} 張訂單未結帳，請先結帳或作廢後再日結。");
        }

        // 補填外送（v24）：外送數字常在日結後才從平台後台查到，只改外送時不必寫原因，自動記下「補填外送」；
        // 現金或系統數字有變動的重結仍須說明原因
        var note = string.IsNullOrWhiteSpace(command.Note) ? null : command.Note.Trim();
        if (model.IsReclose && note is null)
        {
            if (IsDeliveryOnlyReclose(model.LatestClosing!, model.Summary, command, deliveryItems))
            {
                note = DeliveryOnlyRecloseNote;
            }
            else
            {
                ModelState.AddModelError($"Form.{nameof(command.Note)}", "重新日結請填寫原因（只補填外送金額時免填）");
            }
        }

        // 留空視為 0，系統分不出「真的是 0」與「忘了填」；只填一部分會讓總營業額或淨利少算，故同平台三格須一起填（整個平台留空可）
        ValidateDeliveryComplete("UberEats", "Uber Eats", command.UberEatsOrderCount, command.UberEatsSales, command.UberEatsPayout);
        ValidateDeliveryComplete("Foodpanda", "foodpanda", command.FoodpandaOrderCount, command.FoodpandaSales, command.FoodpandaPayout);

        if (!ModelState.IsValid)
        {
            return View(nameof(Index), model);
        }

        // 營收、支出等以伺服器當下重新計算的值存成快照，不信任表單送來的數字
        var summary = model.Summary;
        var closing = new DailyClosing
        {
            BusinessDate = businessDate,
            OpeningCash = command.OpeningCash,
            Revenue = summary.Revenue,
            ExpenseTotal = summary.ExpenseTotal,
            DiscountTotal = summary.DiscountTotal,
            CompletedOrderCount = summary.CompletedOrderCount,
            VoidedOrderCount = summary.VoidedOrderCount,
            CountedCash = command.CountedCash!.Value,
            UberEatsOrderCount = command.UberEatsOrderCount ?? 0,
            UberEatsSales = command.UberEatsSales ?? 0,
            UberEatsPayout = command.UberEatsPayout ?? 0,
            FoodpandaOrderCount = command.FoodpandaOrderCount ?? 0,
            FoodpandaSales = command.FoodpandaSales ?? 0,
            FoodpandaPayout = command.FoodpandaPayout ?? 0,
            DeliveryItems = deliveryItems,
            Note = note,
            ClosedByEmployeeId = CurrentEmployeeId
        };
        _db.DailyClosings.Add(closing);
        // 天氣、體感、活動與日結同一次存檔，不會日結成功卻漏記當天資訊；
        // 重新日結也以表單最後送出的內容為準（表單預填的是上次的選擇，沒動就維持原樣）
        await DayInfoStore.ApplyAsync(_db, businessDate, command.Weather, command.Feel, command.EventTagIds ?? [], CurrentEmployeeId);
        await _db.SaveChangesAsync();

        TempData["Success"] = $"已完成 {businessDate:yyyy-MM-dd} 日結，{DifferenceText(closing.Difference)}。";
        return RedirectToAction(nameof(Index), new { date = businessDate.ToString("yyyy-MM-dd") });
    }

    [Authorize(Roles = AppRoles.Manager)]
    public async Task<IActionResult> History(int page = 1)
    {
        // 每個營業日只列最後一次日結（Id 最大者），重結的次數另外計算
        var latestPerDay = _db.DailyClosings
            .Where(c => c.Id == _db.DailyClosings.Where(x => x.BusinessDate == c.BusinessDate).Max(x => x.Id))
            .Include(c => c.ClosedByEmployee)
            .OrderByDescending(c => c.BusinessDate)
            .ThenByDescending(c => c.Id);
        var paged = await PagedList<DailyClosing>.CreateAsync(latestPerDay, page);

        var dates = paged.Items.Select(c => c.BusinessDate).ToList();
        var counts = await _db.DailyClosings
            .Where(c => dates.Contains(c.BusinessDate))
            .GroupBy(c => c.BusinessDate)
            .Select(g => new { Date = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Date, g => g.Count);

        // 天氣、節日、活動（v45）：整頁日期一次查完，不是每列各查一次
        var dayInfos = dates.Count == 0
            ? new Dictionary<DateTime, DayInfo>()
            : await DayInfoStore.LoadAsync(_db, dates.Min(), dates.Max());

        return View(new DailyClosingHistoryViewModel
        {
            Page = paged,
            Rows = paged.Items.Select(c => new DailyClosingHistoryRow(c, counts[c.BusinessDate],
                DayLabels.Summary(dayInfos.GetValueOrDefault(c.BusinessDate.Date), HolidayCalendar.For(c.BusinessDate)))).ToList()
        });
    }

    [Authorize(Roles = AppRoles.Manager)]
    public async Task<IActionResult> Details(DateTime date)
    {
        var closings = await _db.DailyClosings
            .Where(c => c.BusinessDate == date.Date)
            .Include(c => c.ClosedByEmployee)
            .Include(c => c.DeliveryItems).ThenInclude(i => i.MenuItem)
            .OrderByDescending(c => c.Id)
            .ToListAsync();
        if (closings.Count == 0)
        {
            return NotFound();
        }

        var dayInfo = (await DayInfoStore.LoadAsync(_db, date.Date, date.Date)).GetValueOrDefault(date.Date);
        ViewData["BusinessDate"] = date.Date;
        ViewData["DayText"] = DayLabels.Summary(dayInfo, HolidayCalendar.For(date.Date));
        return View(closings);
    }

    [Authorize(Roles = AppRoles.Manager)]
    public async Task<IActionResult> EditDay(DateTime date)
    {
        var businessDate = date.Date;
        if (!await _db.DailyClosings.AnyAsync(c => c.BusinessDate == businessDate))
        {
            return NotFound();
        }

        var dayInfo = (await DayInfoStore.LoadAsync(_db, businessDate, businessDate)).GetValueOrDefault(businessDate);
        var tagIds = dayInfo?.EventTags.Select(t => t.EventTagId).Order().ToList() ?? [];
        return View(await BuildEditDayModelAsync(businessDate, new EditDayInfoCommand(businessDate, dayInfo?.Weather, dayInfo?.Feel, tagIds)));
    }

    /// <summary>
    /// 日結後才補記或更正天氣、體感與活動（v45）。只寫 DayInfo，不新增也不修改 DailyClosing，
    /// 所以不必重新日結、也不影響任何金額；天氣選填，因為舊日結本來就沒有天氣。
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = AppRoles.Manager)]
    public async Task<IActionResult> EditDay(EditDayInfoCommand command)
    {
        var businessDate = command.BusinessDate.Date;
        if (!await _db.DailyClosings.AnyAsync(c => c.BusinessDate == businessDate))
        {
            return NotFound();
        }

        await DayInfoStore.ApplyAsync(_db, businessDate, command.Weather, command.Feel, command.EventTagIds ?? [], CurrentEmployeeId);
        await _db.SaveChangesAsync();

        TempData["Success"] = $"已更新 {businessDate:yyyy-MM-dd} 的天氣與活動。";
        return RedirectToAction(nameof(Details), new { date = businessDate.ToString("yyyy-MM-dd") });
    }

    private async Task<EditDayInfoViewModel> BuildEditDayModelAsync(DateTime businessDate, EditDayInfoCommand form)
    {
        // 與日結頁相同：啟用中的標籤，加上該日已記錄但已停用的，才看得到也能保留
        var recorded = form.EventTagIds ?? [];
        var tagOptions = await _db.EventTags
            .Where(t => t.IsActive || recorded.Contains(t.Id))
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Id)
            .ToListAsync();
        return new EditDayInfoViewModel
        {
            BusinessDate = businessDate,
            Form = form,
            Holidays = HolidayCalendar.For(businessDate),
            TagOptions = tagOptions
        };
    }

    /// <summary>差額的文字：正數為多、負數為少，讓點收的人不用自己判斷正負號。</summary>
    public static string DifferenceText(decimal difference) => difference switch
    {
        > 0 => $"多 ${difference:F0}",
        < 0 => $"少 ${-difference:F0}",
        _ => "現金相符"
    };

    public const string DeliveryOnlyRecloseNote = "補填外送";

    /// <summary>
    /// 與上一次日結相比，現金（零用金、實點）與系統數字（營收、支出、折扣、單數）都沒變、只有外送不同，
    /// 視為補填外送；外送沒變就不算（那是無意義的重結，仍須填原因）。
    /// </summary>
    private static bool IsDeliveryOnlyReclose(DailyClosing latest, DailyClosingSummary summary, CloseDayCommand command,
        IReadOnlyList<DailyClosingDeliveryItem> deliveryItems) =>
        command.OpeningCash == latest.OpeningCash
        && command.CountedCash == latest.CountedCash
        && summary.Revenue == latest.Revenue
        && summary.ExpenseTotal == latest.ExpenseTotal
        && summary.DiscountTotal == latest.DiscountTotal
        && summary.CompletedOrderCount == latest.CompletedOrderCount
        && summary.VoidedOrderCount == latest.VoidedOrderCount
        && ((command.UberEatsOrderCount ?? 0) != latest.UberEatsOrderCount
            || (command.UberEatsSales ?? 0) != latest.UberEatsSales
            || (command.UberEatsPayout ?? 0) != latest.UberEatsPayout
            || (command.FoodpandaOrderCount ?? 0) != latest.FoodpandaOrderCount
            || (command.FoodpandaSales ?? 0) != latest.FoodpandaSales
            || (command.FoodpandaPayout ?? 0) != latest.FoodpandaPayout
            || !SameDeliveryItems(latest.DeliveryItems, deliveryItems));

    /// <summary>外送品項份數（v35）是否與上次相同：比對每個品項兩平台的份數（只存有份數的品項，故直接比集合）。</summary>
    private static bool SameDeliveryItems(IEnumerable<DailyClosingDeliveryItem> a, IEnumerable<DailyClosingDeliveryItem> b) =>
        a.Select(i => (i.MenuItemId, i.UberEatsQuantity, i.FoodpandaQuantity)).OrderBy(i => i.MenuItemId)
            .SequenceEqual(b.Select(i => (i.MenuItemId, i.UberEatsQuantity, i.FoodpandaQuantity)).OrderBy(i => i.MenuItemId));

    /// <summary>
    /// 表單的外送品項份數轉成要存的資料（v35）：只留有份數的列；不存在的品項略過（表單只會列出資料庫裡的品項），
    /// 同一品項重複送出時以最後一列為準。
    /// </summary>
    private async Task<List<DailyClosingDeliveryItem>> ToDeliveryItemsAsync(IReadOnlyList<DeliveryItemQuantity>? rows)
    {
        var filled = (rows ?? [])
            .Where(r => (r.UberEatsQuantity ?? 0) > 0 || (r.FoodpandaQuantity ?? 0) > 0)
            .GroupBy(r => r.MenuItemId)
            .Select(g => g.Last())
            .ToList();
        if (filled.Count == 0)
        {
            return [];
        }

        var ids = filled.Select(r => r.MenuItemId).ToList();
        var existingIds = await _db.MenuItems.Where(m => ids.Contains(m.Id)).Select(m => m.Id).ToListAsync();
        return filled
            .Where(r => existingIds.Contains(r.MenuItemId))
            .Select(r => new DailyClosingDeliveryItem
            {
                MenuItemId = r.MenuItemId,
                UberEatsQuantity = r.UberEatsQuantity ?? 0,
                FoodpandaQuantity = r.FoodpandaQuantity ?? 0
            })
            .ToList();
    }

    private void ValidateDeliveryComplete(string fieldPrefix, string platform, int? orderCount, decimal? sales, decimal? payout)
    {
        if (orderCount is null && sales is null && payout is null)
        {
            return;
        }

        if (orderCount is null)
        {
            ModelState.AddModelError($"Form.{fieldPrefix}OrderCount", $"{platform} 請一併填寫訂單數（沒單填 0）");
        }

        if (sales is null)
        {
            ModelState.AddModelError($"Form.{fieldPrefix}Sales", $"{platform} 請一併填寫營業額（沒單填 0）");
        }

        if (payout is null)
        {
            ModelState.AddModelError($"Form.{fieldPrefix}Payout", $"{platform} 請一併填寫實收（沒單填 0）");
        }
    }

    private async Task<DailyClosingViewModel> BuildViewModelAsync(DateTime businessDate, CloseDayCommand? form)
    {
        var dayStartUtc = TaipeiTime.BusinessDayStartUtc(businessDate);
        var dayEndUtc = TaipeiTime.BusinessDayStartUtc(businessDate.AddDays(1));

        var latest = await _db.DailyClosings
            .Where(c => c.BusinessDate == businessDate)
            .Include(c => c.ClosedByEmployee)
            .Include(c => c.DeliveryItems)
            .OrderByDescending(c => c.Id)
            .FirstOrDefaultAsync();

        // 天氣、體感與活動（v45）：預填該日已有的資料，包含事先登記的活動與重新日結時上次的選擇
        var dayInfo = (await DayInfoStore.LoadAsync(_db, businessDate, businessDate)).GetValueOrDefault(businessDate);
        var recordedTagIds = dayInfo?.EventTags.Select(t => t.EventTagId).Order().ToList() ?? [];

        // 外送品項份數重結時沿用上次（v35），與外送金額相同，只需修正有錯的欄位
        var isFreshForm = form is null;
        form ??= latest is null
            ? new CloseDayCommand(businessDate, _defaultOpeningCash, null, null)
            : new CloseDayCommand(businessDate, latest.OpeningCash, latest.CountedCash, null,
                latest.UberEatsOrderCount, latest.UberEatsSales, latest.UberEatsPayout,
                latest.FoodpandaOrderCount, latest.FoodpandaSales, latest.FoodpandaPayout,
                latest.DeliveryItems.Select(i => new DeliveryItemQuantity(i.MenuItemId, i.UberEatsQuantity, i.FoodpandaQuantity)).ToList());
        // 只有首次顯示才預填；送出失敗時要保留使用者剛選的（包含刻意取消勾選的）內容
        if (isFreshForm)
        {
            form = form with { Weather = dayInfo?.Weather, Feel = dayInfo?.Feel, EventTagIds = recordedTagIds };
        }

        var tagOptions = await _db.EventTags
            .Where(t => t.IsActive || recordedTagIds.Contains(t.Id))
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Id)
            .ToListAsync();

        // 上架品項＋已填份數的下架品項（例如當天賣完才下架），依點餐頁的分類與品名順序
        var filledIds = (form.DeliveryItems ?? []).Where(i => (i.UberEatsQuantity ?? 0) > 0 || (i.FoodpandaQuantity ?? 0) > 0)
            .Select(i => i.MenuItemId).ToList();
        var deliveryMenuItems = await _db.MenuItems
            .Include(m => m.Category)
            .Where(m => m.IsActive || filledIds.Contains(m.Id))
            .OrderBy(m => m.Category.SortOrder).ThenBy(m => m.CategoryId).ThenBy(m => m.SortOrder).ThenBy(m => m.Name)
            .ToListAsync();

        // 包含前幾天遺留的未結帳單：它們若在當天之後才結帳，營收會算進結帳那天，日結前一併處理才不會漏
        var openOrders = await _db.Orders
            .Where(o => o.Status == OrderStatus.Open && o.CreatedAt < dayEndUtc)
            .OrderBy(o => o.CreatedAt)
            .ToListAsync();

        // 員工餐（v42）：成本在日結頁補填，和日結表單分開送出
        var staffMeals = await _db.StaffMeals
            .Include(m => m.Items)
            .Include(m => m.CreatedByEmployee)
            .Where(m => m.BusinessDate == businessDate)
            .OrderBy(m => m.Id)
            .ToListAsync();

        return new DailyClosingViewModel
        {
            BusinessDate = businessDate,
            StaffMeals = staffMeals,
            Summary = await BuildSummaryAsync(businessDate, dayStartUtc, dayEndUtc),
            OpenOrders = openOrders,
            LatestClosing = latest,
            // 零用金沿用上次日結填的金額（重結時），否則用設定的預設值；外送數字重結時也沿用，只需修正有錯的欄位
            // 實點現金重結時也沿用（v24）：補填外送不必重新點收，現金有出入時再改（表單預設值在上方組好）
            Form = form,
            DeliveryMenuItems = deliveryMenuItems,
            Holidays = HolidayCalendar.For(businessDate),
            TagOptions = tagOptions
        };
    }

    /// <summary>與營收報表相同的算法：營收依結帳時間落在營業日內的已結帳訂單實收；支出依營業日。</summary>
    private async Task<DailyClosingSummary> BuildSummaryAsync(DateTime businessDate, DateTime dayStartUtc, DateTime dayEndUtc)
    {
        var completed = _db.Orders
            .Where(o => o.Status == OrderStatus.Completed && o.CompletedAt >= dayStartUtc && o.CompletedAt < dayEndUtc);

        var nextDate = businessDate.AddDays(1);
        var expenseTotal = await _db.Expenses
            .Where(e => e.Date >= businessDate && e.Date < nextDate)
            .SumAsync(e => e.Amount);

        // 作廢沒有記錄作廢時間，以開單時間判斷屬於哪個營業日
        var voidedCount = await _db.Orders
            .CountAsync(o => o.Status == OrderStatus.Voided && o.CreatedAt >= dayStartUtc && o.CreatedAt < dayEndUtc);

        return new DailyClosingSummary(
            Revenue: await completed.SumAsync(o => o.TotalAmount - o.DiscountAmount),
            ExpenseTotal: expenseTotal,
            DiscountTotal: await completed.SumAsync(o => o.DiscountAmount),
            CompletedOrderCount: await completed.CountAsync(),
            VoidedOrderCount: voidedCount);
    }
}
