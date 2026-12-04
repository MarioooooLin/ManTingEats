namespace ManTingEats.Models.Entities;

/// <summary>
/// 員工餐（v41）：員工在 iPad 自己點，只記品項與份數、不出單（口頭告訴廚房）。
/// 成本由店長事後在支出記錄逐筆填入，填入時才產生一筆「員工餐」支出並以 <see cref="ExpenseId"/> 連結；
/// 支出被刪除時 ExpenseId 設為空，員工餐回到「待填成本」，份數紀錄不受影響（報表叫貨要用）。
/// </summary>
public sealed class StaffMeal
{
    public int Id { get; set; }

    /// <summary>營業日（06:00 切換）：凌晨吃的算前一晚，報表與支出日期才對得上。</summary>
    public DateTime BusinessDate { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public int CreatedByEmployeeId { get; set; }
    public Employee? CreatedByEmployee { get; set; }

    public int? ExpenseId { get; set; }
    public Expense? Expense { get; set; }

    public List<StaffMealItem> Items { get; set; } = [];
}
