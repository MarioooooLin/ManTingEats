namespace ManTingEats.Models;

/// <summary>
/// 查詢頁的起訖日篩選（v40，見 Views/Shared/_DateRangeFilter）：同一個日曆點開始與結束日，選完自動查詢。
/// <paramref name="Max"/> 為日曆可選的最晚日期，未指定時用 <see cref="Services.QueryDates.MaxDate"/>；
/// 訂單不會有未來的資料，訂單查詢傳入今天營業日，避免點到未來日期查出空結果。
/// </summary>
public sealed record DateRangeFilter(string Label, DateTime? Start, DateTime? End, DateTime? Max = null);

/// <summary>
/// 起訖日快捷按鈕（v40，見 Views/Shared/_DateQuickRanges）：今天／昨天／本週／本月／上個月一點就查。
/// <paramref name="RouteValues"/> 為要保留的其他查詢條件（例如狀態、分類），切換日期時不會被清掉。
/// </summary>
public sealed record DateQuickRanges(string Action, IReadOnlyDictionary<string, string?> RouteValues, DateTime? Start, DateTime? End);
