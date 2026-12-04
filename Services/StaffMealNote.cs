using ManTingEats.Models.Entities;

namespace ManTingEats.Services;

/// <summary>員工餐品項摘要（v41）：「品名×份數、品名×份數」，員工餐頁與日結頁共用。</summary>
public static class StaffMealNote
{
    /// <summary>依送出順序（Id）排列：資料庫 Include 回來的順序不固定，各畫面才會一致。</summary>
    public static string Summary(IEnumerable<StaffMealItem> items) =>
        string.Join("、", items.OrderBy(i => i.Id).Select(i => $"{i.MenuItemName}×{i.Quantity}"));
}
