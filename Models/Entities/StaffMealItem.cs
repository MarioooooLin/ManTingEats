namespace ManTingEats.Models.Entities;

/// <summary>員工餐的品項（v41）。品名存送出當時的名稱，之後菜單改名，舊紀錄與支出備註仍看得懂。</summary>
public sealed class StaffMealItem
{
    public int Id { get; set; }

    public int StaffMealId { get; set; }
    public StaffMeal? StaffMeal { get; set; }

    public int MenuItemId { get; set; }
    public MenuItem? MenuItem { get; set; }

    public string MenuItemName { get; set; } = string.Empty;

    public int Quantity { get; set; }
}
