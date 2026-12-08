namespace ManTingEats.Models;

/// <summary>
/// 今日概況（v35，店長首頁）：一眼看完今天營業日的狀況，有待處理的事（未結帳、待出單、前一天沒日結）才需要點進去。
/// 營收算法與日結、營收報表相同（依結帳時間落在營業日內的已結帳訂單實收）。
/// </summary>
public sealed class TodayOverviewViewModel
{
    public required DateTime BusinessDate { get; init; }
    public decimal Revenue { get; init; }
    public int CompletedOrderCount { get; init; }
    public int OpenOrderCount { get; init; }
    public decimal OpenOrderAmount { get; init; }
    public int PendingPrintOrderCount { get; init; }
    public decimal ExpenseTotal { get; init; }

    /// <summary>前一個營業日是否已日結；沒日結時提醒補做（外送數字也要靠日結填）。</summary>
    public bool PreviousDayClosed { get; init; }

    /// <summary>今天營業日的訂位（v35），依時間排序；含已過時間的，店長可對照有沒有來。</summary>
    public IReadOnlyList<Entities.Reservation> TodayReservations { get; init; } = [];

    /// <summary>今天與明天的節日、活動提醒（v45），沒有的日子不列。</summary>
    public IReadOnlyList<Services.DayReminder> Reminders { get; init; } = [];

    /// <summary>政府日曆資料檔缺年度時的提醒文字；沒問題時為 null。</summary>
    public string? CalendarWarning { get; init; }

    public int TodayReservationPartySize => TodayReservations.Sum(r => r.PartySize);
}
