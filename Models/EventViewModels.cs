using ManTingEats.Models.Entities;
using ManTingEats.Services;

namespace ManTingEats.Models;

public sealed class EventIndexViewModel
{
    /// <summary>"events" 或 "tags"，決定預設顯示的分頁。</summary>
    public required string Tab { get; init; }
    public required DateTime Today { get; init; }
    public required List<UpcomingEventRow> Upcoming { get; init; }

    /// <summary>全部標籤（含停用），依 SortOrder；登記表單只列其中啟用中的。</summary>
    public required List<EventTag> Tags { get; init; }
}

/// <summary>未來活動的一列：該日已登記的標籤與自動節日（供參考）。</summary>
public sealed record UpcomingEventRow(DateTime Date, IReadOnlyList<EventTag> Tags, IReadOnlyList<Holiday> Holidays);
