using System.ComponentModel.DataAnnotations;

namespace ManTingEats.Models.Commands;

public static class QuickNoteLimits
{
    /// <summary>選項是按鈕上的短字，太長會把面板擠成很多行。</summary>
    public const int MaxTextLength = 20;

    /// <summary>
    /// 每個分類在點餐頁最多顯示的選項數（共用＋該分類專屬，v21 使用者決議）。按鈕太多會把客製化面板擠滿，反而不好找。
    /// </summary>
    public const int MaxPerCategory = 12;
}

/// <summary>CategoryId 為 null 表示所有分類共用。</summary>
public sealed record CreateQuickNoteCommand(
    [property: Display(Name = "備註文字")][Required(ErrorMessage = "請輸入備註文字")][StringLength(QuickNoteLimits.MaxTextLength, ErrorMessage = "備註文字不得超過 {1} 字")] string Text,
    [property: Display(Name = "適用分類")] int? CategoryId);

public sealed record UpdateQuickNoteCommand(
    int Id,
    [property: Display(Name = "備註文字")][Required(ErrorMessage = "請輸入備註文字")][StringLength(QuickNoteLimits.MaxTextLength, ErrorMessage = "備註文字不得超過 {1} 字")] string Text,
    [property: Display(Name = "適用分類")] int? CategoryId);
