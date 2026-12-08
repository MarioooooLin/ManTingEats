namespace ManTingEats.Models.Commands;

public static class EventTagLimits
{
    /// <summary>標籤是按鈕上的短字，同備註選項的限制。</summary>
    public const int MaxNameLength = 20;
}

/// <summary>事先登記未來活動（v45）：同一天可勾多個標籤。</summary>
public sealed record RegisterEventCommand(DateTime Date, IReadOnlyList<int>? EventTagIds);
