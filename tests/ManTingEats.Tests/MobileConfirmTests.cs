using System.Data.Common;
using ManTingEats.Models.Commands;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static ManTingEats.Tests.OrderControllerTestHost;

namespace ManTingEats.Tests;

/// <summary>手機點單確認轉單（v44.1 Task 1.7）：只成功一次、以目前菜單重建、撞號重試時點單不會被留在已確認。</summary>
public sealed class MobileConfirmTests : IDisposable
{
    private readonly OrderControllerTestHost _host = new();
    private const int OtherEmployeeId = 2;

    // 營業日由 OrderCreator 依實際時鐘決定，逾時判斷用傳入的 utcNow；兩者都取現在才一致
    private readonly DateTime _now = DateTime.UtcNow;

    public MobileConfirmTests()
    {
        using var db = _host.CreateDbContext();
        db.Employees.Add(new Employee { Id = OtherEmployeeId, Username = "staff", PasswordHash = "x" });
        db.SaveChanges();
    }

    public void Dispose() => _host.Dispose();

    private MobileOrderConfirmer CreateConfirmer(params IInterceptor[] interceptors)
    {
        var db = _host.CreateDbContext(interceptors);
        return new MobileOrderConfirmer(db, new OrderItemFactory(db), new OrderCreator(db, NullLogger<OrderCreator>.Instance), NullLogger<MobileOrderConfirmer>.Instance);
    }

    private int AddMobileOrder(OrderChannel channel = OrderChannel.DineIn, DateTime? submittedAt = null, DateTime? expiresAt = null,
        int? targetOrderId = null, params MobileOrderItem[] items)
    {
        var at = submittedAt ?? _now.AddMinutes(-2);
        using var db = _host.CreateDbContext();
        var order = new MobileOrder
        {
            Channel = channel,
            Status = MobileOrderStatus.Pending,
            SubmittedAt = at,
            ExpiresAt = expiresAt ?? at + MobileOrderLimits.DineInTimeout,
            BusinessDate = TaipeiTime.BusinessDateOfUtc(at),
            DeviceHash = MobileDevice.Hash("dev1"),
            KeyVersion = 1,
            TargetOrderId = targetOrderId,
        };
        order.Items.AddRange(items.Length > 0 ? items : [MobileItem()]);
        order.TotalAmount = order.Items.Sum(i => (i.UnitPrice + i.AddOns.Sum(a => a.UnitPrice * a.Quantity)) * i.Quantity);
        db.MobileOrders.Add(order);
        db.SaveChanges();
        return order.Id;
    }

    private static MobileOrderItem MobileItem(int menuItemId = SimpleItemId, string name = "酸梅湯", decimal price = 100m, int quantity = 1,
        int? spice = null, string? quickNotes = null, string? customerNote = null, params MobileOrderItemAddOn[] addOns)
    {
        var item = new MobileOrderItem
        {
            MenuItemId = menuItemId, MenuItemName = name, UnitPrice = price, Quantity = quantity,
            SpiceLevel = spice, QuickNotes = quickNotes, CustomerNote = customerNote,
        };
        item.AddOns.AddRange(addOns);
        return item;
    }

    private static MobileOrderItemAddOn Egg(int quantity = 1) =>
        new() { AddOnId = EggAddOnId, AddOnName = "加蛋", UnitPrice = 10m, Quantity = quantity };

    private MobileOrder LoadMobile(int id)
    {
        using var db = _host.CreateDbContext();
        return db.MobileOrders.AsNoTracking().Single(o => o.Id == id);
    }

    private int OrderCount()
    {
        using var db = _host.CreateDbContext();
        return db.Orders.Count();
    }

    [Fact]
    public async Task Confirm_CreatesOrderWithSubmittedAtAndConfirmer()
    {
        var submittedAt = _now.AddMinutes(-3);
        var id = AddMobileOrder(OrderChannel.Takeout, submittedAt, submittedAt + MobileOrderLimits.TakeoutTimeout, null,
            MobileItem(CustomItemId, "爆辣冷麵", 120m, quantity: 2, spice: 5, addOns: Egg(2)),
            MobileItem(quantity: 3));
        // 送出後店長改價：確認時照目前菜單價格（spec §5 第 8 點）
        using (var db = _host.CreateDbContext())
        {
            db.MenuItems.Single(m => m.Id == SimpleItemId).Price = 110m;
            db.SaveChanges();
        }

        var result = await CreateConfirmer().ConfirmAsync(id, OtherEmployeeId, _now);

        Assert.True(result.Success, result.Error);
        var order = _host.LoadOrder(result.OrderId!.Value);
        Assert.Equal(OrderChannel.Takeout, order.Channel);
        Assert.Null(order.TableNumber);
        Assert.Equal(OrderStatus.Open, order.Status);
        Assert.Equal(OtherEmployeeId, order.CreatedByEmployeeId);
        Assert.Equal(submittedAt, order.SubmittedAt);
        Assert.Equal(TaipeiTime.BusinessToday, order.BusinessDate);
        Assert.Equal(1, order.DailyNumber);
        Assert.Equal(2, order.Items.Count);
        var noodle = order.Items.Single(i => i.MenuItemId == CustomItemId);
        Assert.Equal((120m, 2, 5), (noodle.UnitPrice, noodle.Quantity, noodle.SpiceLevel));
        Assert.Equal((EggAddOnId, 10m, 2), (noodle.AddOns.Single().AddOnId, noodle.AddOns.Single().UnitPrice, noodle.AddOns.Single().Quantity));
        Assert.False(noodle.IsPrinted);
        Assert.Equal(110m, order.Items.Single(i => i.MenuItemId == SimpleItemId).UnitPrice);
        Assert.Equal((120m + 20m) * 2 + 110m * 3, order.TotalAmount);

        var mobile = LoadMobile(id);
        Assert.Equal(MobileOrderStatus.Confirmed, mobile.Status);
        Assert.Equal(order.Id, mobile.ResultOrderId);
        Assert.Equal(OtherEmployeeId, mobile.ConfirmedByEmployeeId);
        Assert.Equal(_now, mobile.ConfirmedAt);
    }

    [Theory]
    [InlineData("不要蔥、少飯", "多醬", "不要蔥、少飯；顧客備註：多醬")]
    [InlineData("不要蔥", null, "不要蔥")]
    [InlineData(null, "多醬", "顧客備註：多醬")]
    [InlineData(null, null, null)]
    public async Task Confirm_NoteFormat_QuickNotesAndCustomerNote(string? quickNotes, string? customerNote, string? expected)
    {
        var id = AddMobileOrder(items: MobileItem(quickNotes: quickNotes, customerNote: customerNote));

        var result = await CreateConfirmer().ConfirmAsync(id, EmployeeId, _now);

        Assert.True(result.Success, result.Error);
        Assert.Equal(expected, _host.LoadOrder(result.OrderId!.Value).Items.Single().Note);
    }

    [Fact]
    public async Task Confirm_Twice_CreatesOneOrder()
    {
        var id = AddMobileOrder();

        var first = await CreateConfirmer().ConfirmAsync(id, EmployeeId, _now);
        var second = await CreateConfirmer().ConfirmAsync(id, OtherEmployeeId, _now);

        Assert.True(first.Success, first.Error);
        Assert.Equal((false, (int?)null, "這張點單已被處理"), (second.Success, second.OrderId, second.Error));
        Assert.Equal(1, OrderCount());
        Assert.Equal(EmployeeId, LoadMobile(id).ConfirmedByEmployeeId);
    }

    /// <summary>
    /// 兩台 iPad 同時按：本機讀到「待確認」之後、條件式更新之前，另一台已搶先改成已確認。
    /// 條件式更新影響 0 列，整筆回滾，不會多建一張單。
    /// </summary>
    [Fact]
    public async Task Confirm_RacedByOtherDevice_RollsBackWithoutOrder()
    {
        var id = AddMobileOrder();
        var confirmer = CreateConfirmer(new OtherDeviceConfirmsFirstInterceptor(id));

        var result = await confirmer.ConfirmAsync(id, EmployeeId, _now);

        Assert.Equal((false, "這張點單已被處理"), (result.Success, result.Error));
        Assert.Equal(0, OrderCount());
        Assert.Null(LoadMobile(id).ResultOrderId);
    }

    [Fact]
    public async Task Confirm_ItemDeactivatedAfterSubmit_RejectedAndStaysPending()
    {
        var id = AddMobileOrder(items: [MobileItem(), MobileItem(CustomItemId, "爆辣冷麵", 120m, spice: 2)]);
        using (var db = _host.CreateDbContext())
        {
            db.MenuItems.Single(m => m.Id == CustomItemId).IsActive = false;
            db.SaveChanges();
        }

        var result = await CreateConfirmer().ConfirmAsync(id, EmployeeId, _now);

        Assert.Equal((false, "『爆辣冷麵』已下架或加料已停用，請刪除此單並請客人到櫃台點餐"), (result.Success, result.Error));
        Assert.Equal(MobileOrderStatus.Pending, LoadMobile(id).Status);
        Assert.Equal(0, OrderCount());
    }

    [Fact]
    public async Task Confirm_CategoryDeactivatedAfterSubmit_Rejected()
    {
        var id = AddMobileOrder();
        using (var db = _host.CreateDbContext())
        {
            db.MenuCategories.Single(c => c.Id == CategoryId).IsActive = false;
            db.SaveChanges();
        }

        var result = await CreateConfirmer().ConfirmAsync(id, EmployeeId, _now);

        Assert.Equal("『酸梅湯』已下架或加料已停用，請刪除此單並請客人到櫃台點餐", result.Error);
        Assert.Equal(MobileOrderStatus.Pending, LoadMobile(id).Status);
        Assert.Equal(0, OrderCount());
    }

    [Fact]
    public async Task Confirm_AddOnDeactivatedAfterSubmit_Rejected()
    {
        var id = AddMobileOrder(items: MobileItem(CustomItemId, "爆辣冷麵", 120m, spice: 2, addOns: Egg()));
        using (var db = _host.CreateDbContext())
        {
            db.AddOns.Single(a => a.Id == EggAddOnId).IsActive = false;
            db.SaveChanges();
        }

        var result = await CreateConfirmer().ConfirmAsync(id, EmployeeId, _now);

        Assert.Equal("『爆辣冷麵』已下架或加料已停用，請刪除此單並請客人到櫃台點餐", result.Error);
        Assert.Equal(MobileOrderStatus.Pending, LoadMobile(id).Status);
    }

    // ── v47 限內用 ──

    private void SetDineInOnly(params int[] ids)
    {
        using var db = _host.CreateDbContext();
        foreach (var m in db.MenuItems.Where(m => ids.Contains(m.Id))) m.DineInOnly = true;
        db.SaveChanges();
    }

    [Fact]
    public async Task Confirm_TakeoutItemBecameDineInOnly_RejectedStaysPending()
    {
        // 顧客送出外帶點單後，店長才把品項改成限內用：確認時依當下菜單重驗，比照下架請客人到櫃台
        var id = AddMobileOrder(OrderChannel.Takeout, items: [MobileItem(), MobileItem(CustomItemId, "爆辣冷麵", 120m, spice: 2)]);
        SetDineInOnly(CustomItemId);

        var result = await CreateConfirmer().ConfirmAsync(id, EmployeeId, _now);

        Assert.Equal((false, "「爆辣冷麵」已改為限內用，請刪除此單並請客人到櫃台點餐"), (result.Success, result.Error));
        Assert.Equal(MobileOrderStatus.Pending, LoadMobile(id).Status);
        Assert.Equal(0, OrderCount());
    }

    [Fact]
    public async Task Confirm_DineInWithDineInOnly_Allowed()
    {
        var id = AddMobileOrder(OrderChannel.DineIn);
        SetDineInOnly(SimpleItemId);

        var result = await CreateConfirmer().ConfirmAsync(id, EmployeeId, _now);

        Assert.True(result.Success, result.Error);
    }

    [Fact]
    public async Task Confirm_DeactivatedAndDineInOnly_DeactivatedMessageFirst()
    {
        // 兩者都要刪單請客人到櫃台；下架是更根本的原因（內用也點不到），沿用既有下架訊息
        var id = AddMobileOrder(OrderChannel.Takeout, items: [MobileItem(), MobileItem(CustomItemId, "爆辣冷麵", 120m, spice: 2)]);
        SetDineInOnly(SimpleItemId);
        using (var db = _host.CreateDbContext())
        {
            db.MenuItems.Single(m => m.Id == CustomItemId).IsActive = false;
            db.SaveChanges();
        }

        var result = await CreateConfirmer().ConfirmAsync(id, EmployeeId, _now);

        Assert.Equal("『爆辣冷麵』已下架或加料已停用，請刪除此單並請客人到櫃台點餐", result.Error);
        Assert.Equal(MobileOrderStatus.Pending, LoadMobile(id).Status);
    }

    [Fact]
    public async Task ConfirmAsNew_DineInOnly_Allowed()
    {
        // 改開新單一律內用；點單通路即使是外帶（理論上加點送出時已強制內用），也不檢查限內用
        var targetId = _host.SeedOrder(OrderStatus.Completed, Item(isPrinted: true));
        var id = AddMobileOrder(OrderChannel.Takeout, targetOrderId: targetId);
        SetDineInOnly(SimpleItemId);

        var result = await CreateConfirmer().ConfirmAsNewAsync(id, EmployeeId, _now);

        Assert.True(result.Success, result.Error);
        Assert.Equal(OrderChannel.DineIn, _host.LoadOrder(result.OrderId!.Value).Channel);
    }

    [Fact]
    public async Task Confirm_StatusExpired_SaysExpiredNotHandled()
    {
        // 佇列輪詢已把逾時單改成 Expired，店員再按確認：要看到「已逾時」
        var id = AddMobileOrder();
        await using (var db = _host.CreateDbContext())
            await db.MobileOrders.Where(o => o.Id == id).ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, MobileOrderStatus.Expired));

        var result = await CreateConfirmer().ConfirmAsync(id, EmployeeId, _now);

        Assert.Equal((false, "這張點單已逾時"), (result.Success, result.Error));
        Assert.Equal(0, OrderCount());
    }

    [Fact]
    public async Task Confirm_Expired_Rejected()
    {
        var submittedAt = _now.AddMinutes(-11);
        var id = AddMobileOrder(submittedAt: submittedAt, expiresAt: submittedAt + MobileOrderLimits.DineInTimeout);

        var result = await CreateConfirmer().ConfirmAsync(id, EmployeeId, _now);

        Assert.Equal((false, "這張點單已逾時"), (result.Success, result.Error));
        Assert.Equal(0, OrderCount());
        Assert.Null(LoadMobile(id).ResultOrderId);
    }

    [Fact]
    public async Task Confirm_TotalOverLimitAtCurrentPrice_Rejected()
    {
        var id = AddMobileOrder(items: MobileItem(quantity: 30));
        using (var db = _host.CreateDbContext())
        {
            db.MenuItems.Single(m => m.Id == SimpleItemId).Price = 5000m;
            db.SaveChanges();
        }

        var result = await CreateConfirmer().ConfirmAsync(id, EmployeeId, _now);

        Assert.False(result.Success);
        Assert.Contains("100,000", result.Error);
        Assert.Equal(MobileOrderStatus.Pending, LoadMobile(id).Status);
        Assert.Equal(0, OrderCount());
    }

    /// <summary>
    /// 本機讀到「待確認」之後、條件式更新之前，佇列輪詢剛好把它清成逾時：條件式更新輸掉，要說「已逾時」而不是「已被處理」。
    /// （v44.1 遺留：這個分支原本沒有專屬測試）
    /// </summary>
    [Fact]
    public async Task Confirm_RacedByExpiry_SaysExpired()
    {
        var id = AddMobileOrder();
        var confirmer = CreateConfirmer(new StatusChangedBeforeTransactionInterceptor(id, MobileOrderStatus.Expired));

        var result = await confirmer.ConfirmAsync(id, EmployeeId, _now);

        Assert.Equal((false, "這張點單已逾時"), (result.Success, result.Error));
        Assert.Equal(0, OrderCount());
        var mobile = LoadMobile(id);
        Assert.Equal((MobileOrderStatus.Expired, (int?)null), (mobile.Status, mobile.ResultOrderId));
    }

    [Fact]
    public async Task Confirm_DailyNumberCollision_Retries()
    {
        var id = AddMobileOrder();
        var interceptor = new ConflictingInsertInterceptor(_host, maxTimes: 1);

        var result = await CreateConfirmer(interceptor).ConfirmAsync(id, EmployeeId, _now);

        Assert.True(result.Success, result.Error);
        Assert.Equal(2, interceptor.Saves);
        var mobile = LoadMobile(id);
        Assert.Equal((MobileOrderStatus.Confirmed, result.OrderId), (mobile.Status, mobile.ResultOrderId));
        Assert.Single(_host.LoadOrder(result.OrderId!.Value).Items);
    }

    [Fact]
    public async Task Confirm_CollidesEveryAttempt_FailsAndStaysPending()
    {
        var id = AddMobileOrder();

        var result = await CreateConfirmer(new ConflictingInsertInterceptor(_host, maxTimes: 99)).ConfirmAsync(id, EmployeeId, _now);

        Assert.Equal((false, "確認失敗，請再按一次"), (result.Success, result.Error));
        // 每輪的條件式更新都隨撞號回滾：點單不會被留在「已確認」卻沒有訂單
        var mobile = LoadMobile(id);
        Assert.Equal((MobileOrderStatus.Pending, (int?)null, (int?)null), (mobile.Status, mobile.ResultOrderId, mobile.ConfirmedByEmployeeId));
        Assert.Equal(0, OrderCount());
    }

    /// <summary>
    /// v44.3 Task 3.0：手機確認不自動出單，店員在訂單頁按「取消訂單」會刪除整張單；
    /// 點單的 ResultOrderId 外鍵為 Restrict，原本存檔失敗進錯誤頁。取消後點單改為店家刪除、放掉外鍵。
    /// </summary>
    [Fact]
    public async Task Cancel_OrderFromMobile_MarksMobileOrderStoreDeleted()
    {
        var id = AddMobileOrder();
        var confirmed = await CreateConfirmer().ConfirmAsync(id, OtherEmployeeId, _now);
        Assert.True(confirmed.Success, confirmed.Error);

        var result = await _host.CreateController().CancelPendingItems(confirmed.OrderId!.Value);

        Assert.Equal("Index", Assert.IsType<Microsoft.AspNetCore.Mvc.RedirectToActionResult>(result).ActionName);
        Assert.Equal(0, OrderCount());
        var mobile = LoadMobile(id);
        Assert.Equal((MobileOrderStatus.StoreDeleted, (int?)null, (int?)EmployeeId),
            (mobile.Status, mobile.ResultOrderId, mobile.DeletedByEmployeeId));
    }

    /// <summary>待確認的加點指向這張單：取消後加點也改為店家刪除；已非待確認的（逾時）只放掉外鍵，狀態不動。</summary>
    [Fact]
    public async Task Cancel_OrderWithPendingAddOnTarget_RejectsAddOn()
    {
        var orderId = _host.SeedOrder();
        var addOnId = AddMobileOrder(targetOrderId: orderId);
        var expiredId = AddMobileOrder(targetOrderId: orderId);
        await using (var db = _host.CreateDbContext())
            await db.MobileOrders.Where(o => o.Id == expiredId).ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, MobileOrderStatus.Expired));

        var result = await _host.CreateController().CancelPendingItems(orderId);

        Assert.Equal("Index", Assert.IsType<Microsoft.AspNetCore.Mvc.RedirectToActionResult>(result).ActionName);
        Assert.Equal(0, OrderCount());
        var addOn = LoadMobile(addOnId);
        Assert.Equal((MobileOrderStatus.StoreDeleted, (int?)null, (int?)EmployeeId),
            (addOn.Status, addOn.TargetOrderId, addOn.DeletedByEmployeeId));
        var expired = LoadMobile(expiredId);
        Assert.Equal((MobileOrderStatus.Expired, (int?)null, (int?)null),
            (expired.Status, expired.TargetOrderId, expired.DeletedByEmployeeId));
    }

    /// <summary>
    /// 沿用 v43.3 的撞號模擬：存檔前用另一個 DbContext 插入同號訂單。確認轉單的每次嘗試包在交易內，
    /// SQLite 同一條連線不能開巢狀交易，所以插隊的寫入加入同一個交易；撞號回滾時它也一併消失，下一輪取到的單號仍會成功。
    /// </summary>
    private sealed class ConflictingInsertInterceptor(OrderControllerTestHost host, int maxTimes) : SaveChangesInterceptor
    {
        public int Saves { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var context = eventData.Context!;
            var pending = context.ChangeTracker.Entries<Order>().FirstOrDefault(e => e.State == EntityState.Added);
            if (pending is null) return ValueTask.FromResult(result);
            Saves++;
            if (Saves > maxTimes) return ValueTask.FromResult(result);
            using var other = host.CreateDbContext();
            if (context.Database.CurrentTransaction is { } tx)
            {
                other.Database.UseTransaction(tx.GetDbTransaction());
            }
            other.Orders.Add(new Order
            {
                Channel = OrderChannel.Takeout,
                BusinessDate = pending.Entity.BusinessDate,
                DailyNumber = pending.Entity.DailyNumber,
                CreatedByEmployeeId = EmployeeId
            });
            other.SaveChanges();
            return ValueTask.FromResult(result);
        }
    }

    /// <summary>在本機的條件式更新送出前，先在同一交易內把點單改成已確認，模擬另一台 iPad 搶先確認。</summary>
    private sealed class OtherDeviceConfirmsFirstInterceptor(int mobileOrderId) : DbCommandInterceptor
    {
        private bool _done;

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!_done && command.CommandText.Contains("UPDATE") && command.CommandText.Contains("MobileOrders"))
            {
                _done = true;
                await using var cmd = command.Connection!.CreateCommand();
                cmd.Transaction = command.Transaction;
                cmd.CommandText = $"UPDATE MobileOrders SET Status = {(int)MobileOrderStatus.Confirmed} WHERE Id = {mobileOrderId}";
                await cmd.ExecuteNonQueryAsync(cancellationToken);
            }
            return result;
        }
    }

    /// <summary>
    /// 本機讀到「待確認」之後、開交易之前，另一方（佇列輪詢清逾時）已把點單改掉並提交。
    /// 在交易開始前寫入，才不會跟著本機交易回滾，回滾後重查的狀態才是真的。
    /// </summary>
    private sealed class StatusChangedBeforeTransactionInterceptor(int mobileOrderId, MobileOrderStatus status) : DbTransactionInterceptor
    {
        private bool _done;

        public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default)
        {
            if (!_done)
            {
                _done = true;
                await using var cmd = connection.CreateCommand();
                cmd.CommandText = $"UPDATE MobileOrders SET Status = {(int)status} WHERE Id = {mobileOrderId}";
                await cmd.ExecuteNonQueryAsync(cancellationToken);
            }
            return result;
        }
    }
}
