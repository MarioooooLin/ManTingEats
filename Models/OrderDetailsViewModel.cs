using ManTingEats.Models.Entities;

namespace ManTingEats.Models;

public sealed class OrderDetailsViewModel
{
    public required Order Order { get; init; }
    public required List<MenuItem> ActiveMenuItems { get; init; }
    public required List<AddOn> ActiveAddOns { get; init; }

    /// <summary>
    /// 各分類點餐頁的備註快選（v21）：鍵為分類 Id，值為「共用＋該分類專屬」的選項文字，已依店長設定的順序排好。
    /// </summary>
    public required Dictionary<int, List<string>> QuickNotesByCategory { get; init; }

    /// <summary>目前裝置為手機（v14）：送出後不自動出單、不顯示「確認訂單」，改提示到 iPad 出單。</summary>
    public bool IsPhone { get; init; }
}
