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
/// 員工餐（v41）：所有登入的人都能點，只記品項與份數、不出單（口頭告訴廚房）。
/// 成本由店長在日結頁整批填寫（v42，見 SaveCosts），只記錄、不算支出；刪除只限店長（v42.1 起可在日結頁刪除）。
/// </summary>
[Authorize]
public sealed class StaffMealController : Controller
{
    private readonly AppDbContext _db;

    public StaffMealController(AppDbContext db)
    {
        _db = db;
    }

    private int CurrentEmployeeId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public async Task<IActionResult> Index()
    {
        // 品項排列與點餐頁相同（分類順序、品項順序 v40），員工找品項的位置一致
        var menuItems = await _db.MenuItems
            .Include(m => m.Category)
            .Where(m => m.IsActive && m.Category.IsActive)
            .OrderBy(m => m.Category.SortOrder).ThenBy(m => m.CategoryId).ThenBy(m => m.SortOrder).ThenBy(m => m.Name)
            .ToListAsync();
        // 列出今天的員工餐，送出後可確認有沒有重複送
        var today = await _db.StaffMeals
            .Include(m => m.Items)
            .Include(m => m.CreatedByEmployee)
            .Where(m => m.BusinessDate == TaipeiTime.BusinessToday)
            .OrderByDescending(m => m.Id)
            .ToListAsync();

        return View(new StaffMealViewModel { MenuItems = menuItems, Today = today });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateStaffMealCommand command)
    {
        // 同一品項分成多行（連點、編號輸入）時合併份數，再檢查上限，避免拆行繞過單品份數限制。
        // 以 long 加總：竄改的表單送多行 int.MaxValue 時，int 加總會溢位丟例外變成錯誤頁，而不是顯示份數提示
        var lines = (command.Items ?? [])
            .GroupBy(l => l.MenuItemId)
            .Select(g => (MenuItemId: g.Key, Quantity: g.Sum(l => (long)l.Quantity), HasInvalid: g.Any(l => l.Quantity < 1)))
            .ToList();
        if (lines.Count == 0)
        {
            TempData["Error"] = "請先選擇品項。";
            return RedirectToAction(nameof(Index));
        }
        if (lines.Count > StaffMealLimits.MaxLines)
        {
            TempData["Error"] = $"一筆員工餐最多 {StaffMealLimits.MaxLines} 種品項。";
            return RedirectToAction(nameof(Index));
        }
        if (lines.Any(l => l.HasInvalid || l.Quantity > StaffMealLimits.MaxQuantity))
        {
            TempData["Error"] = $"每個品項需為 1～{StaffMealLimits.MaxQuantity} 份。";
            return RedirectToAction(nameof(Index));
        }

        var ids = lines.Select(l => l.MenuItemId).ToList();
        var menuItems = await _db.MenuItems
            .Where(m => ids.Contains(m.Id) && m.IsActive)
            .ToDictionaryAsync(m => m.Id);
        if (menuItems.Count != lines.Count)
        {
            TempData["Error"] = "有品項已下架或不存在，請重新整理頁面後再選。";
            return RedirectToAction(nameof(Index));
        }

        _db.StaffMeals.Add(new StaffMeal
        {
            BusinessDate = TaipeiTime.BusinessToday,
            CreatedByEmployeeId = CurrentEmployeeId,
            Items = lines.Select(l => new StaffMealItem
            {
                MenuItemId = l.MenuItemId,
                MenuItemName = menuItems[l.MenuItemId].Name,
                Quantity = (int)l.Quantity  // 已檢查在 1～MaxQuantity 內
            }).ToList()
        });
        await _db.SaveChangesAsync();
        TempData["Success"] = $"已記錄員工餐（{lines.Sum(l => l.Quantity)} 份）。";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// 送錯時由店長刪除；成本只記在員工餐本身（v42），已填成本的也能直接刪，不會留下孤兒資料。
    /// 從日結頁刪除時帶 returnDate，刪完回到該日日結頁（員工餐頁只列今天，前幾天送錯的要在日結頁刪）。
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = AppRoles.Manager)]
    public async Task<IActionResult> Delete(int id, DateTime? returnDate = null)
    {
        var meal = await _db.StaffMeals.FindAsync(id);
        if (meal is null)
        {
            return NotFound();
        }

        _db.StaffMeals.Remove(meal);
        await _db.SaveChangesAsync();
        TempData["Success"] = "已刪除員工餐。";
        return returnDate is { } date ? RedirectToDailyClosing(date.Date) : RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// 員工餐成本（v42）：店長在該營業日的日結頁整批填寫，與日結表單分開送出，不寫入日結快照，
    /// 因此日結前、日結後、隔幾天都能補填或更正，不必重新日結。空白代表這次不填；只更新該營業日的員工餐。
    /// 金額規則同支出（1～10,000,000 的整數），有一筆不符就整批不存，避免只存一半。
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = AppRoles.Manager)]
    public async Task<IActionResult> SaveCosts(DateTime businessDate, List<StaffMealCostInput>? costs)
    {
        var date = businessDate.Date;
        var filled = (costs ?? []).Where(c => c.Cost is not null).ToList();
        if (filled.Any(c => c.Cost < 1 || c.Cost > 10_000_000 || c.Cost != decimal.Truncate(c.Cost!.Value)))
        {
            TempData["Error"] = "員工餐成本需為 1 到 10,000,000 的整數，這次沒有儲存。";
            return RedirectToDailyClosing(date);
        }

        var ids = filled.Select(c => c.StaffMealId).ToList();
        var meals = await _db.StaffMeals
            .Where(m => m.BusinessDate == date && ids.Contains(m.Id))
            .ToDictionaryAsync(m => m.Id);
        var changed = 0;
        foreach (var input in filled.Where(c => meals.ContainsKey(c.StaffMealId)))
        {
            var meal = meals[input.StaffMealId];
            if (meal.Cost == input.Cost)
            {
                continue;
            }
            meal.Cost = input.Cost;
            meal.CostFilledAt = DateTime.UtcNow;
            meal.CostFilledByEmployeeId = CurrentEmployeeId;
            changed++;
        }
        await _db.SaveChangesAsync();

        TempData["Success"] = changed > 0 ? $"已儲存 {changed} 筆員工餐成本。" : "員工餐成本沒有變更。";
        return RedirectToDailyClosing(date);
    }

    private RedirectToActionResult RedirectToDailyClosing(DateTime date) =>
        RedirectToAction("Index", "DailyClosing", new { date = date.ToString("yyyy-MM-dd") });
}
