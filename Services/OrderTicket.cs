using ManTingEats.Models.Entities;

namespace ManTingEats.Services;

/// <summary>出單（PassPRNT）流程中與資料庫無關的判斷邏輯，獨立出來以便單元測試。</summary>
public static class OrderTicket
{
    /// <summary>尚未出單的品項；確認訂單時就是印這一批。</summary>
    public static List<OrderItem> PendingItems(Order order) =>
        order.Items.Where(i => !i.IsPrinted).ToList();

    /// <summary>
    /// 訂單從未出過單時印「全單」，否則印只含新品項的「加點單」。
    /// 看 SentToKitchen 而非 IsPrinted（v46）：唯一一道已出單品項被修改後會變回待出單，不可因此重印全單與顧客聯。
    /// </summary>
    public static bool IsFirstBatch(Order order) =>
        order.Items.All(i => !i.SentToKitchen);

    /// <summary>
    /// 出單標題（v46）。第一次出單一律「全單」，因為全單已列出每道的目前內容；
    /// 之後依這批是否含改單、加點品項決定，讓廚房一看標題就知道要不要對照手上的單。
    /// </summary>
    public static string Title(bool isFirstBatch, bool hasChanged, bool hasAdded) =>
        isFirstBatch ? "全　單"
        : hasChanged && hasAdded ? "改單＋加點"
        : hasChanged ? "改　單"
        : "加　點";

    /// <summary>
    /// 將送印當下記錄的品項標記為已出單，回傳實際標記的數量。
    /// 只認送印時帶出去的 ID：列印期間若有人加點，新品項不在名單內，不會被誤標為已出單；
    /// 送印後才被移除的品項則自然找不到而略過。
    /// 改單印出後廚房手上已是新內容，一併清掉原內容（v46）；沒隨這次送印的改單則保留，下次出單才印得出「原 → 新」。
    /// </summary>
    public static int MarkPrinted(Order order, IEnumerable<int> itemIds)
    {
        var ids = itemIds.ToHashSet();
        var marked = 0;
        foreach (var item in order.Items.Where(i => ids.Contains(i.Id) && !i.IsPrinted))
        {
            item.IsPrinted = true;
            item.PrintedSnapshot = null;
            marked++;
        }
        return marked;
    }

    /// <summary>
    /// 出單時去掉 emoji（v39）：品名在點餐畫面保留 emoji 方便辨識，但 PassPRNT 把出單 HTML 轉成圖片印在熱感紙上，
    /// emoji 會印成一團灰點干擾廚房閱讀。去掉後的空白一併收掉，例如「🐟 魚卵麵」印成「魚卵麵」。
    /// 範圍取常見 emoji 區段（符號與象形、雜項符號、裝飾符號、雜項技術、箭頭補充）與組字用的連接字元；中文、全形標點不受影響。
    /// </summary>
    public static string StripEmoji(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new System.Text.StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            if (!IsEmojiRune(rune.Value))
            {
                builder.Append(rune.ToString());
            }
        }
        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static bool IsEmojiRune(int value) =>
        value >= 0x1F000 && value <= 0x1FAFF     // 表情、象形、交通、國旗字母、膚色等
        || value >= 0x2600 && value <= 0x27BF    // 雜項符號、裝飾符號（☕、✨、❤）
        || value >= 0x2300 && value <= 0x23FF    // 雜項技術（⌚、⏰）
        || value >= 0x2B00 && value <= 0x2BFF    // 箭頭補充（⭐、⭕）
        || value is 0x200D or 0xFE0F or 0x20E3   // 組字連接、emoji 樣式選擇字元、數字框
        || value >= 0xE0020 && value <= 0xE007F; // 旗幟標籤

    /// <summary>品項 ID 以逗號串在 PassPRNT 回呼網址中；無法解析的片段直接略過，不讓竄改過的網址造成例外。</summary>
    public static string FormatItemIds(IEnumerable<OrderItem> items) =>
        string.Join(',', items.Select(i => i.Id));

    public static List<int> ParseItemIds(string? value) =>
        (value ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => int.TryParse(s, out var id) ? id : (int?)null)
            .OfType<int>()
            .ToList();
}
