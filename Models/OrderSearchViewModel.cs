using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;

namespace ManTingEats.Models;

/// <summary>訂單工作頁（v35）：開單、找單與所有未結帳訂單。</summary>
public sealed class OrderIndexViewModel
{
    /// <summary>所有未結帳訂單（v19），不限營業日、先開的在前，方便依單號找單加點或結帳。</summary>
    public IReadOnlyList<Order> OpenOrders { get; init; } = [];

    /// <summary>所有尚未結帳的訂單張數（含今天與以前營業日）。</summary>
    public int OpenCount => OpenOrders.Count;

    /// <summary>未結帳訂單的待出單份數（訂單 ID → 份數），沒有待出單的不在其中（v14）。</summary>
    public IReadOnlyDictionary<int, int> PendingPrintCounts { get; init; } = new Dictionary<int, int>();

    /// <summary>未結帳且沒有任何品項的空單 ID（v48），列表標「空單」並可直接取消。</summary>
    public IReadOnlySet<int> EmptyOrderIds { get; init; } = new HashSet<int>();
}

/// <summary>訂單查詢頁（v35 從訂單頁拆出）。</summary>
public sealed class OrderSearchViewModel
{
    /// <summary>是否帶了查詢條件；false 為預設畫面（今天營業日最新 10 筆）。</summary>
    public bool IsSearch { get; init; }

    /// <summary>營業日區間（06:00 切換，含起訖當天）；留空代表該端不限。</summary>
    public DateTime? Start { get; init; }
    public DateTime? End { get; init; }
    public OrderStatus? Status { get; init; }

    public required PagedList<Order> Results { get; init; }

    /// <summary>未結帳訂單的待出單份數（訂單 ID → 份數），沒有待出單的不在其中（v14）。</summary>
    public IReadOnlyDictionary<int, int> PendingPrintCounts { get; init; } = new Dictionary<int, int>();
}
