using System.Security.Claims;
using ManTingEats.Controllers;
using ManTingEats.Models;
using ManTingEats.Models.Commands;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static ManTingEats.Tests.OrderControllerTestHost;

namespace ManTingEats.Tests;

/// <summary>手機加點與打包加點（v44.2 Task 2.1）：只能加到同一支手機確認過、內用未結帳的單；確認時併入原單、同單號。</summary>
public sealed class MobileAddOnOrderTests : IDisposable
{
    private readonly OrderControllerTestHost _host = new();
    private readonly IDataProtectionProvider _dp = new EphemeralDataProtectionProvider();

    // 確認轉單的逾時判斷用傳入的 utcNow；與 MobileConfirmTests 一樣取現在
    private readonly DateTime _now = DateTime.UtcNow;

    // 顧客端（送出、加點頁）用固定時間：台北 2026-12-08 18:00 = UTC 10:00，受理中
    private static readonly DateTime EveningUtc = new(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime NextBusinessDayUtc = new(2026, 12, 8, 22, 0, 0, DateTimeKind.Utc);

    public MobileAddOnOrderTests()
    {
        using var db = _host.CreateDbContext();
        var settings = new MobileOrderSettings(db, new EphemeralDataProtectionProvider());
        settings.RotateKeyAsync().GetAwaiter().GetResult();
        settings.StartAcceptingAsync(EveningUtc).GetAwaiter().GetResult();
    }

    public void Dispose() => _host.Dispose();

    private sealed class FixedTime(DateTime utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utc, TimeSpan.Zero);
    }

    private sealed class TestEnv : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "t";
        public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } = null!;
        public string WebRootPath { get; set; } = "";
        public string EnvironmentName { get; set; } = "Production";
        public string ContentRootPath { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    private MobileController CreateController(string deviceId = "dev1")
    {
        var time = new FixedTime(EveningUtc);
        var device = new MobileDevice(_dp, time);
        var cookie = device.Protect(new MobileDeviceTicket(deviceId, 1, NextBusinessDayUtc));
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) };
        http.Request.Headers.Cookie = $"{MobileDevice.CookieName}={Uri.EscapeDataString(cookie)}";
        var db = _host.CreateDbContext();
        return new MobileController(new MobileOrderSettings(db, new EphemeralDataProtectionProvider()), device, time, new TestEnv(), new MobileOrderBuilder(db), db)
        {
            ControllerContext = new ControllerContext { HttpContext = http }
        };
    }

    private MobileOrderConfirmer CreateConfirmer(params IInterceptor[] interceptors)
    {
        var db = _host.CreateDbContext(interceptors);
        return new MobileOrderConfirmer(db, new OrderItemFactory(db), new OrderCreator(db, NullLogger<OrderCreator>.Instance), NullLogger<MobileOrderConfirmer>.Instance);
    }

    /// <summary>原單：店員已確認、由 deviceId 這支手機送出的手機點單轉成的正式訂單。</summary>
    private int SeedTargetOrder(OrderChannel channel = OrderChannel.DineIn, OrderStatus status = OrderStatus.Open,
        string deviceId = "dev1", params OrderItem[] items)
    {
        var orderId = _host.SeedOrder(status, items.Length > 0 ? items : [Item(isPrinted: true)]);
        using var db = _host.CreateDbContext();
        db.Orders.Single(o => o.Id == orderId).Channel = channel;
        db.MobileOrders.Add(new MobileOrder
        {
            Channel = channel, Status = MobileOrderStatus.Confirmed, SubmittedAt = _now.AddMinutes(-30),
            ExpiresAt = _now.AddMinutes(-20), BusinessDate = TaipeiTime.BusinessDateOfUtc(_now), DeviceHash = MobileDevice.Hash(deviceId),
            KeyVersion = 1, ResultOrderId = orderId, ConfirmedByEmployeeId = EmployeeId, ConfirmedAt = _now.AddMinutes(-29),
            TotalAmount = 100m,
        });
        db.SaveChanges();
        return orderId;
    }

    /// <summary>待確認的加點單（送出時已通過驗證的狀態）。</summary>
    private int AddAddOnOrder(int targetOrderId, bool isPackaging = false, params MobileOrderItem[] items)
    {
        using var db = _host.CreateDbContext();
        var order = new MobileOrder
        {
            Channel = OrderChannel.DineIn, Status = MobileOrderStatus.Pending, SubmittedAt = _now.AddMinutes(-2),
            ExpiresAt = _now.AddMinutes(8), BusinessDate = TaipeiTime.BusinessDateOfUtc(_now), DeviceHash = MobileDevice.Hash("dev1"),
            KeyVersion = 1, TargetOrderId = targetOrderId, IsPackaging = isPackaging,
        };
        order.Items.AddRange(items.Length > 0 ? items : [MobileItem()]);
        order.TotalAmount = order.Items.Sum(i => (i.UnitPrice + i.AddOns.Sum(a => a.UnitPrice * a.Quantity)) * i.Quantity);
        db.MobileOrders.Add(order);
        db.SaveChanges();
        return order.Id;
    }

    private static MobileOrderItem MobileItem(int menuItemId = SimpleItemId, string name = "酸梅湯", decimal price = 100m, int quantity = 1,
        string? quickNotes = null, string? customerNote = null) =>
        new() { MenuItemId = menuItemId, MenuItemName = name, UnitPrice = price, Quantity = quantity, QuickNotes = quickNotes, CustomerNote = customerNote };

    private MobileOrder LoadMobile(int id)
    {
        using var db = _host.CreateDbContext();
        return db.MobileOrders.AsNoTracking().Single(o => o.Id == id);
    }

    private static MobileSubmitCommand AddOnCmd(int? targetOrderId, OrderChannel channel = OrderChannel.DineIn, bool isPackaging = false) =>
        new(channel, [new MobileSubmitItem(SimpleItemId, 2, null, null, null, null)], targetOrderId, isPackaging);

    private static string? Error(IActionResult r) => Assert.IsType<ViewResult>(r).Model is MobileMenuViewModel m ? m.Error : null;

    // ── 確認併單 ──

    [Fact]
    public async Task AddOn_MergesIntoSameOrder_SameDailyNumber()
    {
        var targetId = SeedTargetOrder();
        var before = _host.LoadOrder(targetId);
        var id = AddAddOnOrder(targetId, items: MobileItem(CustomItemId, "爆辣冷麵", 120m, quantity: 2));

        var result = await CreateConfirmer().ConfirmAsync(id, EmployeeId, _now);

        Assert.True(result.Success, result.Error);
        Assert.Equal(targetId, result.OrderId);
        var order = _host.LoadOrder(targetId);
        Assert.Equal(before.DailyNumber, order.DailyNumber);
        Assert.Equal(2, order.Items.Count);
        var added = order.Items.Single(i => i.MenuItemId == CustomItemId);
        Assert.Equal((120m, 2, false), (added.UnitPrice, added.Quantity, added.IsPrinted));
        Assert.Equal(100m + 240m, order.TotalAmount);
        Assert.Equal(OrderStatus.Open, order.Status);
        using (var db = _host.CreateDbContext())
            Assert.Equal(1, db.Orders.Count());
        var mobile = LoadMobile(id);
        Assert.Equal((MobileOrderStatus.Confirmed, (int?)targetId, (int?)EmployeeId), (mobile.Status, mobile.ResultOrderId, mobile.ConfirmedByEmployeeId));
    }

    [Theory]
    [InlineData(true, "不要蔥", null, "不要蔥；打包")]
    [InlineData(true, null, "多醬", "顧客備註：多醬；打包")]
    [InlineData(true, null, null, "打包")]
    [InlineData(false, "不要蔥", null, "不要蔥")]
    public async Task AddOn_PackagingAddsNote(bool isPackaging, string? quickNotes, string? customerNote, string expected)
    {
        var targetId = SeedTargetOrder();
        var id = AddAddOnOrder(targetId, isPackaging, MobileItem(quickNotes: quickNotes, customerNote: customerNote));

        var result = await CreateConfirmer().ConfirmAsync(id, EmployeeId, _now);

        Assert.True(result.Success, result.Error);
        Assert.Equal(expected, _host.LoadOrder(targetId).Items.Single(i => !i.IsPrinted).Note);
    }

    [Fact]
    public async Task AddOn_ConcurrentEdit_RetriesThenBlocks()
    {
        var targetId = SeedTargetOrder();
        var id = AddAddOnOrder(targetId);
        var race = new RacingEditInterceptor(_host, targetId);

        var result = await CreateConfirmer(race).ConfirmAsync(id, EmployeeId, _now);

        // 重讀重做一次，第二次仍衝突才放棄；點單維持待確認、原單不會被併入一半
        Assert.Equal(2, race.Times);
        Assert.Equal((false, "訂單剛被其他裝置修改，請重新整理後再操作。"), (result.Success, result.Error));
        var mobile = LoadMobile(id);
        Assert.Equal((MobileOrderStatus.Pending, (int?)null, (int?)null), (mobile.Status, mobile.ResultOrderId, mobile.ConfirmedByEmployeeId));
        var order = _host.LoadOrder(targetId);
        Assert.Single(order.Items);
        Assert.Equal(100m, order.TotalAmount);
    }

    [Fact]
    public async Task AddOn_ConcurrentEditOnce_RetriesAndMerges()
    {
        var targetId = SeedTargetOrder();
        var id = AddAddOnOrder(targetId);
        var race = new RacingEditInterceptor(_host, targetId, maxTimes: 1);

        var result = await CreateConfirmer(race).ConfirmAsync(id, EmployeeId, _now);

        Assert.True(result.Success, result.Error);
        Assert.Equal(targetId, result.OrderId);
        var order = _host.LoadOrder(targetId);
        Assert.Equal(2, order.Items.Count);
        // 重試是重讀原單後重新計價：原單 $100 ＋ 加點 $100，不可把第一次失敗的那批重複算進去
        Assert.Equal(100m + 100m, order.TotalAmount);
        var mobile = LoadMobile(id);
        Assert.Equal((MobileOrderStatus.Confirmed, (int?)targetId), (mobile.Status, mobile.ResultOrderId));
    }

    [Theory]
    [InlineData(OrderChannel.Takeout, OrderStatus.Open)]
    [InlineData(OrderChannel.DineIn, OrderStatus.Completed)]
    [InlineData(OrderChannel.DineIn, OrderStatus.Voided)]
    public async Task AddOn_TargetTakeout_Rejected(OrderChannel channel, OrderStatus status)
    {
        // 原單在送出到確認之間被結帳、作廢（或資料異常是外帶）：不可併入，點單維持待確認，留給「改開新單」（v44.2 Task 2.2）
        var targetId = SeedTargetOrder(channel, status);
        var id = AddAddOnOrder(targetId);

        var result = await CreateConfirmer().ConfirmAsync(id, EmployeeId, _now);

        Assert.Equal((false, MobileOrderConfirmer.TargetClosedMessage, true), (result.Success, result.Error, result.TargetClosed));
        Assert.Equal(MobileOrderStatus.Pending, LoadMobile(id).Status);
        Assert.Single(_host.LoadOrder(targetId).Items);
    }

    [Fact]
    public async Task AddOn_PendingItemsIncludeOriginal_OverLimitRejected()
    {
        // 待出單上限要把原單還沒出單的品項算進去（與店員加點一致）
        var existing = Enumerable.Range(0, OrderLimits.MaxPendingItems).Select(_ => Item()).ToArray();
        var targetId = SeedTargetOrder(items: existing);
        var id = AddAddOnOrder(targetId);

        var result = await CreateConfirmer().ConfirmAsync(id, EmployeeId, _now);

        Assert.False(result.Success);
        Assert.False(result.TargetClosed);
        Assert.Contains($"待出單最多 {OrderLimits.MaxPendingItems} 種品項", result.Error);
        Assert.Equal(MobileOrderStatus.Pending, LoadMobile(id).Status);
        Assert.Equal(OrderLimits.MaxPendingItems, _host.LoadOrder(targetId).Items.Count);
    }

    [Fact]
    public async Task AddOn_ConfirmTwice_MergesOnce()
    {
        var targetId = SeedTargetOrder();
        var id = AddAddOnOrder(targetId);

        var first = await CreateConfirmer().ConfirmAsync(id, EmployeeId, _now);
        var second = await CreateConfirmer().ConfirmAsync(id, EmployeeId, _now);

        Assert.True(first.Success, first.Error);
        Assert.Equal((false, MobileOrderConfirmer.AlreadyHandledMessage), (second.Success, second.Error));
        Assert.Equal(2, _host.LoadOrder(targetId).Items.Count);
    }

    // ── 送出加點（伺服器驗證目標單） ──

    [Fact]
    public async Task AddOn_TargetOfOtherDevice_Rejected()
    {
        var targetId = SeedTargetOrder(deviceId: "dev2");

        var r = await CreateController("dev1").Submit(AddOnCmd(targetId));

        Assert.Equal(MobileOrderBuilder.AddOnNotAllowedMessage, Error(r));
        await using var db = _host.CreateDbContext();
        Assert.Equal(0, await db.MobileOrders.CountAsync(o => o.Status == MobileOrderStatus.Pending));
    }

    [Fact]
    public async Task AddOn_Submit_TargetTakeoutOrPaid_Rejected()
    {
        var takeout = SeedTargetOrder(OrderChannel.Takeout);
        var paid = SeedTargetOrder(OrderChannel.DineIn, OrderStatus.Completed);

        Assert.Equal(MobileOrderBuilder.AddOnNotAllowedMessage, Error(await CreateController().Submit(AddOnCmd(takeout))));
        Assert.Equal(MobileOrderBuilder.AddOnNotAllowedMessage, Error(await CreateController().Submit(AddOnCmd(paid))));
        // 不存在的單號也一樣（不透露是否存在）
        Assert.Equal(MobileOrderBuilder.AddOnNotAllowedMessage, Error(await CreateController().Submit(AddOnCmd(99999))));
    }

    [Fact]
    public async Task AddOn_Submit_ForcedDineIn_KeepsPackaging()
    {
        var targetId = SeedTargetOrder();

        // 加點一律內用：即使表單被改成外帶，也不配取件代碼、以內用逾時計算
        var r = await CreateController().Submit(AddOnCmd(targetId, OrderChannel.Takeout, isPackaging: true));

        Assert.IsType<RedirectToActionResult>(r);
        await using var db = _host.CreateDbContext();
        var o = await db.MobileOrders.SingleAsync(x => x.Status == MobileOrderStatus.Pending);
        Assert.Equal((OrderChannel.DineIn, (int?)targetId, true, (string?)null), (o.Channel, o.TargetOrderId, o.IsPackaging, o.PickupCode));
        Assert.Equal(EveningUtc + MobileOrderLimits.DineInTimeout, o.ExpiresAt);
    }

    [Fact]
    public async Task Submit_NotAddOn_PackagingIgnored()
    {
        var r = await CreateController().Submit(AddOnCmd(null, isPackaging: true));

        Assert.IsType<RedirectToActionResult>(r);
        await using var db = _host.CreateDbContext();
        var o = await db.MobileOrders.SingleAsync();
        Assert.Equal(((int?)null, false), (o.TargetOrderId, o.IsPackaging));
    }

    [Fact]
    public async Task AddOn_CountsTowardDevicePendingLimit()
    {
        var targetId = SeedTargetOrder();
        for (var i = 0; i < MobileOrderLimits.MaxPendingPerDevice; i++)
            Assert.IsType<RedirectToActionResult>(await CreateController().Submit(AddOnCmd(targetId)));

        var r = await CreateController().Submit(AddOnCmd(targetId));

        Assert.Equal(MobileOrderBuilder.TooManyForDeviceMessage, Error(r));
    }

    // ── 加點頁 ──

    [Fact]
    public async Task AddOnPage_OwnOpenDineIn_ShowsAddOnMode()
    {
        var targetId = SeedTargetOrder();
        var dailyNumber = _host.LoadOrder(targetId).DailyNumber;

        var r = await CreateController().AddOn(targetId);

        var model = Assert.IsType<MobileMenuViewModel>(Assert.IsType<ViewResult>(r).Model);
        Assert.Equal((targetId, dailyNumber), (model.AddOnTargetOrderId, model.AddOnDailyNumber));
        Assert.Null(model.Error);
        // 「回到我的單」回狀態頁要用手機點單 Id，不是訂單 Id
        Assert.Equal(MobileIdOf(targetId), model.AddOnReturnMobileOrderId);
    }

    [Fact]
    public async Task AddOnPage_AfterPreviousAddOn_ReturnsToOriginalStatusPage()
    {
        // 已加點過一次：同一張訂單有兩張手機點單，「回到我的單」回最早那張（原本的狀態頁）
        var targetId = SeedTargetOrder();
        var originalId = MobileIdOf(targetId);
        var addOnId = AddAddOnOrder(targetId);
        Assert.True((await CreateConfirmer().ConfirmAsync(addOnId, EmployeeId, _now)).Success);

        var r = await CreateController().AddOn(targetId);

        var model = Assert.IsType<MobileMenuViewModel>(Assert.IsType<ViewResult>(r).Model);
        Assert.Equal(originalId, model.AddOnReturnMobileOrderId);
    }

    [Fact]
    public async Task AddOnPage_OtherDevice_FallsBackToNewOrder()
    {
        var targetId = SeedTargetOrder(deviceId: "dev2");

        var r = await CreateController("dev1").AddOn(targetId);

        var model = Assert.IsType<MobileMenuViewModel>(Assert.IsType<ViewResult>(r).Model);
        Assert.Null(model.AddOnTargetOrderId);
        Assert.Equal(MobileOrderBuilder.AddOnNotAllowedMessage, model.Error);
    }

    [Fact]
    public async Task Queue_AddOnCard_HasTargetDailyNumber()
    {
        var targetId = SeedTargetOrder();
        AddAddOnOrder(targetId, isPackaging: true);
        await using var db = _host.CreateDbContext();

        var result = await new ManTingEats.ViewComponents.MobileQueueViewComponent(db, new MobileOrderSettings(db, new EphemeralDataProtectionProvider()), new FixedTime(_now)).InvokeAsync();

        var model = Assert.IsType<ManTingEats.ViewComponents.MobileQueueViewModel>(
            Assert.IsType<Microsoft.AspNetCore.Mvc.ViewComponents.ViewViewComponentResult>(result).ViewData!.Model);
        var card = Assert.Single(model.Orders);
        Assert.Equal(_host.LoadOrder(targetId).DailyNumber, card.TargetOrder!.DailyNumber);
        Assert.True(card.IsPackaging);
    }

    [Fact]
    public void AddOnPage_IsGetOnly()
    {
        var method = typeof(MobileController).GetMethod(nameof(MobileController.AddOn))!;
        Assert.NotNull(method.GetCustomAttributes(typeof(HttpGetAttribute), false).SingleOrDefault());
    }

    // ── 原單已結帳：改開新單、再點一單（v44.2 Task 2.2） ──

    private int MobileIdOf(int resultOrderId)
    {
        using var db = _host.CreateDbContext();
        return db.MobileOrders.Where(o => o.ResultOrderId == resultOrderId).Select(o => o.Id).Single();
    }

    private MobileQueueController CreateQueueController()
    {
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, EmployeeId.ToString())], "Test"))
        };
        var db = _host.CreateDbContext();
        return new MobileQueueController(db,
            new MobileOrderConfirmer(db, new OrderItemFactory(db), new OrderCreator(db, NullLogger<OrderCreator>.Instance), NullLogger<MobileOrderConfirmer>.Instance),
            new MobileOrderSettings(db, new EphemeralDataProtectionProvider()), new FixedTime(_now), NullLogger<MobileQueueController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new Microsoft.AspNetCore.Mvc.ViewFeatures.TempDataDictionary(http, new NullTempDataProvider())
        };
    }

    [Fact]
    public async Task ConfirmAsNew_CreatesNewOrderKeepsTarget()
    {
        var targetId = SeedTargetOrder(status: OrderStatus.Completed);
        var target = _host.LoadOrder(targetId);
        var id = AddAddOnOrder(targetId, isPackaging: true, MobileItem(quickNotes: "不要蔥"));

        var result = await CreateConfirmer().ConfirmAsNewAsync(id, EmployeeId, _now);

        Assert.True(result.Success, result.Error);
        Assert.NotEqual(targetId, result.OrderId);
        var created = _host.LoadOrder(result.OrderId!.Value);
        Assert.Equal((OrderChannel.DineIn, OrderStatus.Open), (created.Channel, created.Status));
        Assert.NotEqual(target.DailyNumber, created.DailyNumber);
        // 客人要打包的意圖不變，改開新單照樣帶「打包」
        Assert.Equal("不要蔥；打包", Assert.Single(created.Items).Note);
        Assert.Equal(100m, created.TotalAmount);
        var mobile = LoadMobile(id);
        Assert.Equal((MobileOrderStatus.Confirmed, result.OrderId, (int?)targetId, (int?)EmployeeId),
            (mobile.Status, mobile.ResultOrderId, mobile.TargetOrderId, mobile.ConfirmedByEmployeeId));
        // 原單不動
        var after = _host.LoadOrder(targetId);
        Assert.Equal((OrderStatus.Completed, 1), (after.Status, after.Items.Count));
    }

    [Fact]
    public async Task ConfirmAsNew_TargetStillOpen_Rejected()
    {
        // 原單仍可加點時不准改開新單，避免繞過併單
        var targetId = SeedTargetOrder();
        var id = AddAddOnOrder(targetId);

        var result = await CreateConfirmer().ConfirmAsNewAsync(id, EmployeeId, _now);

        Assert.Equal((false, MobileOrderConfirmer.ConfirmAsNewNotAllowedMessage), (result.Success, result.Error));
        Assert.Equal(MobileOrderStatus.Pending, LoadMobile(id).Status);
        using var db = _host.CreateDbContext();
        Assert.Equal(1, db.Orders.Count());
    }

    [Fact]
    public async Task ConfirmAsNew_NotAddOn_Rejected()
    {
        // 一般點單走「確認並出單」，不接受改開新單
        int id;
        using (var db = _host.CreateDbContext())
        {
            var order = new MobileOrder
            {
                Channel = OrderChannel.DineIn, Status = MobileOrderStatus.Pending, SubmittedAt = _now.AddMinutes(-2),
                ExpiresAt = _now.AddMinutes(8), BusinessDate = TaipeiTime.BusinessDateOfUtc(_now), DeviceHash = MobileDevice.Hash("dev1"),
                KeyVersion = 1, TotalAmount = 100m,
            };
            order.Items.Add(MobileItem());
            db.MobileOrders.Add(order);
            db.SaveChanges();
            id = order.Id;
        }

        var result = await CreateConfirmer().ConfirmAsNewAsync(id, EmployeeId, _now);

        Assert.Equal((false, MobileOrderConfirmer.ConfirmAsNewNotAllowedMessage), (result.Success, result.Error));
        Assert.Equal(MobileOrderStatus.Pending, LoadMobile(id).Status);
    }

    [Fact]
    public async Task ConfirmAsNew_Action_RedirectsToDetailsWithAutoPrint()
    {
        var targetId = SeedTargetOrder(status: OrderStatus.Voided);
        var id = AddAddOnOrder(targetId);
        var controller = CreateQueueController();

        var redirect = Assert.IsType<RedirectToActionResult>(await controller.ConfirmAsNew(id));

        Assert.Equal(("Order", "Details"), (redirect.ControllerName, redirect.ActionName));
        Assert.Equal(LoadMobile(id).ResultOrderId, redirect.RouteValues!["id"]);
        Assert.NotEqual(targetId, redirect.RouteValues!["id"]);
        Assert.Equal(true, controller.TempData["AutoPrint"]);
    }

    [Fact]
    public void ConfirmAsNew_Action_IsPostWithAntiForgery()
    {
        var method = typeof(MobileQueueController).GetMethod(nameof(MobileQueueController.ConfirmAsNew))!;
        Assert.NotNull(method.GetCustomAttributes(typeof(HttpPostAttribute), false).SingleOrDefault());
        Assert.NotNull(method.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false).SingleOrDefault());
    }

    [Fact]
    public async Task Queue_TargetClosed_ShowsConfirmAsNew()
    {
        var paid = AddAddOnOrder(SeedTargetOrder(status: OrderStatus.Completed));
        var voided = AddAddOnOrder(SeedTargetOrder(status: OrderStatus.Voided));
        var open = AddAddOnOrder(SeedTargetOrder());
        await using var db = _host.CreateDbContext();

        var result = await new ManTingEats.ViewComponents.MobileQueueViewComponent(db, new MobileOrderSettings(db, new EphemeralDataProtectionProvider()), new FixedTime(_now)).InvokeAsync();

        var model = Assert.IsType<ManTingEats.ViewComponents.MobileQueueViewModel>(
            Assert.IsType<Microsoft.AspNetCore.Mvc.ViewComponents.ViewViewComponentResult>(result).ViewData!.Model);
        Assert.Equal("原單已結帳", ManTingEats.ViewComponents.MobileQueueViewModel.TargetClosedText(model.Orders.Single(o => o.Id == paid)));
        Assert.Equal("原單已作廢", ManTingEats.ViewComponents.MobileQueueViewModel.TargetClosedText(model.Orders.Single(o => o.Id == voided)));
        Assert.Null(ManTingEats.ViewComponents.MobileQueueViewModel.TargetClosedText(model.Orders.Single(o => o.Id == open)));
    }

    [Fact]
    public async Task State_OriginalPaid_ShowsReorder()
    {
        var paidId = MobileIdOf(SeedTargetOrder(status: OrderStatus.Completed));
        var openId = MobileIdOf(SeedTargetOrder());
        var takeoutId = MobileIdOf(SeedTargetOrder(OrderChannel.Takeout));

        var paid = StateJson(await CreateController().State(paidId));
        var open = StateJson(await CreateController().State(openId));
        var takeout = StateJson(await CreateController().State(takeoutId));

        // 已結帳：顯示「已結帳，謝謝光臨」與「再點一單」，不再輪詢
        Assert.Equal((true, true, false), Flags(paid));
        // 內用未結帳：可加點，持續輪詢等結帳（Ruling 3）
        Assert.Equal((false, false, true), Flags(open));
        // 外帶已確認：直接可再點一單，不必輪詢
        Assert.Equal((false, true, false), Flags(takeout));

        // 狀態頁本身也依同一規則繪製（Status.cshtml 用 MobileOrder.IsPaid／CanReorder／KeepsPolling）
        var page = Assert.IsType<MobileOrder>(Assert.IsType<ViewResult>(await CreateController().Order(paidId)).Model);
        Assert.Equal((true, true, false), (page.IsPaid, page.CanReorder, page.KeepsPolling));
    }

    [Fact]
    public async Task State_AfterConfirmAsNew_ShowsNewOrderNumber()
    {
        var targetId = SeedTargetOrder(status: OrderStatus.Completed);
        var id = AddAddOnOrder(targetId);
        var result = await CreateConfirmer().ConfirmAsNewAsync(id, EmployeeId, _now);
        Assert.True(result.Success, result.Error);

        var s = StateJson(await CreateController().State(id));

        // 改開新單後顯示新單號，是否已結帳也看新單（新單未結帳 → 不顯示再點一單、持續輪詢）
        Assert.Equal(_host.LoadOrder(result.OrderId!.Value).DailyNumber, s.GetProperty("dailyNumber").GetInt32());
        Assert.Equal((false, false, true), Flags(s));
    }

    [Fact]
    public async Task State_OriginalVoided_ShowsReorder()
    {
        // Ruling 7：內用單被店家作廢，客人不能再加點；顯示「此單已由店家取消」與「再點一單」，不說已結帳，停止輪詢
        var id = MobileIdOf(SeedTargetOrder(status: OrderStatus.Voided));

        var s = StateJson(await CreateController().State(id));

        Assert.Equal((false, true, false), Flags(s));
        Assert.True(s.GetProperty("isVoided").GetBoolean());
        var page = Assert.IsType<MobileOrder>(Assert.IsType<ViewResult>(await CreateController().Order(id)).Model);
        Assert.Equal((false, true, true, false), (page.IsPaid, page.IsVoided, page.CanReorder, page.KeepsPolling));
    }

    [Fact]
    public async Task ConfirmAfterConfirmAsNew_AlreadyHandled()
    {
        // 兩台 iPad：一台按「改開新單」成功，另一台還停在舊畫面按「確認並出單」→ 已被處理，不會再建單或併入
        var targetId = SeedTargetOrder(status: OrderStatus.Completed);
        var id = AddAddOnOrder(targetId);

        var asNew = await CreateConfirmer().ConfirmAsNewAsync(id, EmployeeId, _now);
        var again = await CreateConfirmer().ConfirmAsync(id, EmployeeId, _now);

        Assert.True(asNew.Success, asNew.Error);
        Assert.Equal((false, MobileOrderConfirmer.AlreadyHandledMessage), (again.Success, again.Error));
        using var db = _host.CreateDbContext();
        Assert.Equal(2, db.Orders.Count());
        Assert.Equal(asNew.OrderId, LoadMobile(id).ResultOrderId);
    }

    private static System.Text.Json.JsonElement StateJson(IActionResult r) =>
        System.Text.Json.JsonSerializer.SerializeToElement(Assert.IsType<JsonResult>(r).Value,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));

    private static (bool IsPaid, bool CanReorder, bool KeepPolling) Flags(System.Text.Json.JsonElement s) =>
        (s.GetProperty("isPaid").GetBoolean(), s.GetProperty("canReorder").GetBoolean(), s.GetProperty("keepPolling").GetBoolean());

    /// <summary>
    /// 模擬店員在 iPad 同時修改原單（v43.3 並行控制）：確認轉單存檔前，用另一個 DbContext 改原單並存檔，讓手上的版本號過時。
    /// 併單的嘗試包在交易內，SQLite 同一條連線不能開巢狀交易，所以插隊的寫入加入同一個交易（回滾時一併撤銷，不影響驗證重試次數）。
    /// </summary>
    private sealed class RacingEditInterceptor(OrderControllerTestHost host, int orderId, int maxTimes = int.MaxValue) : SaveChangesInterceptor
    {
        public int Times { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Times >= maxTimes) return ValueTask.FromResult(result);
            Times++;
            using var other = host.CreateDbContext();
            if (eventData.Context!.Database.CurrentTransaction is { } tx)
            {
                other.Database.UseTransaction(tx.GetDbTransaction());
            }
            other.Orders.Single(o => o.Id == orderId).TableNumber = "A" + Times;
            other.SaveChanges();
            return ValueTask.FromResult(result);
        }
    }
}
