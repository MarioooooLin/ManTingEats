namespace ManTingEats.Models.Entities;

/// <summary>
/// 員工餐（v41）：員工在 iPad 自己點，只記品項與份數、不出單（口頭告訴廚房）。
/// 成本（v42）由店長在該營業日的日結頁填入，只記在這裡供參考：不是支出、不算淨利（食材採購已記過支出），
/// 也沒有從抽屜付現金，不影響日結的應有現金。
/// </summary>
public sealed class StaffMeal
{
    public int Id { get; set; }

    /// <summary>營業日（06:00 切換）：凌晨吃的算前一晚，日結與報表才對得上。</summary>
    public DateTime BusinessDate { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public int CreatedByEmployeeId { get; set; }
    public Employee? CreatedByEmployee { get; set; }

    /// <summary>成本（v42）；空值代表待填。店長可隨時補填或更正，不必重新日結。</summary>
    public decimal? Cost { get; set; }
    public DateTime? CostFilledAt { get; set; }
    public int? CostFilledByEmployeeId { get; set; }
    public Employee? CostFilledByEmployee { get; set; }

    public List<StaffMealItem> Items { get; set; } = [];
}
