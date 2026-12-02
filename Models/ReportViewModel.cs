using ManTingEats.Models.Enums;

namespace ManTingEats.Models;

public sealed record ChannelRevenue(OrderChannel Channel, decimal Amount, int OrderCount = 0);

public sealed record MenuItemSales(string MenuItemName, int Quantity, decimal Amount)
{
    /// <summary>期間內沒有賣出的上架品項（v30），方便判斷是否下架。</summary>
    public bool IsUnsold => Quantity == 0;
}

/// <summary>品項排行的一個分類段落（v30），依店長設定的分類順序排列，附小計。</summary>
public sealed record CategorySales(string CategoryName, IReadOnlyList<MenuItemSales> Items)
{
    public int Quantity => Items.Sum(i => i.Quantity);
    public decimal Amount => Items.Sum(i => i.Amount);
}

public sealed record AddOnSales(string AddOnName, int Quantity, decimal Amount);

/// <summary>外送平台合計（v18），來自每個營業日最後一次日結手動填寫的數字。</summary>
public sealed record DeliveryRevenue(string Platform, int OrderCount, decimal Sales, decimal Payout);

/// <summary>外送品項份數合計（v35），來自每個營業日最後一次日結；外送沒有單價資料，只有份數。</summary>
public sealed record DeliveryItemSales(string MenuItemName, int UberEatsQuantity, int FoodpandaQuantity)
{
    public int TotalQuantity => UberEatsQuantity + FoodpandaQuantity;
}

public sealed class ReportViewModel
{
    public required DateTime StartDate { get; init; }
    public required DateTime EndDate { get; init; }
    /// <summary>店內（內用＋外帶）實收合計（原價 − 折扣），不含外送。</summary>
    public required decimal TotalRevenue { get; init; }
    /// <summary>本期折扣總額（v8）；品項＋加料排行 − 折扣總額 = 店內營收。</summary>
    public decimal TotalDiscount { get; init; }
    public required decimal TotalExpense { get; init; }
    public List<DeliveryRevenue> DeliveryBreakdown { get; init; } = [];
    public List<DeliveryItemSales> DeliveryItemSales { get; init; } = [];
    /// <summary>區間內（不含未來）尚未日結的營業日數；這些天的外送數字還沒填，不在報表內。</summary>
    public int UnclosedDayCount { get; init; }
    public decimal DeliverySales => DeliveryBreakdown.Sum(d => d.Sales);
    public decimal DeliveryPayout => DeliveryBreakdown.Sum(d => d.Payout);
    /// <summary>總營業額 = 店內營收 ＋ 外送營業額（v18）。</summary>
    public decimal TotalSales => TotalRevenue + DeliverySales;
    /// <summary>淨利以外送實收（扣平台抽成後實際入帳）計算（v18）。</summary>
    public decimal NetProfit => TotalRevenue + DeliveryPayout - TotalExpense;
    public required List<ChannelRevenue> ChannelBreakdown { get; init; }
    /// <summary>品項本身的銷售（原價，不含加料），加料另列於 <see cref="AddOnRanking"/>；兩者相加減去折扣總額即為總營收。</summary>
    public required List<MenuItemSales> ItemRanking { get; init; }
    public required List<AddOnSales> AddOnRanking { get; init; }

    /// <summary>品項排行依分類分段（v30），含期間內未售出的上架品項；畫面以此呈現，對帳仍用 <see cref="ItemRanking"/>。</summary>
    public List<CategorySales> ItemRankingByCategory { get; init; } = [];
    public ItemSort ItemSort { get; init; } = ItemSort.AmountDesc;
    /// <summary>品項銷售總額（原價、不含加料），營收占比的分母。</summary>
    public decimal ItemSalesTotal => ItemRanking.Sum(i => i.Amount);

    /// <summary>占品項銷售總額的比例（0～1）；期間沒有銷售時為 0，不除以 0。</summary>
    public decimal ShareOf(decimal amount) => ItemSalesTotal == 0 ? 0 : amount / ItemSalesTotal;

    public ItemSort AddOnSort { get; init; } = ItemSort.AmountDesc;
    /// <summary>加料銷售總額，加料占比的分母（與品項分開計算）。</summary>
    public decimal AddOnSalesTotal => AddOnRanking.Sum(a => a.Amount);
    public decimal AddOnShareOf(decimal amount) => AddOnSalesTotal == 0 ? 0 : amount / AddOnSalesTotal;

    /// <summary>占比文字：未滿 1% 顯示一位小數（0.2%），避免小量銷售四捨五入後看起來像 0%。</summary>
    public static string ShareText(decimal ratio)
    {
        var percent = ratio * 100;
        // 以四捨五入後的一位小數判斷：0.96% 會顯示成 1.0%，此時改用整數「1%」與其他占比一致
        return percent > 0 && Math.Round(percent, 1) < 1
            ? percent.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%"
            : percent.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%";
    }
}
