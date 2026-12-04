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

// 店長限定（v7）：員工只能使用訂單與訂位
[Authorize(Roles = AppRoles.Manager)]
public sealed class ExpenseController : Controller
{
    private readonly AppDbContext _db;

    public ExpenseController(AppDbContext db)
    {
        _db = db;
    }

    public async Task<IActionResult> Index(DateTime? start, DateTime? end, ExpenseCategory? category, int page = 1)
    {
        // 起訖日拉回合理範圍並自動對調、未定義的分類視為未篩選（v40）
        (start, end) = QueryDates.Normalize(start, end);
        category = QueryDates.Defined(category);
        var query = _db.Expenses.AsQueryable();

        if (start.HasValue)
        {
            query = query.Where(e => e.Date >= start.Value.Date);
        }

        if (end.HasValue)
        {
            var endExclusive = end.Value.Date.AddDays(1);
            query = query.Where(e => e.Date < endExclusive);
        }

        // 分類小計（v35）只套用日期條件、不受分類篩選影響：選了某分類時仍看得到其他分類的金額，點小計即可切換。
        // 支出筆數不多，取回金額後在記憶體分組，避開 SQLite（測試）不支援 decimal 彙總的問題
        var categoryRows = await query.Select(e => new { e.Category, e.Amount }).ToListAsync();
        var categoryTotals = categoryRows
            .GroupBy(e => e.Category)
            .OrderBy(g => g.Key)
            .Select(g => new ExpenseCategoryTotal(g.Key, g.Sum(e => e.Amount)))
            .ToList();

        if (category.HasValue)
        {
            query = query.Where(e => e.Category == category.Value);
        }

        // 支出總額需涵蓋所有符合條件的資料，不能只加總目前這一頁
        var totalAmount = await query.SumAsync(e => e.Amount);
        var results = await PagedList<Expense>.CreateAsync(query.OrderByDescending(e => e.Date).ThenByDescending(e => e.Id), page);
        var pendingStaffMeals = await _db.StaffMeals
            .Include(m => m.Items)
            .Include(m => m.CreatedByEmployee)
            .Where(m => m.ExpenseId == null)
            .OrderBy(m => m.BusinessDate).ThenBy(m => m.Id)
            .ToListAsync();

        return View(new ExpenseSearchViewModel
        {
            Start = start,
            End = end,
            Category = category,
            Results = results,
            TotalAmount = totalAmount,
            CategoryTotals = categoryTotals,
            PendingStaffMeals = pendingStaffMeals
        });
    }

    /// <summary>
    /// 員工餐填成本（v41）：每筆員工餐各自填，填入時才產生一筆「員工餐」支出（日期＝員工餐的營業日，不是填寫當天）。
    /// 兩台裝置同時按填入時，以「ExpenseId 仍為空才更新」的條件更新搶占，只有一筆支出會留下，另一筆整個交易退回。
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> FillStaffMealCost(int staffMealId, decimal amount)
    {
        // 金額規則同一般支出（CreateExpenseCommand.Amount）：1～10,000,000 的整數
        if (amount < 1 || amount > 10_000_000 || amount != decimal.Truncate(amount))
        {
            TempData["Error"] = "金額需為 1 到 10,000,000 的整數。";
            return RedirectToAction(nameof(Index));
        }

        var meal = await _db.StaffMeals.Include(m => m.Items).SingleOrDefaultAsync(m => m.Id == staffMealId);
        if (meal is null)
        {
            return NotFound();
        }
        if (meal.ExpenseId is not null)
        {
            TempData["Error"] = "此筆員工餐已填成本。";
            return RedirectToAction(nameof(Index));
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        var expense = new Expense
        {
            Date = meal.BusinessDate,
            Category = ExpenseCategory.StaffMeal,
            Amount = amount,
            Note = StaffMealNote.Build(meal.Items)
        };
        _db.Expenses.Add(expense);
        await _db.SaveChangesAsync();
        var claimed = await _db.StaffMeals
            .Where(m => m.Id == staffMealId && m.ExpenseId == null)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.ExpenseId, expense.Id));
        if (claimed == 0)
        {
            await transaction.RollbackAsync();
            TempData["Error"] = "此筆員工餐已填成本。";
            return RedirectToAction(nameof(Index));
        }
        await transaction.CommitAsync();

        TempData["Success"] = $"已填入員工餐成本 ${amount:F0}。";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>員工餐支出只由填成本產生（v41），手動新增或改成員工餐分類會和員工餐紀錄對不上；原本就是員工餐的可維持。</summary>
    private void ValidateStaffMealCategory(ExpenseCategory category, ExpenseCategory? original, string fieldName)
    {
        if (category == ExpenseCategory.StaffMeal && original != ExpenseCategory.StaffMeal)
        {
            ModelState.AddModelError(fieldName, "員工餐支出請從上方「員工餐待填成本」填入");
        }
    }

    [HttpGet]
    public IActionResult Create()
    {
        // 支出以營業日記帳（v12）：打烊後凌晨記帳仍帶入當晚的營業日，報表才能與同晚的營收對上
        return View(new CreateExpenseCommand(TaipeiTime.BusinessToday, ExpenseCategory.Ingredients, 0, null));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateExpenseCommand command)
    {
        ValidateExpenseDate(command.Date, nameof(command.Date));
        ValidateStaffMealCategory(command.Category, null, nameof(command.Category));
        if (!ModelState.IsValid)
        {
            return View(command);
        }

        _db.Expenses.Add(new Expense
        {
            Date = command.Date,
            Category = command.Category,
            Amount = command.Amount,
            Note = TextInput.Clean(command.Note)
        });
        await _db.SaveChangesAsync();
        TempData["Success"] = "已新增支出記錄。";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var expense = await _db.Expenses.FindAsync(id);
        if (expense is null)
        {
            return NotFound();
        }

        return View(new UpdateExpenseCommand(expense.Id, expense.Date, expense.Category, expense.Amount, expense.Note));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(UpdateExpenseCommand command)
    {
        ValidateExpenseDate(command.Date, nameof(command.Date));
        var expense = await _db.Expenses.FindAsync(command.Id);
        if (expense is null)
        {
            return NotFound();
        }

        ValidateStaffMealCategory(command.Category, expense.Category, nameof(command.Category));
        if (!ModelState.IsValid)
        {
            return View(command);
        }

        expense.Date = command.Date;
        expense.Category = command.Category;
        expense.Amount = command.Amount;
        expense.Note = TextInput.Clean(command.Note);
        await _db.SaveChangesAsync();
        TempData["Success"] = "已更新支出記錄。";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// 支出僅登記已發生的費用，營業日不可晚於目前營業日（v12，06:00 切換）；
    /// 補登過去日期最早到 <see cref="QueryDates.MinDate"/>（v40）：年份打錯（0202、1926）會記到報表找不到的日期。
    /// </summary>
    private void ValidateExpenseDate(DateTime date, string fieldName)
    {
        if (date.Date > TaipeiTime.BusinessToday)
        {
            ModelState.AddModelError(fieldName, "營業日不可晚於目前營業日");
        }
        else if (date.Date < QueryDates.MinDate)
        {
            ModelState.AddModelError(fieldName, $"營業日不可早於 {QueryDates.MinDate:yyyy-MM-dd}，請確認年份");
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var expense = await _db.Expenses.FindAsync(id);
        if (expense is null)
        {
            return NotFound();
        }

        _db.Expenses.Remove(expense);
        await _db.SaveChangesAsync();
        TempData["Success"] = "已刪除支出記錄。";
        return RedirectToAction(nameof(Index));
    }
}
