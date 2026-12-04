using ManTingEats.Models.Entities;

namespace ManTingEats.Models;

/// <summary>員工餐頁（v41）：可點的上架品項（含分類，依菜單順序），以及今天營業日已記錄的員工餐。</summary>
public sealed class StaffMealViewModel
{
    public required List<MenuItem> MenuItems { get; init; }
    public required List<StaffMeal> Today { get; init; }
}
