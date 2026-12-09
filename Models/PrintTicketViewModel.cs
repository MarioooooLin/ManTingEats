using ManTingEats.Models.Entities;
using ManTingEats.Services;

namespace ManTingEats.Models;

/// <summary>PassPRNT 出單頁的資料：出單內容（版面見 Views/Order/_Ticket.cshtml）與印完的回呼路徑。</summary>
public sealed class PrintTicketViewModel
{
    public required Order Order { get; init; }

    /// <summary>出單標題：全　單／加　點／改　單／改單＋加點／補　印。</summary>
    public required string Title { get; init; }

    /// <summary>這張單要列出的品項；加點單只列本次新增（改單品項另列於 ChangedItems），全單與補印列全部。</summary>
    public required IReadOnlyList<OrderItem> Items { get; init; }

    /// <summary>
    /// 改單區塊（v46）：已出單後被修改、改單還沒印的品項與各欄位「原 → 新」，印在加點品項之前。
    /// 全單與補印一律為空：全單本來就列出每道的目前內容，補印是重印整張單。
    /// </summary>
    public IReadOnlyList<ChangedTicketItem> ChangedItems { get; init; } = [];

    public required string TotalLabel { get; init; }

    /// <summary>台灣時間；容器時區為 UTC，不可直接用 DateTime.Now。</summary>
    public required DateTime PrintedAt { get; init; }

    /// <summary>PassPRNT 印完要回到的站內路徑（相對路徑，由前端補上目前網域，避免反向代理後主機名稱判斷錯誤）。</summary>
    public required string ResultPath { get; init; }

    /// <summary>
    /// 是否在廚房單後附上顧客聯（只印單號，v19）。店內沒有桌號，客人憑單號加點與取餐，
    /// 因此只有第一次出單（全單）附上；加點與補印時客人手上已有單號，不再印。
    /// </summary>
    public bool IncludeCustomerCopy { get; init; }
}

/// <summary>改單上的一道品項（v46）：Item 為修改後的內容，用來印新份數與新金額；Diffs 為份數、辣度、加料、備註四列。</summary>
public sealed record ChangedTicketItem(OrderItem Item, IReadOnlyList<FieldDiff> Diffs);
