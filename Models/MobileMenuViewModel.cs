namespace ManTingEats.Models;

public sealed record MobileMenuItem(int Id, string Name, decimal Price, bool SupportsAddOns, bool SupportsSpiceLevel);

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
}
