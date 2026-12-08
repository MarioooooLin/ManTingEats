namespace ManTingEats.Models.Entities;

/// <summary>手機點單品項（v44.1）。名稱與單價為送出當下的快照，供佇列顯示，不受日後改菜單影響。</summary>
public sealed class MobileOrderItem
{
    public int Id { get; set; }

    public int MobileOrderId { get; set; }
    public MobileOrder? MobileOrder { get; set; }

    public int MenuItemId { get; set; }
    public MenuItem? MenuItem { get; set; }

    public string MenuItemName { get; set; } = "";
    public decimal UnitPrice { get; set; }
    public int Quantity { get; set; }
    public int? SpiceLevel { get; set; }

    /// <summary>快選備註文字，以「、」連接。</summary>
    public string? QuickNotes { get; set; }

    /// <summary>顧客自填備註，最多 20 字。</summary>
    public string? CustomerNote { get; set; }

    public List<MobileOrderItemAddOn> AddOns { get; set; } = new();
}
