using ManTingEats.Models.Enums;

namespace ManTingEats.Models.Entities;

/// <summary>
/// 營業日資訊（v45）：每個營業日最多一筆，記錄天氣、體感與活動標籤，供日後對照營收。
/// 天氣與體感可為 null（未填）；節日由 HolidayCalendar 計算，不存資料庫。
/// </summary>
public sealed class DayInfo
{
    public int Id { get; set; }

    /// <summary>營業日（只有日期）；每日唯一。</summary>
    public DateTime BusinessDate { get; set; }

    public Weather? Weather { get; set; }
    public Feel? Feel { get; set; }

    public List<DayInfoEventTag> EventTags { get; set; } = new();

    public int? UpdatedByEmployeeId { get; set; }
    public Employee? UpdatedByEmployee { get; set; }
    public DateTime UpdatedAt { get; set; }
}
