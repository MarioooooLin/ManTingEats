using System.Globalization;
using ManTingEats.Models.Entities;

namespace ManTingEats.Services;

/// <summary>
/// 單號顯示（v43.3）：單號每個營業日重來，前幾天遺留的未結帳單與今天的單可能同號，
/// 非今天營業日的單在單號後加註日期（#3（12/06）），店員才不會把舊單當成今天的單。
/// </summary>
public static class OrderNumberText
{
    public static string Format(Order order, DateTime businessToday) =>
        order.BusinessDate.Date == businessToday.Date
            ? $"#{order.DailyNumber}"
            : $"#{order.DailyNumber}（{order.BusinessDate.ToString("MM/dd", CultureInfo.InvariantCulture)}）";
}
