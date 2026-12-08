using ManTingEats.Controllers;
using ManTingEats.Models;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.AspNetCore.Mvc;
using Xunit;
using static ManTingEats.Tests.OrderControllerTestHost;

namespace ManTingEats.Tests;

public sealed class ReportControllerTests : IDisposable
{
    // 沿用 OrderController 的測試環境，取其中已建立的菜單、加料與員工資料
    private readonly OrderControllerTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private static OrderItem WithEggs(int eggs, int servings = 1) => new()
    {
        MenuItemId = CustomItemId,
        UnitPrice = 120m,
        Quantity = servings,
        AddOns = { new OrderItemAddOn { AddOnId = EggAddOnId, AddOnName = "加蛋", UnitPrice = 10m, Quantity = eggs } }
    };

    private void CompleteAll()
    {
        using var db = _host.CreateDbContext();
        foreach (var order in db.Orders)
        {
            order.Status = OrderStatus.Completed;
            order.CompletedAt = DateTime.UtcNow;
        }
        db.SaveChanges();
    }

    private async Task<ReportViewModel> LoadReport()
    {
        var result = await new ReportController(_host.CreateDbContext()).Index(null, null);
        return Assert.IsType<ReportViewModel>(Assert.IsType<ViewResult>(result).Model);
    }

    [Fact]
    public async Task Index_SplitsItemAndAddOnRankings_AndTheySumToRevenue()
    {
        _host.SeedOrder(OrderStatus.Open, WithEggs(2), Item(quantity: 3));
        _host.SeedOrder(OrderStatus.Open, WithEggs(1));
        CompleteAll();

        var report = await LoadReport();

        // 品項金額只算品項本身：冷麵 2 碗 × $120，不含加蛋
        var noodle = Assert.Single(report.ItemRanking, i => i.MenuItemName == "爆辣冷麵");
        Assert.Equal(2, noodle.Quantity);
        Assert.Equal(240m, noodle.Amount);

        var egg = Assert.Single(report.AddOnRanking);
        Assert.Equal("加蛋", egg.AddOnName);
        Assert.Equal(3, egg.Quantity);
        Assert.Equal(30m, egg.Amount);

        Assert.Equal(report.TotalRevenue, report.ItemRanking.Sum(i => i.Amount) + report.AddOnRanking.Sum(a => a.Amount));
    }

    [Fact]
    public async Task Index_MultipleServings_AddOnQuantityTimesServings()
    {
        // v10：冷麵 3 份、每份加蛋 2 顆 → 加蛋共 6 顆
        _host.SeedOrder(OrderStatus.Open, WithEggs(2, servings: 3));
        CompleteAll();

        var report = await LoadReport();

        var noodle = Assert.Single(report.ItemRanking);
        Assert.Equal(3, noodle.Quantity);
        Assert.Equal(360m, noodle.Amount);

        var egg = Assert.Single(report.AddOnRanking);
        Assert.Equal(6, egg.Quantity);
        Assert.Equal(60m, egg.Amount);

        Assert.Equal(420m, report.TotalRevenue);
        Assert.Equal(report.TotalRevenue, report.ItemRanking.Sum(i => i.Amount) + report.AddOnRanking.Sum(a => a.Amount));
    }

    private void SeedClosing(DateTime businessDate, decimal uberSales, decimal uberPayout, decimal pandaSales = 0m, decimal pandaPayout = 0m)
    {
        using var db = _host.CreateDbContext();
        db.DailyClosings.Add(new DailyClosing
        {
            BusinessDate = businessDate,
            ClosedByEmployeeId = EmployeeId,
            UberEatsOrderCount = 1, UberEatsSales = uberSales, UberEatsPayout = uberPayout,
            FoodpandaOrderCount = 1, FoodpandaSales = pandaSales, FoodpandaPayout = pandaPayout
        });
        db.SaveChanges();
    }

    [Fact]
    public async Task Index_IncludesDeliveryFromLatestClosing_AndNetProfitUsesPayout()
    {
        _host.SeedOrder(OrderStatus.Open, Item(quantity: 3));   // 店內 $300
        CompleteAll();
        var today = ManTingEats.Services.TaipeiTime.BusinessToday;
        SeedClosing(today, uberSales: 999m, uberPayout: 999m);                        // 重結前的舊數字：不採用
        SeedClosing(today, uberSales: 1000m, uberPayout: 700m, pandaSales: 400m, pandaPayout: 300m);

        var report = await LoadReport();

        var uber = Assert.Single(report.DeliveryBreakdown, d => d.Platform == "Uber Eats");
        Assert.Equal((1, 1000m, 700m), (uber.OrderCount, uber.Sales, uber.Payout));
        Assert.Equal(300m, report.TotalRevenue);                 // 店內營收不含外送，品項排行對帳關係不變
        Assert.Equal(1700m, report.TotalSales);                  // 300 + 1000 + 400
        Assert.Equal(1300m, report.NetProfit);                   // 300 + 700 + 300 − 0 支出
        Assert.Equal(0, report.UnclosedDayCount);
    }

    [Fact]
    public async Task Index_MergesDeliveryQuantitiesIntoItemRanking_FromLatestClosingPerDay()
    {
        var today = ManTingEats.Services.TaipeiTime.BusinessToday;
        using (var db = _host.CreateDbContext())
        {
            DailyClosing Closing(DateTime date, params DailyClosingDeliveryItem[] items) => new()
            {
                BusinessDate = date, ClosedByEmployeeId = EmployeeId, DeliveryItems = items.ToList()
            };
            DailyClosingDeliveryItem Row(int menuItemId, int uber, int panda) => new() { MenuItemId = menuItemId, UberEatsQuantity = uber, FoodpandaQuantity = panda };

            db.DailyClosings.Add(Closing(today, Row(SimpleItemId, 99, 99)));                           // 重結前的舊數字：不採用
            db.DailyClosings.Add(Closing(today, Row(SimpleItemId, 2, 1), Row(CustomItemId, 0, 4)));
            db.DailyClosings.Add(Closing(today.AddDays(-1), Row(SimpleItemId, 3, 0)));
            db.DailyClosings.Add(Closing(today.AddDays(-40), Row(SimpleItemId, 50, 50)));             // 區間外
            db.SaveChanges();
        }

        var result = await new ReportController(_host.CreateDbContext()).Index(today.AddDays(-1), today);

        var report = Assert.IsType<ReportViewModel>(Assert.IsType<ViewResult>(result).Model);
        // v39：外送份數併入分類排行的「外送」欄。酸梅湯 2+1+3 = 6、冷麵 4；只有外送賣出不算「未售出」
        var items = Assert.Single(report.ItemRankingByCategory).Items;
        var drink = Assert.Single(items, i => i.MenuItemName == "酸梅湯");
        Assert.Equal((0, 6, 6, 0m), (drink.Quantity, drink.DeliveryQuantity, drink.TotalQuantity, drink.Amount));
        Assert.False(drink.IsUnsold);
        Assert.Equal(4, Assert.Single(items, i => i.MenuItemName == "爆辣冷麵").DeliveryQuantity);
        Assert.Equal(10, report.ItemRankingByCategory[0].DeliveryQuantity);
        Assert.Empty(report.ItemRanking);   // 對帳用的平面排行只算店內金額
    }

    [Fact]
    public async Task Index_CountsUnclosedPastDays_ExcludingFuture()
    {
        var today = ManTingEats.Services.TaipeiTime.BusinessToday;
        SeedClosing(today.AddDays(-2), uberSales: 100m, uberPayout: 80m);

        var result = await new ReportController(_host.CreateDbContext()).Index(today.AddDays(-2), today.AddDays(3));
        var report = Assert.IsType<ReportViewModel>(Assert.IsType<ViewResult>(result).Model);

        Assert.Equal(2, report.UnclosedDayCount);   // 昨天、今天未日結；明天之後不算
        Assert.Equal(100m, report.DeliverySales);
    }

    // ── 品項排行依分類分段、排序切換、未售出、占比（v30） ──────────────────

    private const int DrinkCategoryId = 2;

    /// <summary>新增「喝」分類排在「吃」前面，並把酸梅湯移過去。</summary>
    private void SeedDrinkCategory()
    {
        using var db = _host.CreateDbContext();
        db.MenuCategories.Add(new MenuCategory { Id = DrinkCategoryId, Name = "喝", SortOrder = -1 });
        db.MenuItems.Single(m => m.Id == SimpleItemId).CategoryId = DrinkCategoryId;
        db.SaveChanges();
    }

    private async Task<ReportViewModel> LoadReport(ItemSort sort)
    {
        var result = await new ReportController(_host.CreateDbContext()).Index(null, null, sort);
        return Assert.IsType<ReportViewModel>(Assert.IsType<ViewResult>(result).Model);
    }

    [Fact]
    public async Task Index_GroupsItemRankingByCategoryInMenuOrder_WithSubtotals()
    {
        SeedDrinkCategory();
        _host.SeedOrder(OrderStatus.Open, Item(quantity: 3), WithEggs(0, servings: 2));
        CompleteAll();

        var report = await LoadReport();

        Assert.Equal(new[] { "喝", "吃" }, report.ItemRankingByCategory.Select(c => c.CategoryName));
        var drink = report.ItemRankingByCategory[0];
        Assert.Equal((3, 300m), (drink.Quantity, drink.Amount));
        var food = report.ItemRankingByCategory[1];
        Assert.Equal((2, 240m), (food.Quantity, food.Amount));
        Assert.Equal("爆辣冷麵", food.Items[0].MenuItemName);
    }

    [Fact]
    public async Task Index_ListsUnsoldActiveItems_ButNotInactiveOnes()
    {
        _host.SeedOrder(OrderStatus.Open, WithEggs(0));
        CompleteAll();

        var report = await LoadReport();

        var items = Assert.Single(report.ItemRankingByCategory).Items;
        var unsold = Assert.Single(items, i => i.MenuItemName == "酸梅湯");
        Assert.True(unsold.IsUnsold);
        Assert.Equal((0, 0m), (unsold.Quantity, unsold.Amount));
        Assert.DoesNotContain(items, i => i.MenuItemName == "停賣品");   // 已下架又沒賣出：不列
        Assert.DoesNotContain(report.ItemRanking, i => i.IsUnsold);      // 對帳用的平面排行不含未售出
    }

    [Theory]
    [InlineData(ItemSort.AmountDesc, "爆辣冷麵")]    // $240 > $200
    [InlineData(ItemSort.AmountAsc, "酸梅湯")]
    [InlineData(ItemSort.QuantityDesc, "酸梅湯")]   // 4 份 > 2 份
    [InlineData(ItemSort.QuantityAsc, "爆辣冷麵")]
    public async Task Index_SortsItemsWithinCategory(ItemSort sort, string expectedFirst)
    {
        _host.SeedOrder(OrderStatus.Open, Item(quantity: 4, unitPrice: 50m), WithEggs(0, servings: 2));
        CompleteAll();

        var report = await LoadReport(sort);

        Assert.Equal(sort, report.ItemSort);
        Assert.Equal(expectedFirst, Assert.Single(report.ItemRankingByCategory).Items[0].MenuItemName);
    }

    [Fact]
    public async Task Index_QuantitySortUsesStorePlusDelivery_AndListsInactiveItemSoldOnlyByDelivery()
    {
        // 店內：冷麵 2 份；外送：酸梅湯 1 份、停賣品 3 份 → 份數高→低：停賣品 3、冷麵 2、酸梅湯 1
        _host.SeedOrder(OrderStatus.Open, WithEggs(0, servings: 2));
        CompleteAll();
        var inactiveId = _host.CreateDbContext().MenuItems.Single(m => m.Name == "停賣品").Id;
        using (var db = _host.CreateDbContext())
        {
            db.DailyClosings.Add(new DailyClosing
            {
                BusinessDate = ManTingEats.Services.TaipeiTime.BusinessToday, ClosedByEmployeeId = EmployeeId,
                DeliveryItems =
                {
                    new DailyClosingDeliveryItem { MenuItemId = SimpleItemId, UberEatsQuantity = 1 },
                    new DailyClosingDeliveryItem { MenuItemId = inactiveId, FoodpandaQuantity = 3 }
                }
            });
            db.SaveChanges();
        }

        var report = await LoadReport(ItemSort.QuantityDesc);

        Assert.Equal(new[] { "停賣品", "爆辣冷麵", "酸梅湯" }, Assert.Single(report.ItemRankingByCategory).Items.Select(i => i.MenuItemName));
    }

    [Fact]
    public async Task Index_ItemShareIsPortionOfItemSales()
    {
        SeedDrinkCategory();
        _host.SeedOrder(OrderStatus.Open, Item(quantity: 4, unitPrice: 50m), WithEggs(0, servings: 2));   // $200 + $240
        CompleteAll();

        var report = await LoadReport();

        Assert.Equal(440m, report.ItemSalesTotal);
        Assert.Equal(240m / 440m, report.ShareOf(240m));
        Assert.Equal(0m, (await LoadReportForEmptyRange()).ShareOf(0m));   // 沒有銷售時不除以 0
    }

    [Theory]
    [InlineData(0.56, "56%")]
    [InlineData(0.0019, "0.2%")]    // 未滿 1% 顯示一位小數，避免小量銷售看起來像 0%
    [InlineData(0.0096, "1%")]      // 四捨五入到一位小數已達 1% 時，與其他整數占比一致，不顯示 1.0%
    [InlineData(0.0004, "<0.1%")]   // 有賣出但一位小數會捨成 0.0% 時（2026-12-07）
    [InlineData(0.0, "0%")]
    [InlineData(0.995, "100%")]
    public void ShareText_UsesOneDecimalBelowOnePercent(double ratio, string expected)
    {
        Assert.Equal(expected, ReportViewModel.ShareText((decimal)ratio));
    }

    [Theory]
    [InlineData(ItemSort.AmountDesc, "加蛋")]     // 加蛋 2 份 $20 > 加麵 1 份 $15
    [InlineData(ItemSort.QuantityAsc, "加麵")]
    public async Task Index_SortsAddOnRankingIndependently(ItemSort addOnSort, string expectedFirst)
    {
        var noodles = new OrderItem
        {
            MenuItemId = CustomItemId, UnitPrice = 120m, Quantity = 1,
            AddOns =
            {
                new OrderItemAddOn { AddOnId = EggAddOnId, AddOnName = "加蛋", UnitPrice = 10m, Quantity = 2 },
                new OrderItemAddOn { AddOnId = EggAddOnId, AddOnName = "加麵", UnitPrice = 15m, Quantity = 1 }
            }
        };
        _host.SeedOrder(OrderStatus.Open, noodles);
        CompleteAll();

        var result = await new ReportController(_host.CreateDbContext()).Index(null, null, ItemSort.AmountDesc, addOnSort);
        var report = Assert.IsType<ReportViewModel>(Assert.IsType<ViewResult>(result).Model);

        Assert.Equal(addOnSort, report.AddOnSort);
        Assert.Equal(expectedFirst, report.AddOnRanking[0].AddOnName);
        Assert.Equal(35m, report.AddOnSalesTotal);
        Assert.Equal(20m / 35m, report.AddOnShareOf(20m));
    }

    private async Task<ReportViewModel> LoadReportForEmptyRange()
    {
        var past = ManTingEats.Services.TaipeiTime.BusinessToday.AddYears(-1);
        var result = await new ReportController(_host.CreateDbContext()).Index(past, past);
        return Assert.IsType<ReportViewModel>(Assert.IsType<ViewResult>(result).Model);
    }

    [Fact]
    public async Task Index_ExcludesAddOnsOfUncompletedOrders()
    {
        _host.SeedOrder(OrderStatus.Open, WithEggs(1));
        _host.SeedOrder(OrderStatus.Voided, WithEggs(1));

        var report = await LoadReport();

        Assert.Empty(report.AddOnRanking);
    }

    // ── 員工餐份數（v41） ─────────────────────────────

    private void SeedStaffMeal(int menuItemId, int quantity, decimal? cost = null, DateTime? businessDate = null)
    {
        using var db = _host.CreateDbContext();
        db.StaffMeals.Add(new StaffMeal
        {
            BusinessDate = businessDate ?? TaipeiTime.BusinessToday,
            CreatedByEmployeeId = EmployeeId,
            Cost = cost,
            Items = [new StaffMealItem { MenuItemId = menuItemId, MenuItemName = "x", Quantity = quantity }]
        });
        db.SaveChanges();
    }

    [Fact]
    public async Task Report_StaffMealQuantity_InTotal_NotInAmount()
    {
        _host.SeedOrder(OrderStatus.Open, WithEggs(0));
        CompleteAll();
        SeedStaffMeal(CustomItemId, 2);

        var report = await LoadReport();

        // 員工餐只增加份數（叫貨看總消耗），金額與占比仍只算店內，品項＋加料－折扣＝營收的對帳不變
        var item = report.ItemRankingByCategory.SelectMany(c => c.Items).Single(i => i.MenuItemName == "爆辣冷麵");
        Assert.Equal((1, 2, 3, 120m), (item.Quantity, item.StaffMealQuantity, item.TotalQuantity, item.Amount));
        Assert.Equal(2, report.ItemRankingByCategory.Single().StaffMealQuantity);
        Assert.Equal(120m, report.ItemSalesTotal);
    }

    [Fact]
    public async Task Report_ItemWithOnlyStaffMeal_IsStillUnsold()
    {
        SeedStaffMeal(SimpleItemId, 1);

        var report = await LoadReport();

        var item = report.ItemRankingByCategory.SelectMany(c => c.Items).Single(i => i.MenuItemName == "酸梅湯");
        Assert.Equal(1, item.StaffMealQuantity);
        Assert.True(item.IsUnsold);   // 員工吃了不算賣出
    }

    [Fact]
    public async Task Report_InactiveItemWithStaffMeal_IsListed()
    {
        SeedStaffMeal(InactiveItemId, 1);

        var report = await LoadReport();

        Assert.Contains(report.ItemRankingByCategory.SelectMany(c => c.Items), i => i.MenuItemName == "停賣品" && i.StaffMealQuantity == 1);
    }

    [Fact]
    public async Task Report_StaffMealCost_RecordedOnly_NotInExpenseOrNetProfit()
    {
        // v42：食材採購已記過支出，員工餐成本只記錄供參考，再算進支出與淨利會重複扣
        using (var db = _host.CreateDbContext())
        {
            db.Expenses.Add(new Expense { Date = TaipeiTime.BusinessToday, Category = ExpenseCategory.Ingredients, Amount = 500m });
            db.SaveChanges();
        }
        SeedStaffMeal(SimpleItemId, 1);                                                                   // 今天、待填
        SeedStaffMeal(SimpleItemId, 1, cost: 150m);                                                       // 今天、已填
        SeedStaffMeal(SimpleItemId, 1, cost: 90m);                                                        // 今天、已填
        SeedStaffMeal(SimpleItemId, 1, cost: 70m, businessDate: TaipeiTime.BusinessToday.AddDays(-3));   // 不在期間

        var report = await LoadReport();

        Assert.Equal(240m, report.StaffMealCostTotal);
        Assert.Equal(1, report.PendingStaffMealCount);
        Assert.Equal(TaipeiTime.BusinessToday, report.FirstPendingStaffMealDate);
        Assert.Equal(500m, report.TotalExpense);
        Assert.Equal(-500m, report.NetProfit);
    }

    [Fact]
    public async Task Report_ImpactUsesLatestClosingTotalSalesInRange()
    {
        var today = ManTingEats.Services.TaipeiTime.BusinessToday;
        using (var db = _host.CreateDbContext())
        {
            DailyClosing Closing(DateTime date, decimal revenue, decimal uber) => new()
            {
                BusinessDate = date, ClosedByEmployeeId = EmployeeId, Revenue = revenue, UberEatsSales = uber
            };
            db.DailyClosings.Add(Closing(today, 9999m, 0m));              // 重結前的舊數字：不採用
            db.DailyClosings.Add(Closing(today, 1000m, 200m));            // 取這筆：含外送 1200
            db.DailyClosings.Add(Closing(today.AddDays(-1), 600m, 0m));
            db.DailyClosings.Add(Closing(today.AddDays(-40), 5000m, 0m)); // 區間外
            db.DayInfos.Add(new DayInfo { BusinessDate = today, Weather = Weather.Sunny });
            db.DayInfos.Add(new DayInfo { BusinessDate = today.AddDays(-1), Weather = Weather.Sunny });
            db.SaveChanges();
        }

        var result = await new ReportController(_host.CreateDbContext()).Index(today.AddDays(-1), today);
        var report = Assert.IsType<ReportViewModel>(Assert.IsType<ViewResult>(result).Model);

        Assert.Equal(900m, report.ImpactOverallAverage);   // (1200 + 600) / 2
        var sunny = Assert.Single(report.ImpactRows, r => r.Condition == DayLabels.Text(Weather.Sunny));
        Assert.Equal((2, 900m), (sunny.Days, sunny.Average));
    }
}
