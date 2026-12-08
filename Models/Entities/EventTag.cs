namespace ManTingEats.Models.Entities;

/// <summary>活動標籤（v45）：影響來客的事件，例如廟會、演唱會。只能停用不能刪除，以免歷史紀錄遺失。</summary>
public sealed class EventTag
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>顯示順序，由小到大。</summary>
    public int SortOrder { get; set; }
}
