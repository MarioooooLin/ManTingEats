using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using ManTingEats.Models.Commands;
using Xunit;
using static ManTingEats.Tests.OrderControllerTestHost;

namespace ManTingEats.Tests;

/// <summary>營業日欄位、單號唯一限制與訂單版本號（v43.3）：兩台裝置同時操作時靠資料庫擋下，而不是靠畫面。</summary>
public sealed class OrderConcurrencyTests : IDisposable
{
    private readonly OrderControllerTestHost _host = new();

    public void Dispose() => _host.Dispose();

    [Theory]
    [InlineData("2026-12-06T21:59:00Z", "2026-12-06")]   // 台北 12/07 05:59 → 前一營業日
    [InlineData("2026-12-06T22:00:00Z", "2026-12-07")]   // 台北 12/07 06:00 → 當天
    [InlineData("2026-12-07T17:30:00Z", "2026-12-07")]   // 台北 12/08 01:30 跨午夜仍算 12/07
    public void BusinessDateOfUtc_SixAmBoundary(string utc, string expected) =>
        Assert.Equal(DateTime.Parse(expected), TaipeiTime.BusinessDateOfUtc(DateTime.Parse(utc).ToUniversalTime()));

    [Fact]
    public void SameBusinessDateAndNumber_RejectedByDatabase()
    {
        // 兩台同時開單算出同一個單號時，必須由資料庫擋下，取號才能重試（v43.3）
        using var db = _host.CreateDbContext();
        var businessDate = new DateTime(2026, 12, 7);
        db.Orders.AddRange(
            new Order { Channel = OrderChannel.Takeout, BusinessDate = businessDate, DailyNumber = 3, CreatedByEmployeeId = EmployeeId },
            new Order { Channel = OrderChannel.Takeout, BusinessDate = businessDate, DailyNumber = 3, CreatedByEmployeeId = EmployeeId });

        Assert.Throws<DbUpdateException>(() => db.SaveChanges());
    }

    [Fact]
    public void Version_IncrementsWhenOrderOrItemChanges()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item());
        Assert.Equal(0, _host.LoadOrder(orderId).Version);

        using (var db = _host.CreateDbContext())
        {
            db.Orders.Single(o => o.Id == orderId).TableNumber = "A1";
            db.SaveChanges();
        }
        Assert.Equal(1, _host.LoadOrder(orderId).Version);

        // 只改品項、沒載入訂單時，也要讓訂單版本 +1，否則別台裝置看不出訂單被改過
        using (var db = _host.CreateDbContext())
        {
            db.OrderItems.Single(i => i.OrderId == orderId).IsPrinted = true;
            db.SaveChanges();
        }
        Assert.Equal(2, _host.LoadOrder(orderId).Version);

        using (var db = _host.CreateDbContext())
        {
            var added = Item();
            added.OrderId = orderId;
            db.OrderItems.Add(added);
            db.SaveChanges();
        }
        Assert.Equal(3, _host.LoadOrder(orderId).Version);

        using (var db = _host.CreateDbContext())
        {
            db.OrderItems.Remove(db.OrderItems.First(i => i.OrderId == orderId));
            db.SaveChanges();
        }
        Assert.Equal(4, _host.LoadOrder(orderId).Version);
    }

    [Fact]
    public void Version_ItemAndOrderChangedTogether_IncrementsOnce()
    {
        // 同一次存檔改了訂單又改了品項，只算一次修改
        var orderId = _host.SeedOrder(OrderStatus.Open, Item());

        using (var db = _host.CreateDbContext())
        {
            var order = db.Orders.Include(o => o.Items).Single(o => o.Id == orderId);
            order.TotalAmount = 200m;
            order.Items.Single().Quantity = 2;
            db.SaveChanges();
        }

        Assert.Equal(1, _host.LoadOrder(orderId).Version);
    }

    [Fact]
    public void Version_AddOnAdded_IncrementsOrderVersion()
    {
        // 加料掛在品項底下，要經由品項找到所屬訂單
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(menuItemId: CustomItemId, unitPrice: 120m));

        using (var db = _host.CreateDbContext())
        {
            var itemId = db.OrderItems.Single(i => i.OrderId == orderId).Id;
            db.OrderItemAddOns.Add(new OrderItemAddOn { OrderItemId = itemId, AddOnId = EggAddOnId, AddOnName = "加蛋", UnitPrice = 10m, Quantity = 1 });
            db.SaveChanges();
        }

        Assert.Equal(1, _host.LoadOrder(orderId).Version);
    }

    [Fact]
    public void StaleVersion_SaveThrowsConcurrencyException()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item());
        using var a = _host.CreateDbContext();
        using var b = _host.CreateDbContext();
        var orderA = a.Orders.Single(o => o.Id == orderId);
        var orderB = b.Orders.Single(o => o.Id == orderId);

        orderA.TotalAmount = 300m;
        a.SaveChanges();

        orderB.Status = OrderStatus.Completed;
        Assert.Throws<DbUpdateConcurrencyException>(() => b.SaveChanges());
        var saved = _host.LoadOrder(orderId);
        Assert.Equal((OrderStatus.Open, 300m), (saved.Status, saved.TotalAmount));
    }

    /// <summary>模擬另一台裝置搶先存檔：Create 存檔前，用另一個 DbContext 先插入同號訂單（v43.3）。</summary>
    private sealed class ConflictingInsertInterceptor(OrderControllerTestHost host, int maxTimes) : SaveChangesInterceptor
    {
        private int _times;

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            InsertConflict(eventData.Context!);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            InsertConflict(eventData.Context!);
            return ValueTask.FromResult(result);
        }

        private void InsertConflict(DbContext context)
        {
            var pending = context.ChangeTracker.Entries<Order>().FirstOrDefault(e => e.State == EntityState.Added);
            if (pending is null || _times >= maxTimes) return;
            _times++;
            using var other = host.CreateDbContext();
            other.Orders.Add(new Order
            {
                Channel = OrderChannel.Takeout,
                BusinessDate = pending.Entity.BusinessDate,
                DailyNumber = pending.Entity.DailyNumber,
                CreatedByEmployeeId = EmployeeId
            });
            other.SaveChanges();
        }
    }

    private static CreateOrderCommand TakeoutCommand() => new(OrderChannel.Takeout, null);

    [Fact]
    public async Task Create_SetsBusinessDateAndSequentialNumbers()
    {
        await _host.CreateController().Create(TakeoutCommand());
        await _host.CreateController().Create(TakeoutCommand());

        using var db = _host.CreateDbContext();
        var orders = db.Orders.OrderBy(o => o.DailyNumber).ToList();
        Assert.Equal(new[] { 1, 2 }, orders.Select(o => o.DailyNumber));
        Assert.All(orders, o => Assert.Equal(TaipeiTime.BusinessToday, o.BusinessDate));
    }

    [Fact]
    public async Task Create_NumberTakenBetweenReadAndSave_RetriesWithNextNumber()
    {
        var controller = _host.CreateController(new ConflictingInsertInterceptor(_host, 1));

        var result = await controller.Create(TakeoutCommand());

        Assert.IsType<RedirectToActionResult>(result);
        using var db = _host.CreateDbContext();
        Assert.Equal(new[] { 1, 2 }, db.Orders.Select(o => o.DailyNumber).OrderBy(n => n).ToList());
    }

    [Fact]
    public async Task Create_CollidesFourTimes_ShowsErrorWithoutSaving()
    {
        var controller = _host.CreateController(new ConflictingInsertInterceptor(_host, 99));

        var result = await controller.Create(TakeoutCommand());

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Index", redirect.ActionName);
        Assert.Equal("開單失敗，請再按一次。", controller.TempData["Error"]);
        // 只剩模擬「另一台裝置」插入的 3 張（重試 3 次各撞一次），Create 自己的單一張都沒存進去
        using var db = _host.CreateDbContext();
        Assert.Equal(3, db.Orders.Count());
    }

    private const string ConflictMessage = "訂單剛被其他裝置修改，請重新整理後再操作。";

    /// <summary>
    /// 模擬另一台裝置搶先修改同一張單（v43.3）：controller 存檔前，用另一個 DbContext 先改並存檔，
    /// 讓 controller 手上的版本號過時。maxTimes = 1 表示只在第一次存檔插隊，用來驗證自動重試。
    /// </summary>
    private sealed class RacingChangeInterceptor(OrderControllerTestHost host, int orderId, Action<Order> change, int maxTimes = int.MaxValue)
        : SaveChangesInterceptor
    {
        private int _times;

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            Race();
            return result;
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Race();
            return ValueTask.FromResult(result);
        }

        private void Race()
        {
            if (_times >= maxTimes) return;
            _times++;
            using var other = host.CreateDbContext();
            var order = other.Orders.Include(o => o.Items).ThenInclude(i => i.AddOns).Single(o => o.Id == orderId);
            change(order);
            other.SaveChanges();
        }
    }

    private static void AddPendingItemAndRetotal(Order order)
    {
        order.Items.Add(Item());
        order.TotalAmount = order.Items.Sum(i => i.Subtotal);
    }

    private static AddOrderItemsCommand TwoSimpleItems() => new([new AddOrderItemCommand(SimpleItemId, 2)]);

    [Fact]
    public async Task Checkout_ConcurrentAddItems_BlockedAndOrderStaysOpen()
    {
        // 結帳視窗開著時另一台裝置加點：若照舊版本結帳，新品項會變成沒收到錢（v43.3）
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(isPrinted: true));
        var controller = _host.CreateController(new RacingChangeInterceptor(_host, orderId, AddPendingItemAndRetotal));

        var result = await controller.Checkout(orderId, receivedAmount: 100m, expectedTotal: 100m);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Details", redirect.ActionName);
        Assert.Equal(ConflictMessage, controller.TempData["Error"]);
        Assert.Null(controller.TempData["Success"]);
        var saved = _host.LoadOrder(orderId);
        Assert.Equal(OrderStatus.Open, saved.Status);
        Assert.Null(saved.CompletedAt);
        Assert.Equal(200m, saved.TotalAmount);
        Assert.Equal(2, saved.Items.Count);
    }

    [Fact]
    public async Task Void_ConcurrentRemoveItem_Blocked()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(isPrinted: true), Item());
        var controller = _host.CreateController(new RacingChangeInterceptor(_host, orderId, o => o.TotalAmount = 100m));

        var result = await controller.Void(orderId, new VoidOrderCommand("客人離開"));

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(ConflictMessage, controller.TempData["Error"]);
        Assert.Null(controller.TempData["Success"]);
        var saved = _host.LoadOrder(orderId);
        Assert.Equal(OrderStatus.Open, saved.Status);
        Assert.Null(saved.VoidReason);
        Assert.Equal(2, saved.Items.Count);
    }

    [Fact]
    public async Task AddItems_ConcurrentChange_RetriesOnceAndSavesOnce()
    {
        // 加點只是加品項，不會因為另一台剛出單就失去意義，衝突時自動重讀重做一次（v43.3，使用者核准）
        var orderId = _host.SeedOrder(OrderStatus.Open, Item());
        var controller = _host.CreateController(new RacingChangeInterceptor(_host, orderId,
            o => o.Items.ToList().ForEach(i => i.IsPrinted = true), maxTimes: 1));

        var result = await controller.AddItems(orderId, TwoSimpleItems());

        Assert.IsType<RedirectToActionResult>(result);
        Assert.NotNull(controller.TempData["Success"]);
        Assert.Null(controller.TempData["Error"]);
        var saved = _host.LoadOrder(orderId);
        Assert.Equal(2, saved.Items.Count);
        Assert.Single(saved.Items, i => i.Quantity == 2 && !i.IsPrinted);
        Assert.Single(saved.Items, i => i.Quantity == 1 && i.IsPrinted);
        Assert.Equal(300m, saved.TotalAmount);
    }

    [Fact]
    public async Task AddItems_ConflictsTwice_ShowsConflictWithoutSaving()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item());
        var controller = _host.CreateController(new RacingChangeInterceptor(_host, orderId, o => o.TableNumber += "x"));

        var result = await controller.AddItems(orderId, TwoSimpleItems());

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(ConflictMessage, controller.TempData["Error"]);
        Assert.Null(controller.TempData["Success"]);
        Assert.Null(controller.TempData["AutoPrint"]);
        Assert.Single(_host.LoadOrder(orderId).Items);
    }

    [Fact]
    public async Task MarkPrinted_ConcurrentChange_RetriesOnce()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item());
        var itemId = _host.LoadOrder(orderId).Items.Single().Id;
        var controller = _host.CreateController(new RacingChangeInterceptor(_host, orderId, o => o.TableNumber = "A1", maxTimes: 1));

        var result = await controller.MarkPrinted(orderId, itemId.ToString());

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("已出單。", controller.TempData["Success"]);
        Assert.Equal(true, controller.TempData["AutoCheckout"]);
        var saved = _host.LoadOrder(orderId);
        Assert.True(saved.Items.Single().IsPrinted);
        Assert.Equal("A1", saved.TableNumber);
    }

    [Fact]
    public async Task ChangeChannel_ConcurrentChange_Returns409()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item());
        var controller = _host.CreateController(new RacingChangeInterceptor(_host, orderId, o => o.TotalAmount = 50m));

        var result = await controller.ChangeChannel(orderId, OrderChannel.DineIn);

        var conflict = Assert.IsType<ConflictObjectResult>(result);
        Assert.Equal(ConflictMessage, conflict.Value);
        Assert.Equal(OrderChannel.Takeout, _host.LoadOrder(orderId).Channel);
    }

    [Fact]
    public async Task RemoveItem_ConcurrentChange_Blocked()
    {
        var orderId = _host.SeedOrder(OrderStatus.Open, Item(), Item(quantity: 2));
        var itemId = _host.LoadOrder(orderId).Items.First().Id;
        var controller = _host.CreateController(new RacingChangeInterceptor(_host, orderId, o => o.TotalAmount = 999m));

        var result = await controller.RemoveItem(orderId, itemId);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(ConflictMessage, controller.TempData["Error"]);
        Assert.Null(controller.TempData["Success"]);
        var saved = _host.LoadOrder(orderId);
        Assert.Contains(saved.Items, i => i.Id == itemId);
        Assert.Equal(999m, saved.TotalAmount);
    }

    [Fact]
    public async Task CancelPendingItems_ConcurrentAddItems_BlockedAndOrderKept()
    {
        // 取消會整張刪除；另一台剛加點時不可連同新品項一起刪掉
        var orderId = _host.SeedOrder(OrderStatus.Open, Item());
        var controller = _host.CreateController(new RacingChangeInterceptor(_host, orderId, AddPendingItemAndRetotal));

        var result = await controller.CancelPendingItems(orderId);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Details", redirect.ActionName);
        Assert.Equal(ConflictMessage, controller.TempData["Error"]);
        Assert.Equal(2, _host.LoadOrder(orderId).Items.Count);
    }
}
