using ManTingEats.Models.Commands;
using ManTingEats.Models.Entities;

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

    public bool IsReclose => LatestClosing is not null;
}

/// <summary>日結紀錄列表的一列：該營業日最後一次日結與日結次數。</summary>
public sealed record DailyClosingHistoryRow(DailyClosing Latest, int ClosingCount);

public sealed class DailyClosingHistoryViewModel
{
    public required PagedList<DailyClosing> Page { get; init; }
    public required IReadOnlyList<DailyClosingHistoryRow> Rows { get; init; }
}
