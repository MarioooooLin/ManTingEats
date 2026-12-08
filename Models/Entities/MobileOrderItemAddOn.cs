namespace ManTingEats.Models.Entities;

/// <summary>手機點單品項的加料（v44.1）；名稱與單價為送出當下的快照。</summary>
public sealed class MobileOrderItemAddOn
{
    public int Id { get; set; }

    public int MobileOrderItemId { get; set; }
    public MobileOrderItem? MobileOrderItem { get; set; }

    public int AddOnId { get; set; }
    public AddOn? AddOn { get; set; }

    public string AddOnName { get; set; } = "";
    public decimal UnitPrice { get; set; }
    public int Quantity { get; set; }
}
