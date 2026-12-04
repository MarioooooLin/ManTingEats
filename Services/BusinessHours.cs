namespace ManTingEats.Services;

/// <summary>
/// 可接受訂位的時段（v40，使用者決定 17:30–01:00）：營業到 02:00，最後可訂時段為 01:00。
/// 時段跨過午夜，判斷時分成「17:30 以後」或「01:00 以前（含）」兩段。
/// </summary>
public static class BusinessHours
{
    public static readonly TimeSpan ReservationStart = new(17, 30, 0);
    public static readonly TimeSpan ReservationEnd = new(1, 0, 0);

    /// <summary>給畫面提示用的文字。</summary>
    public const string ReservationText = "17:30～01:00";

    public static bool IsReservable(DateTime taipeiTime)
    {
        var time = taipeiTime.TimeOfDay;
        return time >= ReservationStart || time <= ReservationEnd;
    }
}
