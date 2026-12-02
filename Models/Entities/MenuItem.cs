namespace ManTingEats.Models.Entities;

public sealed class MenuItem
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public int CategoryId { get; set; }
    public MenuCategory Category { get; set; } = null!;
    public decimal Price { get; set; }
    public bool IsActive { get; set; } = true;
    public bool SupportsAddOns { get; set; }
    public bool SupportsSpiceLevel { get; set; }

    /// <summary>
    /// 品項編號（v35，選填）：紙本點單與點餐頁都標同一個號碼，尖峰時直接輸入編號加入清單，不必在菜單裡找。
    /// 不可重複（含已下架，同名稱規則），重新上架時不會撞號。
    /// </summary>
    public int? Code { get; set; }

    public ICollection<OrderItem> OrderItems { get; set; } = new List<OrderItem>();
}
