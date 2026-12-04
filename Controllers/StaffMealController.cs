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
/// 成本由店長在支出記錄逐筆補填（見 ExpenseController.FillStaffMealCost）；刪除只限店長且限尚未填成本的。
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
            .Include(m => m.Expense)
            .Where(m => m.BusinessDate == TaipeiTime.BusinessToday)
            .OrderByDescending(m => m.Id)
            .ToListAsync();

        return View(new StaffMealViewModel { MenuItems = menuItems, Today = today });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateStaffMealCommand command)
    {
        // 同一品項分成多行（連點、編號輸入）時合併份數，再檢查上限，避免拆行繞過單品份數限制
        var lines = (command.Items ?? [])
            .GroupBy(l => l.MenuItemId)
            .Select(g => (MenuItemId: g.Key, Quantity: g.Sum(l => l.Quantity), HasInvalid: g.Any(l => l.Quantity < 1)))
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
                Quantity = l.Quantity
            }).ToList()
        });
        await _db.SaveChangesAsync();
        TempData["Success"] = $"已記錄員工餐（{lines.Sum(l => l.Quantity)} 份）。";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// 送錯時由店長刪除；已填成本的要先刪支出（員工餐會回到待填），避免留下沒有份數依據的支出。
    /// 以「ExpenseId 仍為空才刪」的條件刪除：另一台同時在填成本時不會刪到已填的（做法同 FillStaffMealCost），品項由資料庫串聯刪除。
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = AppRoles.Manager)]
    public async Task<IActionResult> Delete(int id)
    {
        var deleted = await _db.StaffMeals
            .Where(m => m.Id == id && m.ExpenseId == null)
            .ExecuteDeleteAsync();
        if (deleted == 0)
        {
            if (!await _db.StaffMeals.AnyAsync(m => m.Id == id))
            {
                return NotFound();
            }
            TempData["Error"] = "已填成本的員工餐請先到支出記錄刪除該筆支出。";
            return RedirectToAction(nameof(Index));
        }

        TempData["Success"] = "已刪除員工餐。";
        return RedirectToAction(nameof(Index));
    }
}
