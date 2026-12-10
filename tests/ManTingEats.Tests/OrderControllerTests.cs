using ManTingEats.Controllers;
using ManTingEats.Models;
using ManTingEats.Models.Commands;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.AspNetCore.Mvc;
using Xunit;
using static ManTingEats.Tests.OrderControllerTestHost;

namespace ManTingEats.Tests;

public sealed class OrderControllerTests : IDisposable
{
    private readonly OrderControllerTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private static AddOrderItemCommand AddCommand(int menuItemId, int quantity = 1, int? spice = null, params (int Id, int Qty)[] addOns) =>
        new(menuItemId, quantity, null, spice,
            addOns.Length == 0 ? null : addOns.Select(a => new AddOnSelectionCommand(a.Id, a.Qty)).ToList());

    private static AddOrderItemsCommand Batch(params AddOrderItemCommand[] items) => new(items.ToList());

    // ── 建立訂單 ────────────────────────────────────────────────

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task Create_DineInWithoutTable_CreatesOrderWithNullTable(string? tableNumber)
    {
        // 桌號改為選填（v19）：一鍵開單不帶桌號，空白也存成 null
        var result = await _host.CreateController().Create(new CreateOrderCommand(OrderChannel.DineIn, tableNumber));

        Assert.IsType<RedirectToActionResult>(result);
        using var db = _host.CreateDbContext();
        var order = Assert.Single(db.Orders);
        Assert.Equal(OrderChannel.DineIn, order.Channel);
        Assert.Null(order.TableNumber);
    }

    [Fact]
    public async Task Create_DineInWithoutTable_NoDuplicateTableWarning()
    {
        // 沒填桌號就沒有「同桌」可比對，連續一鍵開內用單不應被擋下確認
        await _host.CreateController().Create(new CreateOrderCommand(OrderChannel.DineIn, null));

        var result = await _host.CreateController().Create(new CreateOrderCommand(OrderChannel.DineIn, null));

        Assert.IsType<RedirectToActionResult>(result);
        using var db = _host.CreateDbContext();
        Assert.Equal(2, db.Orders.Count());
    }

    [Fact]
    public async Task Create_SameDay_DailyNumberIncrements()
    {
        await _host.CreateController().Create(new CreateOrderCommand(OrderChannel.Takeout, null));
        await _host.CreateController().Create(new CreateOrderCommand(OrderChannel.Takeout, null));

        using var db = _host.CreateDbContext();
        Assert.Equal([1, 2], db.Orders.OrderBy(o => o.Id).Select(o => o.DailyNumber).ToList());
    }

    [Fact]
    public async Task Create_DuplicateOpenTable_AsksForConfirmationFirst()
    {
        await _host.CreateController().Create(new CreateOrderCommand(OrderChannel.DineIn, "A1"));

        // 桌號前後空白會被去除，仍視為同一桌
        var controller = _host.CreateController();
        var result = await controller.Create(new CreateOrderCommand(OrderChannel.DineIn, "A1 "));
        Assert.IsType<ViewResult>(result);
        Assert.NotNull(controller.ViewBag.DuplicateTableOrder);

        await _host.CreateController().Create(new CreateOrderCommand(OrderChannel.DineIn, "A1"), confirmDuplicateTable: true);
        using var db = _host.CreateDbContext();
        Assert.Equal(2, db.Orders.Count(o => o.TableNumber == "A1"));
    }

    // ── 切換內用／外帶（v43） ──────────────────────────────────

    [Fact]
    public async Task ChangeChannel_OpenOrder_SwitchesChannelAndKeepsItems()
    {
        // 已出單、待出單的品項都保留，不補印：只改通路
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(isPrinted: true), Item());

        var result = await _host.CreateController().ChangeChannel(orderId, OrderChannel.DineIn);

        Assert.IsType<NoContentResult>(result);
        var order = _host.LoadOrder(orderId);
        Assert.Equal(OrderChannel.DineIn, order.Channel);
        Assert.Equal(2, order.Items.Count);
        Assert.Equal(1, order.Items.Count(i => i.IsPrinted));
    }

    [Fact]
    public async Task ChangeChannel_ToTakeout_ClearsTableNumber()
    {
        // 外帶不記桌號，與開單時的規則一致
        await _host.CreateController().Create(new CreateOrderCommand(OrderChannel.DineIn, "A1"));
        int orderId;
        using (var db = _host.CreateDbContext())
        {
            orderId = db.Orders.Single().Id;
        }

        var result = await _host.CreateController().ChangeChannel(orderId, OrderChannel.Takeout);

        Assert.IsType<NoContentResult>(result);
        var order = _host.LoadOrder(orderId);
        Assert.Equal(OrderChannel.Takeout, order.Channel);
        Assert.Null(order.TableNumber);
    }

    [Fact]
    public async Task ChangeChannel_SameChannel_IsNoOp()
    {
        // 送出的是目標通路：兩台裝置同時按「改內用」結果一致，不會互相抵銷
        var orderId = _host.SeedOrder(OrderStatus.Open, Item());

        var result = await _host.CreateController().ChangeChannel(orderId, OrderChannel.Takeout);

        Assert.IsType<NoContentResult>(result);
        Assert.Equal(OrderChannel.Takeout, _host.LoadOrder(orderId).Channel);
    }

    [Theory]
    [InlineData(OrderStatus.Completed)]
    [InlineData(OrderStatus.Voided)]
    public async Task ChangeChannel_NotOpen_ReturnsConflictAndKeepsChannel(OrderStatus status)
    {
        // 只限未結帳（2026-12-06 使用者決定）：結帳後營收已依通路入帳
        var orderId = _host.SeedOrder(status, Item(isPrinted: true));

        var result = await _host.CreateController().ChangeChannel(orderId, OrderChannel.DineIn);

        Assert.IsType<ConflictObjectResult>(result);
        Assert.Equal(OrderChannel.Takeout, _host.LoadOrder(orderId).Channel);
    }

    [Fact]
    public async Task ChangeChannel_InvalidChannelOrMissingOrder_Rejected()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item());

        Assert.IsType<BadRequestObjectResult>(await _host.CreateController().ChangeChannel(orderId, (OrderChannel)99));
        Assert.IsType<NotFoundResult>(await _host.CreateController().ChangeChannel(999, OrderChannel.DineIn));
    }

    // ── 訂單列表與查詢（v11） ──────────────────────────────────

    private static DateTime TodayStartUtc => TaipeiTime.BusinessDayStartUtc(TaipeiTime.BusinessToday);

    /// <summary>建立指定時間與單號的訂單；SeedOrder 一律用現在時間，測試營業日邊界需自行指定。</summary>
    private int SeedOrderAt(DateTime createdAtUtc, int dailyNumber, OrderStatus status = OrderStatus.Completed) =>
        _host.SeedOrder(createdAtUtc, dailyNumber, status);

    private async Task<OrderIndexViewModel> IndexAsync() =>
        Assert.IsType<OrderIndexViewModel>(Assert.IsType<ViewResult>(
            await _host.CreateController().Index(null, null, null)).Model);

    private async Task<OrderSearchViewModel> SearchAsync(DateTime? start = null, DateTime? end = null, OrderStatus? status = null, int page = 1) =>
        Assert.IsType<OrderSearchViewModel>(Assert.IsType<ViewResult>(
            await _host.CreateController().Search(start, end, status, page)).Model);

    [Fact]
    public async Task Search_Default_ShowsLatestTenOfTodayNewestFirst()
    {
        // 今天 12 張（有未結帳也有已完成，不影響排序），前一營業日 3 張已完成
        for (var n = 1; n <= 12; n++)
        {
            SeedOrderAt(TodayStartUtc.AddMinutes(n), n, n % 3 == 0 ? OrderStatus.Open : OrderStatus.Completed);
        }
        for (var n = 1; n <= 3; n++)
        {
            SeedOrderAt(TodayStartUtc.AddHours(-5).AddMinutes(n), n);
        }

        var model = await SearchAsync();

        Assert.False(model.IsSearch);
        Assert.Equal(Enumerable.Range(3, 10).Reverse(), model.Results.Items.Select(o => o.DailyNumber));
        Assert.Equal(1, model.Results.TotalPages);
    }

    [Fact]
    public async Task Index_Default_CountsAllOpenOrders()
    {
        SeedOrderAt(TodayStartUtc.AddMinutes(-1), 8, OrderStatus.Open);
        SeedOrderAt(TodayStartUtc.AddDays(-2), 3, OrderStatus.Open);
        SeedOrderAt(TodayStartUtc.AddMinutes(-2), 7, OrderStatus.Completed);
        SeedOrderAt(TodayStartUtc.AddMinutes(1), 1, OrderStatus.Open);

        var model = await IndexAsync();

        Assert.Equal(3, model.OpenCount);   // 今天 1 張＋以前營業日 2 張，已完成的不算
    }

    [Fact]
    public async Task Index_OpenOrders_IncludesAllOpenAcrossDaysBeyondTen_OldestFirst()
    {
        // 未結帳區塊（v19）：前一營業日 1 張＋今天 12 張未結帳，超過最新 10 筆也要全部列出，先開的在前
        SeedOrderAt(TodayStartUtc.AddHours(-3), 5, OrderStatus.Open);
        for (var n = 1; n <= 12; n++)
        {
            SeedOrderAt(TodayStartUtc.AddMinutes(n), n, OrderStatus.Open);
        }
        SeedOrderAt(TodayStartUtc.AddMinutes(20), 13, OrderStatus.Completed);
        SeedOrderAt(TodayStartUtc.AddMinutes(21), 14, OrderStatus.Voided);

        var model = await IndexAsync();

        Assert.Equal(13, model.OpenCount);
        Assert.Equal(new[] { 5 }.Concat(Enumerable.Range(1, 12)), model.OpenOrders.Select(o => o.DailyNumber));
        Assert.All(model.OpenOrders, o => Assert.Equal(OrderStatus.Open, o.Status));
    }

    [Fact]
    public async Task Find_PrefersTodayThenOldOpenOrder()
    {
        // 單號每天重來（v35）；2026-12-07 改為今天優先：今天已結帳的 #3 優先於前一營業日未結帳的 #3；
        // 今天沒有 #6 時才找前幾天遺留的未結帳 #6（v43.3 起同營業日單號唯一，不再有「今天兩張同號」的情況）
        SeedOrderAt(TodayStartUtc.AddHours(-3), 3, OrderStatus.Open);
        var today3 = SeedOrderAt(TodayStartUtc.AddMinutes(5), 3, OrderStatus.Completed);
        var today4 = SeedOrderAt(TodayStartUtc.AddMinutes(6), 4, OrderStatus.Completed);
        SeedOrderAt(TodayStartUtc.AddDays(-2), 5, OrderStatus.Completed);   // 以前已結帳的不找
        var oldOpen6 = SeedOrderAt(TodayStartUtc.AddHours(-2), 6, OrderStatus.Open);

        Assert.Equal(today3, Assert.IsType<RedirectToActionResult>(await _host.CreateController().Find(3)).RouteValues!["id"]);
        Assert.Equal(today4, Assert.IsType<RedirectToActionResult>(await _host.CreateController().Find(4)).RouteValues!["id"]);
        Assert.Equal(oldOpen6, Assert.IsType<RedirectToActionResult>(await _host.CreateController().Find(6)).RouteValues!["id"]);
        var notFound = Assert.IsType<RedirectToActionResult>(await _host.CreateController().Find(5));
        Assert.Equal(nameof(ManTingEats.Controllers.OrderController.Index), notFound.ActionName);
    }

    [Fact]
    public async Task Find_OldOpenOrder_ShowsDateWarning()
    {
        // 今天沒有該單號、導向前幾天遺留的未結帳單時提示日期（v43.3）；找到今天的單則不提示
        SeedOrderAt(TodayStartUtc.AddHours(-2), 6, OrderStatus.Open);
        SeedOrderAt(TodayStartUtc.AddMinutes(5), 3, OrderStatus.Open);

        var oldController = _host.CreateController();
        Assert.IsType<RedirectToActionResult>(await oldController.Find(6));
        var businessDate = TaipeiTime.BusinessToday.AddDays(-1);
        Assert.Equal($"這是 {businessDate:MM/dd} 的單，今天沒有 #6。", oldController.TempData["Warning"]);

        var todayController = _host.CreateController();
        Assert.IsType<RedirectToActionResult>(await todayController.Find(3));
        Assert.Null(todayController.TempData["Warning"]);
    }

    [Fact]
    public void StartCheckout_RedirectsToDetailsWithAutoCheckout()
    {
        var controller = _host.CreateController();

        var redirect = Assert.IsType<RedirectToActionResult>(controller.StartCheckout(7));

        Assert.Equal((nameof(ManTingEats.Controllers.OrderController.Details), (object?)7), (redirect.ActionName, redirect.RouteValues!["id"]));
        Assert.Equal(true, controller.TempData["AutoCheckout"]);
    }

    [Fact]
    public async Task Index_WithQuery_RedirectsToSearch()
    {
        // 舊的查詢網址（v34 以前查詢送到訂單頁）轉到訂單查詢頁（v35），條件保留
        var result = await _host.CreateController().Index(null, null, OrderStatus.Completed, page: 2);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(ManTingEats.Controllers.OrderController.Search), redirect.ActionName);
        Assert.Equal(OrderStatus.Completed, redirect.RouteValues!["status"]);
        Assert.Equal(2, redirect.RouteValues["page"]);
    }

    [Fact]
    public async Task Index_OpenOrders_PendingPrintCountIncluded()
    {
        // 未結帳區塊不在最新 10 筆內時，「待出單 N 項」標示仍要算到
        var oldOpenId = SeedOrderAt(TodayStartUtc.AddDays(-1), 9, OrderStatus.Open);
        await _host.CreateController().AddItems(oldOpenId, Batch(AddCommand(SimpleItemId, quantity: 2)));

        var model = await IndexAsync();

        Assert.Equal(2, model.PendingPrintCounts[oldOpenId]);   // 份數（v24）
    }

    [Fact]
    public async Task Search_ByBusinessDateRange_IncludesBothEndsUntil0600()
    {
        var today = TaipeiTime.BusinessToday;
        SeedOrderAt(TaipeiTime.BusinessDayStartUtc(today.AddDays(-4)).AddHours(23), 1);   // 區間前一天的深夜：不含
        SeedOrderAt(TaipeiTime.BusinessDayStartUtc(today.AddDays(-3)), 2);                // 起日 06:00 整：含
        SeedOrderAt(TaipeiTime.BusinessDayStartUtc(today.AddDays(-2)).AddHours(20), 3);   // 訖日隔天 02:00 仍屬訖日：含
        SeedOrderAt(TaipeiTime.BusinessDayStartUtc(today.AddDays(-1)), 4);                // 訖日隔天 06:00 整：不含

        var model = await SearchAsync(start: today.AddDays(-3), end: today.AddDays(-2));

        Assert.True(model.IsSearch);
        Assert.Equal([3, 2], model.Results.Items.Select(o => o.DailyNumber));
    }

    [Fact]
    public async Task Search_ByStatusWithoutDate_SearchesAllDays()
    {
        SeedOrderAt(TodayStartUtc.AddDays(-3), 1, OrderStatus.Voided);
        SeedOrderAt(TodayStartUtc.AddMinutes(1), 1, OrderStatus.Voided);
        SeedOrderAt(TodayStartUtc.AddMinutes(2), 2, OrderStatus.Completed);

        var model = await SearchAsync(status: OrderStatus.Voided);

        Assert.Equal(2, model.Results.TotalCount);
        Assert.All(model.Results.Items, o => Assert.Equal(OrderStatus.Voided, o.Status));
    }

    [Fact]
    public async Task Search_Results_PagedByTen()
    {
        for (var n = 1; n <= 13; n++)
        {
            SeedOrderAt(TodayStartUtc.AddMinutes(n), n);
        }

        var model = await SearchAsync(start: TaipeiTime.BusinessToday, end: TaipeiTime.BusinessToday, page: 2);

        Assert.Equal(13, model.Results.TotalCount);
        Assert.Equal(2, model.Results.TotalPages);
        Assert.Equal([3, 2, 1], model.Results.Items.Select(o => o.DailyNumber));
    }

    // ── 加點與金額計算 ──────────────────────────────────────────

    [Fact]
    public async Task AddItems_SimpleItem_TotalIsPriceTimesQuantity()
    {
        var orderId = _host.SeedOrder();

        await _host.CreateController().AddItems(orderId, Batch(AddCommand(SimpleItemId, quantity: 3)));

        var order = _host.LoadOrder(orderId);
        var item = Assert.Single(order.Items);
        Assert.Equal(3, item.Quantity);
        Assert.Equal(100m, item.UnitPrice);
        Assert.Null(item.SpiceLevel);          // 不可調辣度的品項不記錄辣度
        Assert.False(item.IsPrinted);
        Assert.Equal(300m, order.TotalAmount);
    }

    [Fact]
    public async Task AddItems_CustomItem_SingleServingAddOnsPriced()
    {
        var orderId = _host.SeedOrder();

        await _host.CreateController().AddItems(orderId, Batch(AddCommand(CustomItemId, quantity: 1, spice: 3, (EggAddOnId, 2))));

        var order = _host.LoadOrder(orderId);
        var item = Assert.Single(order.Items);
        Assert.Equal(1, item.Quantity);
        Assert.Equal(3, item.SpiceLevel);
        var addOn = Assert.Single(item.AddOns);
        Assert.Equal("加蛋", addOn.AddOnName);
        Assert.Equal(10m, addOn.UnitPrice);
        Assert.Equal(140m, order.TotalAmount);  // 120 + 10 x 2
    }

    [Fact]
    public async Task AddItems_CustomItemMultipleServings_AddOnsAppliedToEachServing()
    {
        var orderId = _host.SeedOrder();

        // v10：客製化品項可點多份，加料數量為每份的量，存成同一行
        await _host.CreateController().AddItems(orderId, Batch(AddCommand(CustomItemId, quantity: 3, spice: 2, (EggAddOnId, 2))));

        var order = _host.LoadOrder(orderId);
        var item = Assert.Single(order.Items);
        Assert.Equal(3, item.Quantity);
        Assert.Equal(2, item.SpiceLevel);
        Assert.Equal(2, Assert.Single(item.AddOns).Quantity);   // 存每份的量，不預先乘份數
        Assert.Equal(60m, item.AddOnsTotal);                    // 10 x 2 顆 x 3 份
        Assert.Equal(420m, order.TotalAmount);                  // (120 + 10 x 2) x 3
    }

    [Fact]
    public async Task RemoveItem_CustomItemMultipleServings_RecalculatesTotalWithAddOns()
    {
        var orderId = _host.SeedOrder();
        await _host.CreateController().AddItems(orderId, Batch(AddCommand(CustomItemId, quantity: 2, spice: 1, (EggAddOnId, 1))));
        await _host.CreateController().AddItems(orderId, Batch(AddCommand(SimpleItemId, quantity: 1)));
        Assert.Equal(360m, _host.LoadOrder(orderId).TotalAmount);  // (120 + 10) x 2 + 100

        var simpleId = _host.LoadOrder(orderId).Items.Single(i => i.MenuItemId == SimpleItemId).Id;
        await _host.CreateController().RemoveItem(orderId, simpleId);

        Assert.Equal(260m, _host.LoadOrder(orderId).TotalAmount);
    }

    [Fact]
    public async Task AddItems_CustomItemWithoutSpice_DefaultsToTwo()
    {
        var orderId = _host.SeedOrder();

        await _host.CreateController().AddItems(orderId, Batch(AddCommand(CustomItemId)));

        Assert.Equal(OrderLimits.DefaultSpiceLevel, Assert.Single(_host.LoadOrder(orderId).Items).SpiceLevel);
    }

    [Fact]
    public async Task AddItems_AddOnsOnItemNotSupportingThem_AreIgnored()
    {
        var orderId = _host.SeedOrder();

        await _host.CreateController().AddItems(orderId, Batch(AddCommand(SimpleItemId, 1, null, (EggAddOnId, 1))));

        var order = _host.LoadOrder(orderId);
        Assert.Empty(Assert.Single(order.Items).AddOns);
        Assert.Equal(100m, order.TotalAmount);
    }

    [Fact]
    public async Task AddItems_InactiveAddOn_RejectedAndNothingAdded()
    {
        var orderId = _host.SeedOrder();
        var controller = _host.CreateController();

        await controller.AddItems(orderId, Batch(AddCommand(CustomItemId, 1, null, (InactiveAddOnId, 1))));

        Assert.Equal("爆辣冷麵 的部分加料已下架，請重新選擇。", controller.TempData["Error"]);
        Assert.Empty(_host.LoadOrder(orderId).Items);
    }

    [Fact]
    public async Task AddItems_InactiveMenuItem_Rejected()
    {
        var orderId = _host.SeedOrder();
        var controller = _host.CreateController();

        await controller.AddItems(orderId, Batch(AddCommand(InactiveItemId)));

        Assert.Equal("品項不存在或已下架，請重新選擇。", controller.TempData["Error"]);
        Assert.Empty(_host.LoadOrder(orderId).Items);
    }

    [Fact]
    public async Task AddItems_PriceChangedLater_ExistingItemKeepsOrderedPrice()
    {
        var orderId = _host.SeedOrder();
        await _host.CreateController().AddItems(orderId, Batch(AddCommand(SimpleItemId)));

        using (var db = _host.CreateDbContext())
        {
            db.MenuItems.Find(SimpleItemId)!.Price = 999m;
            db.SaveChanges();
        }

        // 再加點一份同品項：新品項用新價，舊品項維持點餐當下的價格
        await _host.CreateController().AddItems(orderId, Batch(AddCommand(SimpleItemId)));
        var order = _host.LoadOrder(orderId);
        Assert.Equal([100m, 999m], order.Items.OrderBy(i => i.Id).Select(i => i.UnitPrice));
        Assert.Equal(1099m, order.TotalAmount);
    }

    [Theory]
    [InlineData(OrderStatus.Completed)]
    [InlineData(OrderStatus.Voided)]
    public async Task AddItems_ClosedOrder_Rejected(OrderStatus status)
    {
        var orderId = _host.SeedOrder(status, Item(isPrinted: true));
        var controller = _host.CreateController();

        await controller.AddItems(orderId, Batch(AddCommand(SimpleItemId)));

        Assert.Equal("訂單已鎖定，無法加點。", controller.TempData["Error"]);
        Assert.Single(_host.LoadOrder(orderId).Items);
    }

    // ── 整批點餐（v14） ─────────────────────────────────────────

    [Fact]
    public async Task AddItems_MultipleItems_AllSavedInOneBatch()
    {
        var orderId = _host.SeedOrder();
        var controller = _host.CreateController();

        await controller.AddItems(orderId, Batch(
            AddCommand(SimpleItemId, quantity: 2),
            AddCommand(CustomItemId, quantity: 1, spice: 4, (EggAddOnId, 1)),
            AddCommand(CustomItemId, quantity: 2, spice: 0)));

        var order = _host.LoadOrder(orderId);
        Assert.Equal(3, order.Items.Count);
        Assert.All(order.Items, i => Assert.False(i.IsPrinted));
        Assert.Equal(200m + 130m + 240m, order.TotalAmount);
        Assert.Equal("已送出 5 份。", controller.TempData["Success"]);
        Assert.Equal(true, controller.TempData["AutoPrint"]);   // 非手機：送出即出單
    }

    private const string IPhoneUserAgent = "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1";

    [Fact]
    public async Task AddItems_FromPhone_NoAutoPrintAndAsksToPrintOnIPad()
    {
        var orderId = _host.SeedOrder();
        var controller = _host.CreateController();
        controller.Request.Headers.UserAgent = IPhoneUserAgent;

        await controller.AddItems(orderId, Batch(AddCommand(SimpleItemId, quantity: 2)));

        Assert.Equal("已送出 2 份，請到 iPad 按「確認訂單」出單。", controller.TempData["Success"]);
        Assert.Null(controller.TempData["AutoPrint"]);
        Assert.False(Assert.Single(_host.LoadOrder(orderId).Items).IsPrinted);
    }

    [Fact]
    public async Task AddItems_Rejected_NoAutoPrint()
    {
        var orderId = _host.SeedOrder();
        var controller = _host.CreateController();

        await controller.AddItems(orderId, Batch(AddCommand(InactiveItemId)));

        Assert.Null(controller.TempData["AutoPrint"]);
    }

    // ── 送出被擋時保留清單（v48）：只有伺服器接受加點才通知頁面清掉暫存 ──

    [Fact]
    public async Task AddItems_Success_SetsCartAccepted()
    {
        var orderId = _host.SeedOrder();
        var controller = _host.CreateController();

        await controller.AddItems(orderId, Batch(AddCommand(SimpleItemId)));

        Assert.Equal(true, controller.TempData["CartAccepted"]);
    }

    [Fact]
    public async Task AddItems_FromPhone_Success_SetsCartAccepted()
    {
        var orderId = _host.SeedOrder();
        var controller = _host.CreateController();
        controller.Request.Headers.UserAgent = IPhoneUserAgent;

        await controller.AddItems(orderId, Batch(AddCommand(SimpleItemId)));

        Assert.Equal(true, controller.TempData["CartAccepted"]);
    }

    [Fact]
    public async Task AddItems_Blocked_DoesNotSetCartAccepted()
    {
        var orderId = _host.SeedOrder();
        var controller = _host.CreateController();

        await controller.AddItems(orderId, Batch(AddCommand(InactiveItemId)));

        Assert.NotNull(controller.TempData["Error"]);
        Assert.Null(controller.TempData["CartAccepted"]);
    }

    [Fact]
    public async Task Index_ShowsPendingPrintCountForOpenOrdersOnly()
    {
        var pendingId = _host.SeedOrder(OrderStatus.Open, Item(isPrinted: true), Item(), Item());
        var printedId = _host.SeedOrder(OrderStatus.Open, Item(isPrinted: true));
        var voidedId = _host.SeedOrder(OrderStatus.Voided, Item());

        var model = await IndexAsync();

        Assert.Equal(2, model.PendingPrintCounts[pendingId]);
        Assert.False(model.PendingPrintCounts.ContainsKey(printedId));
        Assert.False(model.PendingPrintCounts.ContainsKey(voidedId));
    }

    [Fact]
    public async Task Index_EmptyOrderIds_OnlyOrdersWithoutItems()
    {
        // 空單（v48）：沒有任何品項才算；有待出單或已出單品項的單都不是空單
        var emptyId = _host.SeedOrder();
        var pendingId = _host.SeedOrder(OrderStatus.Open, Item());
        var printedId = _host.SeedOrder(OrderStatus.Open, Item(isPrinted: true));

        var model = await IndexAsync();

        Assert.Equal([emptyId], model.EmptyOrderIds.ToArray());
        Assert.DoesNotContain(pendingId, model.EmptyOrderIds);
        Assert.DoesNotContain(printedId, model.EmptyOrderIds);
    }

    [Fact]
    public async Task Index_PendingPrintCountIsTotalServings()
    {
        // 客人以畫記寫份數（v24），店員對單看總份數：滷肉飯 x5 + 1 份 = 6 份
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(quantity: 5), Item(), Item(quantity: 3, isPrinted: true));

        var model = await IndexAsync();

        Assert.Equal(6, model.PendingPrintCounts[orderId]);
    }

    [Fact]
    public async Task AddItems_SuccessMessageShowsTotalServings()
    {
        var orderId = _host.SeedOrder();
        var controller = _host.CreateController();

        await controller.AddItems(orderId, Batch(AddCommand(SimpleItemId, quantity: 5), AddCommand(SimpleItemId)));

        Assert.Equal("已送出 6 份。", controller.TempData["Success"]);
    }

    [Fact]
    public async Task AddItems_OneInvalidItem_NothingAdded()
    {
        var orderId = _host.SeedOrder();
        var controller = _host.CreateController();

        // 前兩項都合法，最後一項已下架：整批退回，不能只寫入一半
        await controller.AddItems(orderId, Batch(
            AddCommand(SimpleItemId),
            AddCommand(CustomItemId, 1, 2, (EggAddOnId, 1)),
            AddCommand(InactiveItemId)));

        var order = _host.LoadOrder(orderId);
        Assert.Empty(order.Items);
        Assert.Equal(0m, order.TotalAmount);
        Assert.NotNull(controller.TempData["Error"]);
    }

    [Fact]
    public async Task AddItems_EmptyBatch_Rejected()
    {
        var orderId = _host.SeedOrder();
        var controller = _host.CreateController();

        await controller.AddItems(orderId, Batch());

        Assert.Equal("請先選擇品項。", controller.TempData["Error"]);
        Assert.Empty(_host.LoadOrder(orderId).Items);
    }

    [Fact]
    public async Task AddItems_PendingPlusBatchOverLimit_Rejected()
    {
        // 已有 19 項待出單，再送 2 項即超過 20 項
        var pending = Enumerable.Range(0, OrderLimits.MaxPendingItems - 1).Select(_ => Item()).ToArray();
        var orderId = _host.SeedOrder(OrderStatus.Open, pending);
        var controller = _host.CreateController();

        await controller.AddItems(orderId, Batch(AddCommand(SimpleItemId), AddCommand(SimpleItemId)));

        Assert.Equal(OrderLimits.MaxPendingItems - 1, _host.LoadOrder(orderId).Items.Count);
        Assert.Contains("待出單最多 20 種品項", (string?)controller.TempData["Error"]);
    }

    [Fact]
    public async Task AddItems_PrintedItemsNotCountedTowardLimit()
    {
        // 已出單 20 項不計入上限，可再送滿 20 項待出單
        var printed = Enumerable.Range(0, OrderLimits.MaxPendingItems).Select(_ => Item(isPrinted: true)).ToArray();
        var orderId = _host.SeedOrder(OrderStatus.Open, printed);
        var batch = Enumerable.Range(0, OrderLimits.MaxPendingItems).Select(_ => AddCommand(SimpleItemId)).ToArray();

        await _host.CreateController().AddItems(orderId, Batch(batch));

        Assert.Equal(OrderLimits.MaxPendingItems * 2, _host.LoadOrder(orderId).Items.Count);
    }

    // ── 限內用品項（v47） ───────────────────────────────────────

    /// <summary>新增一個限內用品項（例如啤酒）；測試主機的預設菜單沒有限內用品項，既有測試不受影響。</summary>
    private int SeedDineInOnlyItem(string name = "啤酒")
    {
        using var db = _host.CreateDbContext();
        var item = new MenuItem { Name = name, Price = 80m, CategoryId = CategoryId, DineInOnly = true };
        db.MenuItems.Add(item);
        db.SaveChanges();
        return item.Id;
    }

    private void SetChannel(int orderId, OrderChannel channel)
    {
        using var db = _host.CreateDbContext();
        db.Orders.Find(orderId)!.Channel = channel;
        db.SaveChanges();
    }

    [Fact]
    public async Task AddItems_TakeoutWithDineInOnly_Rejected()
    {
        // 編號快速輸入（12*2）繞過卡片禁用時，伺服器仍要擋下
        var beerId = SeedDineInOnlyItem();
        var orderId = _host.SeedOrder();   // 預設外帶
        var controller = _host.CreateController();

        await controller.AddItems(orderId, Batch(AddCommand(beerId, quantity: 2)));

        Assert.Equal("「啤酒」限內用，外帶單不能點", controller.TempData["Error"]);
        Assert.Empty(_host.LoadOrder(orderId).Items);
    }

    [Fact]
    public async Task AddItems_TakeoutMixedBatch_RejectedWhole()
    {
        // 混合一般品項與限內用品項：整批擋下，不能只加一般品項
        var beerId = SeedDineInOnlyItem();
        var taiwanBeerId = SeedDineInOnlyItem("台啤");
        var orderId = _host.SeedOrder();
        var controller = _host.CreateController();

        await controller.AddItems(orderId, Batch(AddCommand(SimpleItemId), AddCommand(beerId), AddCommand(taiwanBeerId), AddCommand(beerId)));

        Assert.Equal("「啤酒、台啤」限內用，外帶單不能點", controller.TempData["Error"]);
        var order = _host.LoadOrder(orderId);
        Assert.Empty(order.Items);
        Assert.Equal(0m, order.TotalAmount);
    }

    [Fact]
    public async Task AddItems_DineInWithDineInOnly_Allowed()
    {
        var beerId = SeedDineInOnlyItem();
        var orderId = _host.SeedOrder();
        SetChannel(orderId, OrderChannel.DineIn);
        var controller = _host.CreateController();

        await controller.AddItems(orderId, Batch(AddCommand(SimpleItemId), AddCommand(beerId)));

        Assert.Null(controller.TempData["Error"]);
        Assert.Equal(2, _host.LoadOrder(orderId).Items.Count);
    }

    [Fact]
    public async Task ChangeChannel_ToTakeoutWithDineInOnlyItem_Rejected()
    {
        // 與「已結帳不能改」相同的 409＋訊息，前端沿用同一個錯誤顯示
        var beerId = SeedDineInOnlyItem();
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(), Item(menuItemId: beerId, unitPrice: 80m, isPrinted: true));
        SetChannel(orderId, OrderChannel.DineIn);

        var result = await _host.CreateController().ChangeChannel(orderId, OrderChannel.Takeout);

        var conflict = Assert.IsType<ConflictObjectResult>(result);
        Assert.Equal("這張單有限內用品項（啤酒），不能改外帶", conflict.Value);
        Assert.Equal(OrderChannel.DineIn, _host.LoadOrder(orderId).Channel);
    }

    [Fact]
    public async Task ChangeChannel_ToTakeoutWithPendingEditedDineInOnlyItem_Rejected()
    {
        // v46 改單待出（已出單後被修改、IsPrinted 變回 false）的限內用品項仍在單上，同樣不能改外帶
        var beerId = SeedDineInOnlyItem();
        var beer = Item(quantity: 2, menuItemId: beerId, unitPrice: 80m);
        beer.PrintedSnapshot = OrderItemSnapshot.Serialize(new ItemContent(1, null, null, []));
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(isPrinted: true), beer);
        SetChannel(orderId, OrderChannel.DineIn);

        var result = await _host.CreateController().ChangeChannel(orderId, OrderChannel.Takeout);

        var conflict = Assert.IsType<ConflictObjectResult>(result);
        Assert.Equal("這張單有限內用品項（啤酒），不能改外帶", conflict.Value);
        Assert.Equal(OrderChannel.DineIn, _host.LoadOrder(orderId).Channel);
    }

    [Fact]
    public async Task ChangeChannel_ToTakeoutAfterDineInOnlyRemoved_Allowed()
    {
        var beerId = SeedDineInOnlyItem();
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(), Item(menuItemId: beerId, unitPrice: 80m));
        SetChannel(orderId, OrderChannel.DineIn);
        var beerLineId = _host.LoadOrder(orderId).Items.Single(i => i.MenuItemId == beerId).Id;
        await _host.CreateController().RemoveItem(orderId, beerLineId);

        var result = await _host.CreateController().ChangeChannel(orderId, OrderChannel.Takeout);

        Assert.IsType<NoContentResult>(result);
        Assert.Equal(OrderChannel.Takeout, _host.LoadOrder(orderId).Channel);
    }

    [Fact]
    public async Task ChangeChannel_ToDineIn_Unaffected()
    {
        // 改內用不檢查；外帶單理論上不會有限內用品項，但即使有（例如品項事後才改為限內用）也照常改內用
        var beerId = SeedDineInOnlyItem();
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(menuItemId: beerId, unitPrice: 80m));

        var result = await _host.CreateController().ChangeChannel(orderId, OrderChannel.DineIn);

        Assert.IsType<NoContentResult>(result);
        Assert.Equal(OrderChannel.DineIn, _host.LoadOrder(orderId).Channel);
    }

    [Fact]
    public async Task RemoveItem_RecalculatesTotal()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(quantity: 2), Item(quantity: 1));
        var removeId = _host.LoadOrder(orderId).Items.OrderBy(i => i.Id).First().Id;

        await _host.CreateController().RemoveItem(orderId, removeId);

        var order = _host.LoadOrder(orderId);
        Assert.Single(order.Items);
        Assert.Equal(100m, order.TotalAmount);
    }

    [Fact]
    public async Task RemoveItem_PrintedItem_RemovedWhenAnotherPrintedRemains()
    {
        // v43.4：已出單品項也可移除（點錯直接改），金額跟著重算
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(quantity: 2, isPrinted: true), Item(isPrinted: true));
        var removeId = _host.LoadOrder(orderId).Items.Single(i => i.Quantity == 2).Id;

        await _host.CreateController().RemoveItem(orderId, removeId);

        var order = _host.LoadOrder(orderId);
        Assert.Single(order.Items);
        Assert.Equal(100m, order.TotalAmount);
    }

    [Fact]
    public async Task RemoveItem_LastPrintedItem_BlockedEvenWithPendingItems()
    {
        // 只剩待出單品項時訂單會變回「未成立」，可取消整張刪除；所以最後一道已出單品項不能移除（稽核第 1 項）
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(quantity: 2, isPrinted: true), Item());
        var printedId = _host.LoadOrder(orderId).Items.Single(i => i.IsPrinted).Id;
        var controller = _host.CreateController();

        await controller.RemoveItem(orderId, printedId);

        var order = _host.LoadOrder(orderId);
        Assert.Equal(2, order.Items.Count);
        Assert.Equal(300m, order.TotalAmount);
        Assert.Equal("最後一道不能移除，整張不要請作廢", controller.TempData["Error"]);
    }

    [Fact]
    public async Task RemoveItem_PrintedItem_OrderCannotThenBeCancelled()
    {
        // 稽核發現的路徑：移除全部已出單品項 → 取消 → 整張單從資料庫消失。修正後訂單必須還在
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(isPrinted: true));
        var printedId = _host.LoadOrder(orderId).Items.Single().Id;

        await _host.CreateController().RemoveItem(orderId, printedId);
        await _host.CreateController().CancelPendingItems(orderId);

        using var db = _host.CreateDbContext();
        Assert.True(db.Orders.Any(o => o.Id == orderId));
        Assert.Single(_host.LoadOrder(orderId).Items);
    }

    /// <summary>唯一一道已出單品項被修改、改單還沒印（v46）：IsPrinted 變回 false，但廚房已收過。</summary>
    private int SeedOrderWithOnlyEditedPrintedItem()
    {
        var item = Item(quantity: 2);
        item.PrintedSnapshot = OrderItemSnapshot.Serialize(new ItemContent(1, null, null, []));
        return _host.SeedOrder(OrderStatus.Open, item);
    }

    [Fact]
    public async Task CancelPendingItems_OnlyEditedPrintedItem_Blocked()
    {
        var orderId = SeedOrderWithOnlyEditedPrintedItem();
        var controller = _host.CreateController();

        await controller.CancelPendingItems(orderId);

        using var db = _host.CreateDbContext();
        Assert.True(db.Orders.Any(o => o.Id == orderId));
        Assert.Single(_host.LoadOrder(orderId).Items);
        Assert.NotNull(controller.TempData["Error"]);
    }

    [Fact]
    public async Task RemoveItem_LastSentToKitchenItemEdited_Blocked()
    {
        var orderId = SeedOrderWithOnlyEditedPrintedItem();
        var itemId = _host.LoadOrder(orderId).Items.Single().Id;
        var controller = _host.CreateController();

        await controller.RemoveItem(orderId, itemId);

        Assert.Single(_host.LoadOrder(orderId).Items);
        Assert.Equal("最後一道不能移除，整張不要請作廢", controller.TempData["Error"]);
    }

    [Fact]
    public async Task CancelPendingItems_NothingEverPrinted_DeletesOrder()
    {
        // v15：未成立（從未出單）的訂單取消即刪除，連同品項與加料，不留作廢紀錄
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(), Item());
        await _host.CreateController().AddItems(orderId, Batch(AddCommand(CustomItemId, 1, 2, (EggAddOnId, 1))));

        var result = await _host.CreateController().CancelPendingItems(orderId);

        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(result).ActionName);
        using var db = _host.CreateDbContext();
        Assert.False(db.Orders.Any(o => o.Id == orderId));
        Assert.Empty(db.OrderItems);
        Assert.Empty(db.OrderItemAddOns);
    }

    [Fact]
    public async Task CancelPendingItems_EmptyOrder_DeletesOrder()
    {
        var orderId = _host.SeedOrder();

        await _host.CreateController().CancelPendingItems(orderId);

        using var db = _host.CreateDbContext();
        Assert.False(db.Orders.Any(o => o.Id == orderId));
    }

    [Fact]
    public async Task CancelPendingItems_ExpectEmptyButHasItems_Blocked()
    {
        // v48：列表頁以「空單」取消，但另一台剛加了品項（列表過時）：不可連同新品項刪除，導回該單確認
        var orderId = _host.SeedOrder(OrderStatus.Open, Item());
        var controller = _host.CreateController();

        var result = await controller.CancelPendingItems(orderId, expectEmpty: true);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Details", redirect.ActionName);
        Assert.Equal(orderId, redirect.RouteValues!["id"]);
        Assert.Equal("這張單剛加了品項，請點進去確認。", controller.TempData["Error"]);
        Assert.Single(_host.LoadOrder(orderId).Items);
    }

    [Fact]
    public async Task CancelPendingItems_AfterPrinted_Rejected()
    {
        // 已成立的訂單不可取消：整張須作廢、待出單品項須逐項移除，訂單與品項皆不變
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(isPrinted: true), Item());
        var controller = _host.CreateController();

        await controller.CancelPendingItems(orderId);

        Assert.Equal("訂單已出單，無法取消；整張訂單請使用「作廢」，個別待出單品項請逐項移除。", controller.TempData["Error"]);
        var order = _host.LoadOrder(orderId);
        Assert.Equal(OrderStatus.Open, order.Status);
        Assert.Equal(2, order.Items.Count);
        Assert.Equal(200m, order.TotalAmount);
    }

    [Fact]
    public async Task Create_AfterLatestOrderCancelled_ReusesDailyNumber()
    {
        await _host.CreateController().Create(new CreateOrderCommand(OrderChannel.Takeout, null));
        using (var db = _host.CreateDbContext())
        {
            await _host.CreateController().CancelPendingItems(db.Orders.Single().Id);
        }

        await _host.CreateController().Create(new CreateOrderCommand(OrderChannel.Takeout, null));

        using var check = _host.CreateDbContext();
        Assert.Equal(1, check.Orders.Single().DailyNumber);
    }

    // ── 出單（PassPRNT） ────────────────────────────────────────

    [Fact]
    public async Task ConfirmPrint_FirstBatch_PrintsFullOrderWithoutMarkingItems()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(), Item());

        var result = await _host.CreateController().ConfirmPrint(orderId);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("Print", view.ViewName);
        var model = Assert.IsType<PrintTicketViewModel>(view.Model);
        Assert.Equal("全　單", model.Title);
        Assert.Equal(2, model.Items.Count);
        // 全單附顧客聯（v19），客人憑單號加點與取餐
        Assert.True(model.IncludeCustomerCopy);
        var ids = _host.LoadOrder(orderId).Items.Select(i => i.Id);
        Assert.Contains($"items={string.Join(',', ids)}", model.ResultPath);
        // 要等 PassPRNT 回報成功才標記已出單
        Assert.All(_host.LoadOrder(orderId).Items, i => Assert.False(i.IsPrinted));
    }

    [Fact]
    public async Task ConfirmPrint_AfterPrinted_PrintsOnlyAddedItems()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(isPrinted: true), Item(quantity: 2));

        var view = Assert.IsType<ViewResult>(await _host.CreateController().ConfirmPrint(orderId));

        var model = Assert.IsType<PrintTicketViewModel>(view.Model);
        Assert.Equal("加　點", model.Title);
        Assert.Equal("訂單目前總金額", model.TotalLabel);
        Assert.Equal(2, Assert.Single(model.Items).Quantity);
        // 加點時客人已有單號，不再附顧客聯（v19）
        Assert.False(model.IncludeCustomerCopy);
    }

    [Fact]
    public async Task ConfirmPrint_NoPendingItems_ShowsError()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(isPrinted: true));
        var controller = _host.CreateController();

        Assert.IsType<RedirectToActionResult>(await controller.ConfirmPrint(orderId));
        Assert.Equal("目前沒有尚未出單的品項。", controller.TempData["Error"]);
    }

    [Fact]
    public async Task ConfirmPrint_CompletedOrder_Rejected()
    {
        var orderId = _host.SeedOrder(OrderStatus.Completed, Item());
        var controller = _host.CreateController();

        Assert.IsType<RedirectToActionResult>(await controller.ConfirmPrint(orderId));
        Assert.Equal("訂單已鎖定，無法出單。", controller.TempData["Error"]);
    }

    [Fact]
    public void PrintResult_Failed_SetsPrintFailureAndRedirects()
    {
        var controller = _host.CreateController();

        var result = controller.PrintResult(5, "1,2", "1", "Paper Empty");

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Details", redirect.ActionName);
        Assert.Equal(PrintFailureMessage.For("1", false), controller.TempData["PrintFailure"]);
        Assert.Null(controller.TempData["Warning"]);
        Assert.Equal(false, controller.TempData["PrintFailureIsReprint"]);
    }

    [Fact]
    public void PrintResult_ReprintFailed_SetsReprintFlag()
    {
        var controller = _host.CreateController();

        var result = controller.PrintResult(5, null, "4", null);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(PrintFailureMessage.For("4", true), controller.TempData["PrintFailure"]);
        Assert.Equal(true, controller.TempData["PrintFailureIsReprint"]);
    }

    [Fact]
    public void PrintResult_Succeeded_AsksToMarkPrintedViaPost()
    {
        var view = Assert.IsType<ViewResult>(_host.CreateController().PrintResult(5, "1,2", "0", null));

        Assert.Equal("PrintSucceeded", view.ViewName);
        Assert.Equal(new PrintSucceededViewModel(5, "1,2"), view.Model);
    }

    [Fact]
    public async Task MarkPrinted_MarksOnlyItemsSentToPrinter()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(), Item());
        var ids = _host.LoadOrder(orderId).Items.OrderBy(i => i.Id).Select(i => i.Id).ToList();

        await _host.CreateController().MarkPrinted(orderId, ids[0].ToString());

        var order = _host.LoadOrder(orderId);
        Assert.True(order.Items.Single(i => i.Id == ids[0]).IsPrinted);
        Assert.False(order.Items.Single(i => i.Id == ids[1]).IsPrinted);
    }

    // ── 外帶點完即結帳（v16） ───────────────────────────────────

    [Fact]
    public async Task MarkPrinted_TakeoutAllPrinted_OpensCheckout()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(), Item());   // SeedOrder 為外帶
        var ids = string.Join(',', _host.LoadOrder(orderId).Items.Select(i => i.Id));
        var controller = _host.CreateController();

        await controller.MarkPrinted(orderId, ids);

        Assert.Equal(true, controller.TempData["AutoCheckout"]);
    }

    [Fact]
    public async Task MarkPrinted_TakeoutStillPending_DoesNotOpenCheckout()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(), Item());
        var firstId = _host.LoadOrder(orderId).Items.Min(i => i.Id);
        var controller = _host.CreateController();

        await controller.MarkPrinted(orderId, firstId.ToString());

        Assert.Null(controller.TempData["AutoCheckout"]);
    }

    [Fact]
    public async Task MarkPrinted_DineIn_DoesNotOpenCheckout()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item());
        using (var db = _host.CreateDbContext())
        {
            db.Orders.Single(o => o.Id == orderId).Channel = OrderChannel.DineIn;
            db.SaveChanges();
        }
        var ids = string.Join(',', _host.LoadOrder(orderId).Items.Select(i => i.Id));
        var controller = _host.CreateController();

        await controller.MarkPrinted(orderId, ids);

        Assert.Null(controller.TempData["AutoCheckout"]);
    }

    // ── 內用出完單回到訂單列表 ───────────────────────────────────

    [Fact]
    public async Task MarkPrinted_DineInAllPrinted_RedirectsToOrderList()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(), Item());
        using (var db = _host.CreateDbContext())
        {
            db.Orders.Single(o => o.Id == orderId).Channel = OrderChannel.DineIn;
            db.SaveChanges();
        }
        var ids = string.Join(',', _host.LoadOrder(orderId).Items.Select(i => i.Id));
        var controller = _host.CreateController();

        var result = await controller.MarkPrinted(orderId, ids);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Index", redirect.ActionName);
        // 列表以大字顯示單號並暫停一鍵開單（v40），不再另外顯示一般成功訊息
        Assert.Equal(_host.LoadOrder(orderId).DailyNumber, controller.TempData["PrintedOrderNumber"]);
        Assert.Null(controller.TempData["Success"]);
    }

    [Fact]
    public async Task MarkPrinted_TakeoutOrStillPending_DoesNotSetPrintedOrderNumber()
    {
        // 只有內用出完單回列表才暫停開單；外帶留在訂單頁結帳、內用還有待出單時都不該影響列表
        var takeoutId = _host.SeedOrder(OrderStatus.Open, Item());
        var takeout = _host.CreateController();
        await takeout.MarkPrinted(takeoutId, string.Join(',', _host.LoadOrder(takeoutId).Items.Select(i => i.Id)));
        Assert.Null(takeout.TempData["PrintedOrderNumber"]);

        var dineInId = _host.SeedOrder(OrderStatus.Open, Item(), Item());
        using (var db = _host.CreateDbContext())
        {
            db.Orders.Single(o => o.Id == dineInId).Channel = OrderChannel.DineIn;
            db.SaveChanges();
        }
        var partial = _host.CreateController();
        await partial.MarkPrinted(dineInId, _host.LoadOrder(dineInId).Items.Min(i => i.Id).ToString());
        Assert.Null(partial.TempData["PrintedOrderNumber"]);
    }

    [Fact]
    public async Task MarkPrinted_DineInStillPending_StaysOnOrder()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(), Item());
        using (var db = _host.CreateDbContext())
        {
            db.Orders.Single(o => o.Id == orderId).Channel = OrderChannel.DineIn;
            db.SaveChanges();
        }
        var firstId = _host.LoadOrder(orderId).Items.Min(i => i.Id);

        var result = await _host.CreateController().MarkPrinted(orderId, firstId.ToString());

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Details", redirect.ActionName);
    }

    [Fact]
    public async Task MarkPrinted_TakeoutAllPrinted_StaysOnOrder()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(), Item());   // SeedOrder 為外帶
        var ids = string.Join(',', _host.LoadOrder(orderId).Items.Select(i => i.Id));

        var result = await _host.CreateController().MarkPrinted(orderId, ids);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Details", redirect.ActionName);
    }

    // ── 改單出單（v46） ─────────────────────────────────────────

    /// <summary>已出單後被改成 quantity 份的品項（廚房手上是 printedQuantity 份），等待印改單。</summary>
    private static OrderItem EditedPrintedItem(int quantity, int printedQuantity)
    {
        var item = Item(quantity: quantity);
        item.PrintedSnapshot = OrderItemSnapshot.Serialize(new ItemContent(printedQuantity, null, null, []));
        return item;
    }

    [Fact]
    public async Task ConfirmPrint_ChangedAndNewItems_TitleAndSections()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open,
            Item(isPrinted: true), EditedPrintedItem(quantity: 1, printedQuantity: 2), Item(quantity: 3));
        var items = _host.LoadOrder(orderId).Items.OrderBy(i => i.Id).ToList();
        var (editedId, addedId) = (items[1].Id, items[2].Id);

        var view = Assert.IsType<ViewResult>(await _host.CreateController().ConfirmPrint(orderId));

        var model = Assert.IsType<PrintTicketViewModel>(view.Model);
        Assert.Equal("改單＋加點", model.Title);
        Assert.Equal("訂單目前總金額", model.TotalLabel);
        var changed = Assert.Single(model.ChangedItems);
        Assert.Equal(editedId, changed.Item.Id);
        var quantityRow = changed.Diffs.Single(d => d.Label == "份數");
        Assert.True(quantityRow.Changed);
        Assert.Equal(("2", "1"), (quantityRow.Before, quantityRow.After));
        Assert.Equal(addedId, Assert.Single(model.Items).Id);
        // 印完要標記的仍是全部待出單品項：改單與加點一起印出
        Assert.Contains($"items={editedId},{addedId}", model.ResultPath);
        Assert.False(model.IncludeCustomerCopy);
    }

    [Fact]
    public async Task ConfirmPrint_ChangedOnly_TitleIsChangeTicket()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, EditedPrintedItem(quantity: 1, printedQuantity: 2));

        var view = Assert.IsType<ViewResult>(await _host.CreateController().ConfirmPrint(orderId));

        var model = Assert.IsType<PrintTicketViewModel>(view.Model);
        // 唯一一道已出單品項被修改：不可印成全單與顧客聯
        Assert.Equal("改　單", model.Title);
        Assert.Single(model.ChangedItems);
        Assert.Empty(model.Items);
        Assert.False(model.IncludeCustomerCopy);
    }

    [Fact]
    public async Task MarkPrinted_AfterChangeTicket_ClearsSnapshot()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(isPrinted: true), EditedPrintedItem(quantity: 1, printedQuantity: 2));
        var model = Assert.IsType<PrintTicketViewModel>(Assert.IsType<ViewResult>(await _host.CreateController().ConfirmPrint(orderId)).Model);
        var items = model.ResultPath.Split("items=")[1];
        Assert.IsType<ViewResult>(_host.CreateController().PrintResult(orderId, items, "0", null));

        await _host.CreateController().MarkPrinted(orderId, items);

        Assert.All(_host.LoadOrder(orderId).Items, i =>
        {
            Assert.True(i.IsPrinted);
            Assert.Null(i.PrintedSnapshot);
        });
    }

    [Fact]
    public async Task MarkPrinted_TakeoutAfterChangeTicket_AutoCheckout()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(isPrinted: true), EditedPrintedItem(quantity: 1, printedQuantity: 2));   // SeedOrder 為外帶
        var model = Assert.IsType<PrintTicketViewModel>(Assert.IsType<ViewResult>(await _host.CreateController().ConfirmPrint(orderId)).Model);
        var controller = _host.CreateController();

        await controller.MarkPrinted(orderId, model.ResultPath.Split("items=")[1]);

        Assert.Equal(true, controller.TempData["AutoCheckout"]);
    }

    [Fact]
    public async Task Reprint_VoidedOrder_Rejected()
    {
        var orderId = _host.SeedOrder(OrderStatus.Voided, Item(isPrinted: true));
        var controller = _host.CreateController();

        Assert.IsType<RedirectToActionResult>(await controller.Reprint(orderId));
        Assert.Equal("訂單已作廢，無法補印。", controller.TempData["Error"]);
    }

    [Fact]
    public async Task Reprint_DoesNotCarryItemIds()
    {
        var orderId = _host.SeedOrder(OrderStatus.Completed, Item(isPrinted: true));

        var view = Assert.IsType<ViewResult>(await _host.CreateController().Reprint(orderId));

        var model = Assert.IsType<PrintTicketViewModel>(view.Model);
        Assert.Equal("補　印", model.Title);
        Assert.DoesNotContain("items=", model.ResultPath);
        Assert.False(model.IncludeCustomerCopy);
    }

    // ── 修改已送出品項（v46） ───────────────────────────────────

    private static EditOrderItemCommand EditCommand(int quantity, int? spice = null, string? note = null, params (int Id, int Qty)[] addOns) =>
        new(quantity, note, spice, addOns.Select(a => new AddOnSelectionCommand(a.Id, a.Qty)).ToList());

    /// <summary>客製化品項附一筆加料；加料價格為下單當下的快照，可與目前價格不同。</summary>
    private static OrderItem ItemWithAddOn(int quantity, bool isPrinted, int addOnId, string addOnName, decimal addOnPrice, int addOnQuantity, decimal unitPrice = 120m)
    {
        var item = Item(quantity, isPrinted, CustomItemId, unitPrice);
        item.SpiceLevel = 2;
        item.AddOns.Add(new OrderItemAddOn { AddOnId = addOnId, AddOnName = addOnName, UnitPrice = addOnPrice, Quantity = addOnQuantity });
        return item;
    }

    /// <summary>建立訂單並回傳第一道品項的編號（SeedOrder 依傳入順序新增，第一道編號最小）。</summary>
    private (int OrderId, int ItemId) SeedForEdit(OrderStatus status, params OrderItem[] items)
    {
        var orderId = _host.SeedOrder(status, items);
        return (orderId, _host.LoadOrder(orderId).Items.Min(i => i.Id));
    }

    private OrderItem LoadItem(int orderId, int itemId) => _host.LoadOrder(orderId).Items.Single(i => i.Id == itemId);

    /// <summary>模擬修改畫面：開啟時帶出品項目前的指紋，按「儲存修改」時一起送出。</summary>
    private async Task<OrderController> EditAsync(int orderId, int itemId, EditOrderItemCommand command, string? userAgent = null)
    {
        var baseline = OrderItemSnapshot.Fingerprint(LoadItem(orderId, itemId));
        var controller = _host.CreateController();
        if (userAgent is not null)
        {
            controller.Request.Headers.UserAgent = userAgent;
        }
        var result = await controller.EditItem(orderId, itemId, baseline, command);
        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Details", redirect.ActionName);
        return controller;
    }

    [Fact]
    public async Task EditItem_PendingItem_UpdatesInPlaceWithoutSnapshot()
    {
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, Item());

        var controller = await EditAsync(orderId, itemId, EditCommand(2, note: " 去冰 "));

        var item = LoadItem(orderId, itemId);
        Assert.Equal((2, "去冰", false), (item.Quantity, item.Note, item.IsPrinted));
        Assert.Null(item.PrintedSnapshot);
        Assert.Null(controller.TempData["Error"]);
        Assert.Equal(200m, _host.LoadOrder(orderId).TotalAmount);
    }

    [Fact]
    public async Task EditItem_PrintedItem_SetsPendingAndCapturesSnapshot()
    {
        var printed = Item(quantity: 2, isPrinted: true);
        printed.Note = "不要蔥";
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, printed);

        await EditAsync(orderId, itemId, EditCommand(1));

        var item = LoadItem(orderId, itemId);
        Assert.False(item.IsPrinted);
        Assert.True(item.SentToKitchen);
        var snapshot = OrderItemSnapshot.Parse(item.PrintedSnapshot);
        Assert.NotNull(snapshot);
        Assert.True(OrderItemSnapshot.SameContent(new ItemContent(2, null, "不要蔥", []), snapshot));
        Assert.Equal((1, (string?)null), (item.Quantity, item.Note));
    }

    [Fact]
    public async Task EditItem_PrintedItemEditedTwice_KeepsFirstSnapshot()
    {
        // 改單還沒印又改一次：廚房手上的仍是第一次修改前的版本，改單的「原」要以它為準
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, Item(isPrinted: true));

        await EditAsync(orderId, itemId, EditCommand(2));
        await EditAsync(orderId, itemId, EditCommand(3));

        var item = LoadItem(orderId, itemId);
        Assert.Equal(3, item.Quantity);
        Assert.False(item.IsPrinted);
        Assert.Equal(1, OrderItemSnapshot.Parse(item.PrintedSnapshot)!.Quantity);
    }

    [Fact]
    public async Task EditItem_RevertToSnapshot_ClearsSnapshotAndMarksPrinted()
    {
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, Item(isPrinted: true));
        await EditAsync(orderId, itemId, EditCommand(2));

        var controller = await EditAsync(orderId, itemId, EditCommand(1));

        var item = LoadItem(orderId, itemId);
        Assert.True(item.IsPrinted);
        Assert.Null(item.PrintedSnapshot);
        Assert.Null(controller.TempData["AutoPrint"]);   // 已回到廚房手上的內容，不必出改單
        Assert.Equal("已改回原內容，不用出改單。金額 $200 → $100（少 $100）", controller.TempData["Success"]);
        Assert.Equal(100m, _host.LoadOrder(orderId).TotalAmount);
    }

    [Fact]
    public async Task EditItem_RevertToSnapshot_TotalUnchanged_KeepsShortMessage()
    {
        // 只改備註不影響金額，改回時總額不變，維持原句
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, Item(isPrinted: true));
        await EditAsync(orderId, itemId, EditCommand(1, note: "去冰"));

        var controller = await EditAsync(orderId, itemId, EditCommand(1));

        Assert.Null(LoadItem(orderId, itemId).PrintedSnapshot);
        Assert.Equal("已改回原內容，不用出改單。", controller.TempData["Success"]);
    }

    [Fact]
    public async Task EditItem_NoChange_NotSaved()
    {
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, Item(isPrinted: true));

        var controller = await EditAsync(orderId, itemId, EditCommand(1));

        Assert.Equal("沒有變更", controller.TempData["Error"]);
        Assert.Null(controller.TempData["Success"]);
        Assert.Null(controller.TempData["AutoPrint"]);
        var order = _host.LoadOrder(orderId);
        Assert.Equal(0, order.Version);
        Assert.True(order.Items.Single().IsPrinted);
    }

    [Fact]
    public async Task EditItem_RecalculatesTotal_WithAddOnsPerServing()
    {
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open,
            ItemWithAddOn(quantity: 2, isPrinted: true, EggAddOnId, "加蛋", addOnPrice: 20m, addOnQuantity: 1, unitPrice: 100m));

        var controller = await EditAsync(orderId, itemId, EditCommand(3, spice: 2, addOns: (EggAddOnId, 1)));

        Assert.Equal(360m, _host.LoadOrder(orderId).TotalAmount);
        Assert.Equal("已修改。金額 $240 → $360（多 $120）", controller.TempData["Success"]);
    }

    [Fact]
    public async Task EditItem_MultipleItems_MessageShowsOrderTotal()
    {
        // 金額顯示訂單總額（Ruling 4）：收錢看的是總額，不是這道的小計
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open,
            ItemWithAddOn(quantity: 2, isPrinted: true, EggAddOnId, "加蛋", addOnPrice: 20m, addOnQuantity: 1, unitPrice: 100m),
            Item(isPrinted: true));

        var controller = await EditAsync(orderId, itemId, EditCommand(3, spice: 2, addOns: (EggAddOnId, 1)));

        Assert.Equal(460m, _host.LoadOrder(orderId).TotalAmount);
        Assert.Equal("已修改。金額 $340 → $460（多 $120）", controller.TempData["Success"]);
    }

    [Fact]
    public async Task EditItem_ItemWithoutAddOnSupport_CannotAddAddOn()
    {
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, Item());

        var controller = await EditAsync(orderId, itemId, EditCommand(1, addOns: (EggAddOnId, 1)));

        Assert.NotNull(controller.TempData["Error"]);
        Assert.Empty(LoadItem(orderId, itemId).AddOns);
        Assert.Equal(0, _host.LoadOrder(orderId).Version);
    }

    [Fact]
    public async Task EditItem_InactiveMenuItem_CannotAddAddOn()
    {
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, Item(isPrinted: true, menuItemId: InactiveItemId, unitPrice: 50m));

        var controller = await EditAsync(orderId, itemId, EditCommand(1, addOns: (EggAddOnId, 1)));

        Assert.NotNull(controller.TempData["Error"]);
        Assert.Empty(LoadItem(orderId, itemId).AddOns);
        Assert.True(LoadItem(orderId, itemId).IsPrinted);
    }

    [Fact]
    public async Task EditItem_AmountDecrease_ShowsLess()
    {
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, Item(quantity: 2));

        var controller = await EditAsync(orderId, itemId, EditCommand(1));

        Assert.Equal("已修改。金額 $200 → $100（少 $100）", controller.TempData["Success"]);
    }

    [Fact]
    public async Task EditItem_AmountUnchanged_ShowsModifiedOnly()
    {
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, Item());

        var controller = await EditAsync(orderId, itemId, EditCommand(1, note: "去冰"));

        Assert.Equal("已修改。", controller.TempData["Success"]);
    }

    [Fact]
    public async Task EditItem_ExistingAddOn_KeepsSnapshotPrice()
    {
        // 加蛋目前 $10，下單時是 $20：原有加料只改數量，價格維持快照
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open,
            ItemWithAddOn(quantity: 1, isPrinted: false, EggAddOnId, "蛋（舊名）", addOnPrice: 20m, addOnQuantity: 1));

        await EditAsync(orderId, itemId, EditCommand(1, spice: 2, addOns: (EggAddOnId, 2)));

        var addOn = Assert.Single(LoadItem(orderId, itemId).AddOns);
        Assert.Equal(("蛋（舊名）", 20m, 2), (addOn.AddOnName, addOn.UnitPrice, addOn.Quantity));
        Assert.Equal(160m, _host.LoadOrder(orderId).TotalAmount);
    }

    [Fact]
    public async Task EditItem_NewAddOn_UsesCurrentPrice()
    {
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, Item(menuItemId: CustomItemId, unitPrice: 120m));

        await EditAsync(orderId, itemId, EditCommand(1, addOns: (EggAddOnId, 1)));

        var addOn = Assert.Single(LoadItem(orderId, itemId).AddOns);
        Assert.Equal(("加蛋", 10m, 1), (addOn.AddOnName, addOn.UnitPrice, addOn.Quantity));
        Assert.Equal(130m, _host.LoadOrder(orderId).TotalAmount);
    }

    [Fact]
    public async Task EditItem_RemovedAddOn_DeletedFromItem()
    {
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open,
            ItemWithAddOn(quantity: 1, isPrinted: false, EggAddOnId, "加蛋", addOnPrice: 10m, addOnQuantity: 1));

        await EditAsync(orderId, itemId, EditCommand(1, spice: 2));

        Assert.Empty(LoadItem(orderId, itemId).AddOns);
        Assert.Equal(120m, _host.LoadOrder(orderId).TotalAmount);
        using var db = _host.CreateDbContext();
        Assert.Empty(db.OrderItemAddOns);
    }

    [Fact]
    public async Task EditItem_NewInactiveAddOn_Rejected()
    {
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, Item(menuItemId: CustomItemId, unitPrice: 120m));

        var controller = await EditAsync(orderId, itemId, EditCommand(1, addOns: (InactiveAddOnId, 1)));

        Assert.NotNull(controller.TempData["Error"]);
        Assert.Empty(LoadItem(orderId, itemId).AddOns);
        Assert.Equal(0, _host.LoadOrder(orderId).Version);
    }

    [Fact]
    public async Task EditItem_ExistingInactiveAddOn_CanKeepOrDecreaseButNotIncrease()
    {
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open,
            ItemWithAddOn(quantity: 1, isPrinted: false, InactiveAddOnId, "停用加料", addOnPrice: 20m, addOnQuantity: 2));

        // 保留：只改備註
        var keep = await EditAsync(orderId, itemId, EditCommand(1, spice: 2, note: "少辣", addOns: (InactiveAddOnId, 2)));
        Assert.Null(keep.TempData["Error"]);

        // 減量
        var decrease = await EditAsync(orderId, itemId, EditCommand(1, spice: 2, note: "少辣", addOns: (InactiveAddOnId, 1)));
        Assert.Null(decrease.TempData["Error"]);
        Assert.Equal(1, Assert.Single(LoadItem(orderId, itemId).AddOns).Quantity);

        // 加量：擋下且不丟例外
        var increase = await EditAsync(orderId, itemId, EditCommand(1, spice: 2, note: "少辣", addOns: (InactiveAddOnId, 3)));
        Assert.NotNull(increase.TempData["Error"]);
        Assert.Equal(1, Assert.Single(LoadItem(orderId, itemId).AddOns).Quantity);
    }

    [Fact]
    public async Task EditItem_InactiveMenuItem_CanDecreaseButNotIncrease()
    {
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, Item(quantity: 2, isPrinted: true, menuItemId: InactiveItemId, unitPrice: 50m));

        var decrease = await EditAsync(orderId, itemId, EditCommand(1));
        Assert.Null(decrease.TempData["Error"]);
        Assert.Equal(1, LoadItem(orderId, itemId).Quantity);

        var increase = await EditAsync(orderId, itemId, EditCommand(2));
        Assert.NotNull(increase.TempData["Error"]);
        Assert.Equal(1, LoadItem(orderId, itemId).Quantity);
    }

    [Fact]
    public async Task EditItem_SpiceIgnoredWhenItemHasNoSpice()
    {
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, Item());

        await EditAsync(orderId, itemId, EditCommand(2, spice: 5));

        var item = LoadItem(orderId, itemId);
        Assert.Equal(2, item.Quantity);
        Assert.Null(item.SpiceLevel);
    }

    [Fact]
    public async Task EditItem_QuantityZero_Rejected()
    {
        // 不要了請按「移除」；表單驗證之外，服務本身也擋，避免其他路徑繞過
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, Item(quantity: 2));

        var controller = await EditAsync(orderId, itemId, EditCommand(0));

        Assert.NotNull(controller.TempData["Error"]);
        Assert.Equal(2, LoadItem(orderId, itemId).Quantity);
    }

    [Fact]
    public async Task EditItem_OverMaxPendingItems_Rejected()
    {
        // 已出單品項改完會變回待出單、多佔一列
        var items = new[] { Item(isPrinted: true) }
            .Concat(Enumerable.Range(0, OrderLimits.MaxPendingItems).Select(_ => Item()))
            .ToArray();
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, items);

        var controller = await EditAsync(orderId, itemId, EditCommand(2));

        Assert.NotNull(controller.TempData["Error"]);
        var item = LoadItem(orderId, itemId);
        Assert.Equal((1, true), (item.Quantity, item.IsPrinted));
        Assert.Equal(0, _host.LoadOrder(orderId).Version);
    }

    [Fact]
    public async Task EditItem_PendingItemsJustBelowMax_Allowed()
    {
        // 邊界：19 列待出單＋改完變回待出單的這道 = 20 列，剛好在上限內
        var items = new[] { Item(isPrinted: true) }
            .Concat(Enumerable.Range(0, OrderLimits.MaxPendingItems - 1).Select(_ => Item()))
            .ToArray();
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, items);

        var controller = await EditAsync(orderId, itemId, EditCommand(2));

        Assert.Null(controller.TempData["Error"]);
        var item = LoadItem(orderId, itemId);
        Assert.Equal((2, false), (item.Quantity, item.IsPrinted));
    }

    [Fact]
    public async Task EditItem_OverMaxOrderTotal_Rejected()
    {
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, Item(unitPrice: 5000m));

        var controller = await EditAsync(orderId, itemId, EditCommand(21));

        Assert.Equal($"訂單總額不可超過 ${OrderLimits.MaxOrderTotal:N0}，請檢查份數或品項售價。", controller.TempData["Error"]);
        Assert.Equal(1, LoadItem(orderId, itemId).Quantity);
        Assert.Equal(5000m, _host.LoadOrder(orderId).TotalAmount);
    }

    [Theory]
    [InlineData(OrderStatus.Completed)]
    [InlineData(OrderStatus.Voided)]
    public async Task EditItem_CompletedOrVoidedOrder_Rejected(OrderStatus status)
    {
        var (orderId, itemId) = SeedForEdit(status, Item(isPrinted: true));

        var controller = await EditAsync(orderId, itemId, EditCommand(2));

        Assert.Equal("訂單已鎖定，無法修改", controller.TempData["Error"]);
        Assert.Equal(1, LoadItem(orderId, itemId).Quantity);
    }

    [Fact]
    public async Task EditItem_StaleBaseline_Rejected()
    {
        // 兩台 iPad 同時開同一道的修改畫面：先存的生效，後存的不得蓋掉
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, Item(isPrinted: true));
        var staleBaseline = OrderItemSnapshot.Fingerprint(LoadItem(orderId, itemId));
        await EditAsync(orderId, itemId, EditCommand(2));

        var controller = _host.CreateController();
        await controller.EditItem(orderId, itemId, staleBaseline, EditCommand(3));

        Assert.Contains("請重新整理", (string?)controller.TempData["Error"]);
        Assert.Equal(2, LoadItem(orderId, itemId).Quantity);
    }

    [Fact]
    public async Task EditItem_UnknownItem_ReturnsNotFound()
    {
        var (orderId, _) = SeedForEdit(OrderStatus.Open, Item());

        var result = await _host.CreateController().EditItem(orderId, 999, "x", EditCommand(2));

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task EditItem_PrintedItem_SetsAutoPrintOnIPad()
    {
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, Item(isPrinted: true));

        var controller = await EditAsync(orderId, itemId, EditCommand(2));

        Assert.Equal(true, controller.TempData["AutoPrint"]);
        Assert.Equal("已修改。金額 $100 → $200（多 $100）", controller.TempData["Success"]);
    }

    [Fact]
    public async Task EditItem_PrintedItemFromPhone_AsksToPrintOnIPad()
    {
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, Item(isPrinted: true));

        var controller = await EditAsync(orderId, itemId, EditCommand(2), IPhoneUserAgent);

        Assert.Null(controller.TempData["AutoPrint"]);
        Assert.Equal("已修改。金額 $100 → $200（多 $100），請到 iPad 出改單。", controller.TempData["Success"]);
    }

    [Fact]
    public async Task EditItem_PendingItem_NoAutoPrint()
    {
        // 廚房還沒收到的品項直接改，等店員按「確認訂單」時一起出單
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, Item());

        var controller = await EditAsync(orderId, itemId, EditCommand(2));

        Assert.Null(controller.TempData["AutoPrint"]);
        Assert.NotNull(controller.TempData["Success"]);
    }

    [Fact]
    public async Task Checkout_EditedPrintedItemNotReprinted_Blocked()
    {
        // 改單沒印出來前廚房不知道內容變了，沿用「有待出單品項不能結帳」擋下，不另寫規則
        var (orderId, itemId) = SeedForEdit(OrderStatus.Open, Item(isPrinted: true));
        await EditAsync(orderId, itemId, EditCommand(2));
        var controller = _host.CreateController();

        await controller.Checkout(orderId, receivedAmount: 1000m, expectedTotal: 200m);

        Assert.Equal("尚有 2 份未出單，請先確認訂單或取消這些品項。", controller.TempData["Error"]);
        Assert.Equal(OrderStatus.Open, _host.LoadOrder(orderId).Status);
    }

    // ── 結帳與作廢（狀態轉換） ─────────────────────────────────

    [Fact]
    public async Task Checkout_AllPrintedAndPaid_CompletesOrder()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(quantity: 2, isPrinted: true));
        var controller = _host.CreateController();

        var result = await controller.Checkout(orderId, 500m);

        var order = _host.LoadOrder(orderId);
        Assert.Equal(OrderStatus.Completed, order.Status);
        Assert.NotNull(order.CompletedAt);
        // 結帳後回點餐頁大字顯示找零（v48）
        Assert.Equal("Index", Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Equal(OrderNumberText.Format(order, TaipeiTime.BusinessToday), controller.TempData["CheckedOutOrderNumber"]);
        Assert.Equal("300", controller.TempData["CheckedOutChange"]);
        Assert.Null(controller.TempData["CheckedOutDiscountNote"]);
        Assert.Null(controller.TempData["Success"]);
    }

    [Fact]
    public async Task Checkout_WithDiscount_SetsDiscountNote()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(quantity: 2, isPrinted: true));
        var controller = _host.CreateController();

        await controller.Checkout(orderId, 500m, discountedAmount: 180m,
            discountReason: DiscountReason.RegularCustomer, expectedTotal: 200m);

        Assert.Equal("折扣 $20，應收 $180", controller.TempData["CheckedOutDiscountNote"]);
        Assert.Equal("320", controller.TempData["CheckedOutChange"]);
    }

    [Fact]
    public async Task Checkout_ExactAmount_ChangeIsZero()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(quantity: 2, isPrinted: true));
        var controller = _host.CreateController();

        await controller.Checkout(orderId, 200m);

        Assert.Equal("0", controller.TempData["CheckedOutChange"]);
    }

    [Fact]
    public async Task Checkout_PendingItems_Blocked()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(isPrinted: true), Item());
        var controller = _host.CreateController();

        await controller.Checkout(orderId, 500m);

        Assert.Equal(OrderStatus.Open, _host.LoadOrder(orderId).Status);
        Assert.Equal("尚有 1 份未出單，請先確認訂單或取消這些品項。", controller.TempData["Error"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(99)]
    public async Task Checkout_MissingOrInsufficientPayment_Blocked(int? received)
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(isPrinted: true));
        var controller = _host.CreateController();

        await controller.Checkout(orderId, received);

        Assert.Equal(OrderStatus.Open, _host.LoadOrder(orderId).Status);
        Assert.NotNull(controller.TempData["Error"]);
    }

    [Fact]
    public async Task Checkout_ExpectedTotalMatches_Completes()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(quantity: 2, isPrinted: true));
        var controller = _host.CreateController();

        await controller.Checkout(orderId, 200m, expectedTotal: 200m);

        Assert.Equal(OrderStatus.Completed, _host.LoadOrder(orderId).Status);
    }

    [Fact]
    public async Task Checkout_TotalChangedSinceModalOpened_BlockedWithoutDiscount()
    {
        // 2026-12-07：結帳視窗開著時被另一台裝置加點（畫面 200，實際 300），擋下請重新確認
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(quantity: 3, isPrinted: true));
        var controller = _host.CreateController();

        await controller.Checkout(orderId, 500m, expectedTotal: 200m);

        Assert.Equal(OrderStatus.Open, _host.LoadOrder(orderId).Status);
        Assert.Equal("訂單金額已變動（目前 $300），請重新開啟結帳視窗確認後再結帳。", controller.TempData["Error"]);
    }

    [Fact]
    public async Task Checkout_StaleDiscountAgainstChangedTotal_Blocked()
    {
        // 稽核發現的路徑：畫面原價 200 打 9 折送 180，實際總額已變 300；修正前會照收、記下折扣 120
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(quantity: 3, isPrinted: true));
        var controller = _host.CreateController();

        await controller.Checkout(orderId, 180m, discountedAmount: 180m,
            discountReason: DiscountReason.RegularCustomer, expectedTotal: 200m);

        var order = _host.LoadOrder(orderId);
        Assert.Equal(OrderStatus.Open, order.Status);
        Assert.Equal(0m, order.DiscountAmount);
    }

    [Fact]
    public async Task Checkout_StoredTotalMismatchesItems_Blocked()
    {
        // 2026-12-07：結帳前以品項重算比對，存著的總額與品項不一致時寧可擋下，不照錯的金額收錢
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(quantity: 2, isPrinted: true));
        using (var db = _host.CreateDbContext())
        {
            db.Orders.Single(o => o.Id == orderId).TotalAmount = 150m;
            db.SaveChanges();
        }
        var controller = _host.CreateController();

        await controller.Checkout(orderId, 500m);

        Assert.Equal(OrderStatus.Open, _host.LoadOrder(orderId).Status);
        Assert.Equal("訂單金額與品項不一致，無法結帳，請聯絡系統管理員。", controller.TempData["Error"]);
    }

    [Fact]
    public async Task AddItems_TotalExceedsMaxOrderTotal_BlockedWithoutSaving()
    {
        // 2026-12-07：總額超過上限時擋下並提示，而不是存檔失敗變成錯誤頁
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(isPrinted: true, unitPrice: OrderLimits.MaxOrderTotal - 50m));
        var controller = _host.CreateController();

        await controller.AddItems(orderId, Batch(AddCommand(SimpleItemId, quantity: 1)));

        var order = _host.LoadOrder(orderId);
        Assert.Single(order.Items);
        Assert.Equal(OrderLimits.MaxOrderTotal - 50m, order.TotalAmount);
        Assert.Equal("訂單總額不可超過 $100,000，請檢查份數或品項售價。", controller.TempData["Error"]);
    }

    [Fact]
    public async Task Checkout_EmptyOrder_Blocked()
    {
        var orderId = _host.SeedOrder();

        await _host.CreateController().Checkout(orderId, 0m);

        Assert.Equal(OrderStatus.Open, _host.LoadOrder(orderId).Status);
    }

    [Fact]
    public async Task Checkout_AlreadyCompleted_Blocked()
    {
        var orderId = _host.SeedOrder(OrderStatus.Completed, Item(isPrinted: true));
        var controller = _host.CreateController();

        await controller.Checkout(orderId, 100m);

        Assert.Equal("訂單狀態不允許結帳，或尚未加入任何品項。", controller.TempData["Error"]);
    }

    [Theory]
    [InlineData(OrderStatus.Open)]
    [InlineData(OrderStatus.Completed)]
    public async Task Void_OpenOrCompleted_RecordsReasonAndOperator(OrderStatus status)
    {
        var orderId = _host.SeedOrder(status, Item(isPrinted: true));

        await _host.CreateController().Void(orderId, new VoidOrderCommand("客人取消"));

        var order = _host.LoadOrder(orderId);
        Assert.Equal(OrderStatus.Voided, order.Status);
        Assert.Equal("客人取消", order.VoidReason);
        Assert.Equal(EmployeeId, order.VoidedByEmployeeId);
    }

    [Fact]
    public async Task Void_WithPendingItems_RemovesPendingAndRecalculatesTotal()
    {
        // v15：作廢時刪除未出單品項（含加料），作廢紀錄與總金額只留實際出過單的部分
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(quantity: 2, isPrinted: true));
        await _host.CreateController().AddItems(orderId, Batch(
            AddCommand(SimpleItemId),
            AddCommand(CustomItemId, 1, 2, (EggAddOnId, 1))));
        var controller = _host.CreateController();

        await controller.Void(orderId, new VoidOrderCommand("客人離開"));

        var order = _host.LoadOrder(orderId);
        Assert.Equal(OrderStatus.Voided, order.Status);
        Assert.True(Assert.Single(order.Items).IsPrinted);
        Assert.Equal(200m, order.TotalAmount);
        Assert.Equal("訂單已作廢，並移除 2 項未出單品項。", controller.TempData["Success"]);
        using var db = _host.CreateDbContext();
        Assert.Empty(db.OrderItemAddOns);
    }

    [Fact]
    public async Task Void_EditedPrintedItem_NotDeleted()
    {
        // v46：改單待出的品項廚房已收過，作廢時不可當成未出單品項刪掉
        var orderId = SeedOrderWithOnlyEditedPrintedItem();

        await _host.CreateController().Void(orderId, new VoidOrderCommand("客人離開"));

        var order = _host.LoadOrder(orderId);
        Assert.Equal(OrderStatus.Voided, order.Status);
        Assert.Single(order.Items);
        Assert.Equal(200m, order.TotalAmount);
    }

    [Fact]
    public async Task Void_NeverPrinted_RejectedUseCancelInstead()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item());
        var controller = _host.CreateController();

        await controller.Void(orderId, new VoidOrderCommand("誤觸"));

        Assert.Equal("訂單尚未出單，請使用「取消」。", controller.TempData["Error"]);
        Assert.Equal(OrderStatus.Open, _host.LoadOrder(orderId).Status);
    }

    [Fact]
    public async Task Void_AlreadyVoided_Rejected()
    {
        var orderId = _host.SeedOrder(OrderStatus.Voided, Item(isPrinted: true));
        var controller = _host.CreateController();

        await controller.Void(orderId, new VoidOrderCommand("再作廢一次"));

        Assert.Equal("此訂單狀態不可作廢。", controller.TempData["Error"]);
    }

    [Fact]
    public async Task UnknownOrder_ReturnsNotFound()
    {
        Assert.IsType<NotFoundResult>(await _host.CreateController().Checkout(999, 100m));
        Assert.IsType<NotFoundResult>(await _host.CreateController().ConfirmPrint(999));
    }
}
