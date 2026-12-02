namespace ManTingEats.Models.Entities;

/// <summary>
/// 日結時登記的外送品項份數（v35）：外送單在平台 App 處理、不經過本系統點餐，
/// 店家照平台後台抄各品項當日賣出份數，報表才看得到外送賣了哪些品項。
/// 跟著日結存成快照（重新日結會整份重存），只存有份數的品項。
/// </summary>
public sealed class DailyClosingDeliveryItem
{
    public int Id { get; set; }

    public int DailyClosingId { get; set; }
    public DailyClosing? DailyClosing { get; set; }

    public int MenuItemId { get; set; }
    public MenuItem? MenuItem { get; set; }

    public int UberEatsQuantity { get; set; }
    public int FoodpandaQuantity { get; set; }
}
