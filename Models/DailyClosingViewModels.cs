using ManTingEats.Models.Commands;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using ManTingEats.Services;

namespace ManTingEats.Models;

/// <summary>某營業日即時計算的彙總（尚未存檔）；算法與營收報表一致。</summary>
public sealed record DailyClosingSummary(
    decimal Revenue,
    decimal ExpenseTotal,
    decimal DiscountTotal,
    int CompletedOrderCount,
    int VoidedOrderCount);

public sealed class DailyClosingViewModel
{
    public required DateTime BusinessDate { get; init; }
    public required DailyClosingSummary Summary { get; init; }

    /// <summary>到該營業日為止開立、尚未結帳的訂單；有任何一張就不能日結。</summary>
    public required IReadOnlyList<Order> OpenOrders { get; init; }

    /// <summary>該營業日最後一次日結；null 代表尚未日結。</summary>
    public DailyClosing? LatestClosing { get; init; }

    public required CloseDayCommand Form { get; init; }

    /// <summary>外送品項份數表要列的品項（v35）：上架品項＋表單中已有份數的下架品項，依分類順序。</summary>
    public IReadOnlyList<MenuItem> DeliveryMenuItems { get; init; } = [];

    /// <summary>該營業日的員工餐（v42）：店長在日結頁填成本；成本不是支出、不影響應有現金。</summary>
    public IReadOnlyList<StaffMeal> StaffMeals { get; init; } = [];

    public int PendingStaffMealCount => StaffMeals.Count(m => m.Cost is null);

    /// <summary>營業日的節日（v45），純文字顯示在日結頁上方，不需要店員處理。</summary>
    public IReadOnlyList<Holiday> Holidays { get; init; } = [];

    /// <summary>活動標籤選項：啟用中的標籤，加上該日已記錄但已停用的（才看得到並可保留），依 SortOrder。</summary>
    public IReadOnlyList<EventTag> TagOptions { get; init; } = [];

    public bool IsReclose => LatestClosing is not null;
}

/// <summary>日結紀錄列表的一列：該營業日最後一次日結與日結次數。</summary>
/// <summary>DayText 為天氣、體感、節日、活動的合併文字（v45），沒有任何資訊時為空字串。</summary>
public sealed record DailyClosingHistoryRow(DailyClosing Latest, int ClosingCount, string DayText);

public sealed class DailyClosingHistoryViewModel
{
    public required PagedList<DailyClosing> Page { get; init; }
    public required IReadOnlyList<DailyClosingHistoryRow> Rows { get; init; }
}

/// <summary>事後修改天氣與活動頁（v45）。</summary>
public sealed class EditDayInfoViewModel
{
    public required DateTime BusinessDate { get; init; }
    public required EditDayInfoCommand Form { get; init; }
    public IReadOnlyList<Holiday> Holidays { get; init; } = [];

    /// <summary>與日結頁相同：啟用中的標籤，加上該日已記錄但已停用的。</summary>
    public IReadOnlyList<EventTag> TagOptions { get; init; } = [];
}

/// <summary>
/// 天氣、體感、活動選擇器（_DayInfoPicker）的資料，日結頁與修改頁共用同一份標記。
/// Prefix 為欄位名稱前綴（日結頁為 "Form."，修改頁為空）；AllowBlank 時多出「不填」選項供清除。
/// </summary>
public sealed record DayInfoPickerModel(
    string Prefix,
    Weather? Weather,
    Feel? Feel,
    IReadOnlyList<int> EventTagIds,
    IReadOnlyList<EventTag> TagOptions,
    bool WeatherRequired,
    bool AllowBlank,
    bool ShowManageTagsLink);
