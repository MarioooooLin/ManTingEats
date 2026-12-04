namespace ManTingEats.Services;

/// <summary>
/// 查詢條件與登記日期的合理範圍（v40）。
/// 日期欄位可以手動輸入，打錯年份（0202、9999）時原本會查不到資料、記帳記到報表找不到的日期，
/// 9999-12-31 再加一天甚至會丟例外變成 500；統一限制在 <see cref="MinDate"/> 到一年後。
/// </summary>
public static class QueryDates
{
    /// <summary>最早可查詢、可登記的日期：2026-10-08 開幕，取當年年初保留補登空間。</summary>
    public static readonly DateTime MinDate = new(2026, 1, 1);

    /// <summary>最晚可查詢的日期（目前營業日起一年）；訂位最遠可訂一年後，查詢範圍需涵蓋。</summary>
    public static DateTime MaxDate => TaipeiTime.BusinessToday.AddYears(1);

    /// <summary>超出範圍的日期拉回邊界（只取日期部分）；未填維持 null 代表不限。</summary>
    public static DateTime? Clamp(DateTime? date)
    {
        if (date is null)
        {
            return null;
        }

        var value = date.Value.Date;
        if (value < MinDate)
        {
            return MinDate;
        }
        return value > MaxDate ? MaxDate : value;
    }

    /// <summary>起訖日：先拉回合理範圍，開始日晚於結束日時對調（比照營收報表），不再默默顯示空結果。</summary>
    public static (DateTime? Start, DateTime? End) Normalize(DateTime? start, DateTime? end)
    {
        var s = Clamp(start);
        var e = Clamp(end);
        return s > e ? (e, s) : (s, e);
    }

    /// <summary>查詢條件的列舉值：竄改過的網址帶入未定義的值時視為未篩選，而不是查出空結果。</summary>
    public static TEnum? Defined<TEnum>(TEnum? value) where TEnum : struct, Enum =>
        value.HasValue && Enum.IsDefined(value.Value) ? value : null;
}
