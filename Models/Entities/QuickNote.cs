namespace ManTingEats.Models.Entities;

/// <summary>
/// 點餐備註快選選項（v21）：由店長在菜單管理維護，取代原本寫死在點餐頁的清單。
/// 可指定分類（例如「喝」才有少冰、去冰），CategoryId 為 null 表示所有分類共用。
/// 訂單品項的備註存的是文字本身，不參照本表，因此選項可直接刪除，不影響歷史訂單。
/// </summary>
public sealed class QuickNote
{
    public int Id { get; set; }
    public required string Text { get; set; }

    /// <summary>適用分類；null 表示所有分類共用。</summary>
    public int? CategoryId { get; set; }
    public MenuCategory? Category { get; set; }

    /// <summary>點餐頁按鈕順序，由小到大；只在同一個適用範圍（同分類或共用）內以上移／下移調整。</summary>
    public int SortOrder { get; set; }
}
