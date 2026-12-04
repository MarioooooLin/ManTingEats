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

    /// <summary>有員工餐待填成本的營業日（v42），不受查詢條件影響：忘記填的舊日子也要提醒，點日期到該日日結頁補填</summary>
    public IReadOnlyList<DateTime> PendingStaffMealDates { get; init; } = [];
}

public sealed record ExpenseCategoryTotal(ExpenseCategory Category, decimal Amount);
