namespace ManTingEats.Models.Entities;

/// <summary>營業日與活動標籤的多對多關聯（v45）。</summary>
public sealed class DayInfoEventTag
{
    public int DayInfoId { get; set; }
    public DayInfo? DayInfo { get; set; }
    public int EventTagId { get; set; }
    public EventTag? EventTag { get; set; }
}
