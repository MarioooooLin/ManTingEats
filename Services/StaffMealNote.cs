using ManTingEats.Models.Entities;

namespace ManTingEats.Services;

/// <summary>
/// 員工餐支出的備註（v41）：「員工餐：品名×份數、品名×份數」，店長在支出記錄一眼看出這筆成本是哪一餐。
/// 支出備註欄位上限 200 字，品項多時截斷並以「…」結尾，完整明細仍在員工餐紀錄。
/// </summary>
public static class StaffMealNote
{
    /// <summary>品項摘要；依送出順序（Id）排列，資料庫 Include 回來的順序不固定，畫面與備註才會一致。</summary>
    public static string Summary(IEnumerable<StaffMealItem> items) =>
        string.Join("、", items.OrderBy(i => i.Id).Select(i => $"{i.MenuItemName}×{i.Quantity}"));

    public static string Build(IEnumerable<StaffMealItem> items, int maxLength = 200)
    {
        var note = "員工餐：" + Summary(items);
        if (note.Length <= maxLength)
        {
            return note;
        }

        // 品名可能有 emoji（兩個 UTF-16 字元）：切點落在中間時再退一格，留下半個字元會讓 MySQL utf8mb4 寫入失敗
        var cut = maxLength - 1;
        if (char.IsHighSurrogate(note[cut - 1]))
        {
            cut--;
        }
        return note[..cut] + "…";
    }
}
