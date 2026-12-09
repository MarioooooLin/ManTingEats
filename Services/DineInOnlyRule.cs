using ManTingEats.Models.Entities;

namespace ManTingEats.Services;

/// <summary>
/// 限內用品項規則（v47）：店員端（加點、改外帶）與手機端（送出、店員確認）共用同一份品名組字與訊息，
/// 避免各處自己拼字串而措辭不一。只負責判斷與文字，要不要擋由呼叫端決定。
/// </summary>
public static class DineInOnlyRule
{
    /// <summary>
    /// 回傳外帶時不能點的品名（去 emoji、去重、以「、」連接，依傳入順序）；沒有限內用品項時回傳 null。
    /// 去重是因為同一品項可能以不同客製化多列出現，訊息只需要列一次。
    /// </summary>
    public static string? TakeoutViolationNames(IEnumerable<MenuItem> items)
    {
        var names = items
            .Where(i => i.DineInOnly)
            .Select(i => OrderTicket.StripEmoji(i.Name))
            .Distinct()
            .ToList();
        return names.Count == 0 ? null : string.Join("、", names);
    }

    /// <summary>店員在外帶單加點時擋下。</summary>
    public static string StaffAddMessage(string names) => $"「{names}」限內用，外帶單不能點";

    /// <summary>店員把訂單改成外帶時擋下（訂單內仍有限內用品項）。</summary>
    public static string ChangeToTakeoutMessage(string names) => $"這張單有限內用品項（{names}），不能改外帶";

    /// <summary>顧客手機選外帶送出時擋下。</summary>
    public static string MobileSubmitMessage(string names) => $"「{names}」限內用，請改選內用或移除";

    /// <summary>店員確認外帶點單時，依當下菜單重驗發現品項已改為限內用。</summary>
    public static string MobileConfirmMessage(string names) => $"「{names}」已改為限內用，請刪除此單並請客人到櫃台點餐";
}
