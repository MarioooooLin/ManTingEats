using ManTingEats.Models.Enums;

namespace ManTingEats.Models.Commands;

/// <summary>
/// 顧客手機送出的單一品項（v44.1）。刻意不含價格與品名：價格只由伺服器依菜單重算，
/// 表單夾帶的任何價格欄位都不會被綁定（spec §3、§6）。
/// </summary>
public sealed record MobileSubmitItem(
    int MenuItemId,
    int Quantity,
    int? SpiceLevel,
    List<int>? QuickNoteIds,
    string? CustomerNote,
    List<AddOnSelectionCommand>? AddOns);

/// <summary>顧客送出的整張點單；前端把購物車轉成 Items[i].xxx 表單欄位（比照員工點餐頁）。</summary>
public sealed record MobileSubmitCommand(OrderChannel Channel, List<MobileSubmitItem> Items);
