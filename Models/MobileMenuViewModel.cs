namespace ManTingEats.Models;

/// <summary>DineInOnly（v47）：品名旁顯示「限內用」，並讓前端在選外帶送出前先提示（伺服器仍會擋）。</summary>
public sealed record MobileMenuItem(int Id, string Name, decimal Price, bool SupportsAddOns, bool SupportsSpiceLevel, bool DineInOnly);

public sealed record MobileMenuCategory(int Id, string Name, List<MobileMenuItem> Items);

public sealed record MobileMenuAddOn(int Id, string Name, decimal Price);

/// <summary>快選備註；CategoryId 為 null 表示各分類共用。</summary>
public sealed record MobileMenuQuickNote(int Id, string Text, int? CategoryId);

/// <summary>顧客點餐頁資料（v44.1）：只含顧客需要的欄位，不外露品項代號、排序等後台資訊。</summary>
public sealed class MobileMenuViewModel
{
    public List<MobileMenuCategory> Categories { get; init; } = [];
    public List<MobileMenuAddOn> AddOns { get; init; } = [];
    public List<MobileMenuQuickNote> QuickNotes { get; init; } = [];

    /// <summary>目前營業日（yyyy-MM-dd），購物車 localStorage 鍵含此值，跨營業日自動換新。</summary>
    public string BusinessDate { get; init; } = "";

    /// <summary>送出失敗的訊息；null 表示沒有錯誤。</summary>
    public string? Error { get; init; }

    /// <summary>加點模式（v44.2）的原單；null 為一般點餐。加點一律內用，頁面改顯示「這次要打包帶走」而不是內用／外帶。</summary>
    public int? AddOnTargetOrderId { get; init; }

    /// <summary>原單單號，加點頁標題顯示「加點到 #N」。</summary>
    public int? AddOnDailyNumber { get; init; }

    /// <summary>加點頁「回到我的單」要回的狀態頁（手機點單 Id，路由 /m/Order/{id}）；加點路由用的是訂單 Id，兩者不同。</summary>
    public int? AddOnReturnMobileOrderId { get; init; }
}
