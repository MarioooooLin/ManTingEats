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

    /// <summary>
    /// 分類內的顯示順序（v40）：店長在菜單管理上移／下移，點餐頁、日結外送品項依此排列（常點的放前面）。
    /// 既有品項皆為 0，同值時依名稱排列，因此加入欄位後的順序與原本（依名稱）相同；第一次移動時整個分類重新編號。
    /// </summary>
    public int SortOrder { get; set; }

    public ICollection<OrderItem> OrderItems { get; set; } = new List<OrderItem>();
}
