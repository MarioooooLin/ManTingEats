using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;

namespace ManTingEats.Models;

public sealed class ExpenseSearchViewModel
{
    public DateTime? Start { get; set; }
    public DateTime? End { get; set; }
    public ExpenseCategory? Category { get; set; }
    public required PagedList<Expense> Results { get; init; }
    public decimal TotalAmount { get; init; }

    /// <summary>日期區間內各分類小計（v35），不受分類篩選影響；沒有支出的分類不列出</summary>
    public IReadOnlyList<ExpenseCategoryTotal> CategoryTotals { get; init; } = [];

    /// <summary>尚未填成本的員工餐（v41），不受查詢條件影響：忘記填的舊紀錄也要看得到</summary>
    public IReadOnlyList<StaffMeal> PendingStaffMeals { get; init; } = [];
}

public sealed record ExpenseCategoryTotal(ExpenseCategory Category, decimal Amount);
