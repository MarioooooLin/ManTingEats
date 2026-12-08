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
using Xunit;

namespace ManTingEats.Tests;

/// <summary>顧客手機送出點單（v44.1 Task 1.5）：伺服器端驗證、價格重算、取件代碼、逾時與上限。</summary>
public sealed class MobileSubmitTests : IDisposable
{
    private readonly OrderControllerTestHost _host = new();
    private readonly IDataProtectionProvider _dp = new EphemeralDataProtectionProvider();

    // 台北 2026-12-08 18:00 = UTC 10:00（受理時間內）
    private static readonly DateTime EveningUtc = new(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime NextBusinessDayUtc = new(2026, 12, 8, 22, 0, 0, DateTimeKind.Utc);

    private const int DrinkCategoryId = 2;
    private const int InactiveCategoryId = 3;
    private const int DrinkItemId = 10;
    private const int ItemInInactiveCategoryId = 11;
    private const int SharedNoteId = 1;
    private const int DrinkNoteId = 2;
    private const int FoodNoteId = 3;

    public MobileSubmitTests()
    {
        using var db = _host.CreateDbContext();
        db.MenuCategories.AddRange(
            new MenuCategory { Id = DrinkCategoryId, Name = "喝", SortOrder = 1 },
            new MenuCategory { Id = InactiveCategoryId, Name = "停用分類", SortOrder = 2, IsActive = false });
        db.MenuItems.AddRange(
            new MenuItem { Id = DrinkItemId, Name = "冬瓜茶", Price = 40m, CategoryId = DrinkCategoryId },
            new MenuItem { Id = ItemInInactiveCategoryId, Name = "隱藏品", Price = 30m, CategoryId = InactiveCategoryId });
        db.QuickNotes.AddRange(
            new QuickNote { Id = SharedNoteId, Text = "不要蔥", CategoryId = null, SortOrder = 0 },
            new QuickNote { Id = DrinkNoteId, Text = "少冰", CategoryId = DrinkCategoryId, SortOrder = 1 },
            new QuickNote { Id = FoodNoteId, Text = "加辣", CategoryId = OrderControllerTestHost.CategoryId, SortOrder = 2 });
        db.SaveChanges();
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

    private MobileController Create(string deviceId = "dev1", DateTime? now = null)
    {
        var time = new FixedTime(now ?? EveningUtc);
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

    private static MobileSubmitItem Item(int id = OrderControllerTestHost.SimpleItemId, int qty = 1, int? spice = null,
        List<int>? notes = null, string? note = null, List<AddOnSelectionCommand>? addOns = null) =>
        new(id, qty, spice, notes, note, addOns);

    private static MobileSubmitCommand Cmd(OrderChannel ch, params MobileSubmitItem[] items) => new(ch, items.ToList());

    private async Task<IActionResult> Submit(MobileSubmitCommand cmd, string deviceId = "dev1", DateTime? now = null) =>
        await Create(deviceId, now).Submit(cmd);

    private static string? Error(IActionResult r) => Assert.IsType<ViewResult>(r).Model is MobileMenuViewModel m ? m.Error : null;

    private async Task AssertRejectedAsync(IActionResult r, string? contains = null)
    {
        var err = Error(r);
        Assert.False(string.IsNullOrEmpty(err));
        if (contains is not null) Assert.Contains(contains, err);
        await using var db = _host.CreateDbContext();
        Assert.Equal(0, await db.MobileOrders.CountAsync());
    }

    private async Task<MobileOrder> LoadSingleAsync()
    {
        await using var db = _host.CreateDbContext();
        return await db.MobileOrders.Include(o => o.Items).ThenInclude(i => i.AddOns).SingleAsync();
    }

    [Fact]
    public async Task Submit_RedirectCarriesSubmittedFlag()
    {
        // 狀態頁靠這個一次性標記判斷「剛送出」才清購物車；加點返回、輪詢重載的網址不帶標記，購物車不會被清
        var redirect = Assert.IsType<RedirectToActionResult>(await Submit(Cmd(OrderChannel.DineIn, Item())));

        Assert.Equal("Order", redirect.ActionName);
        Assert.Equal(1, redirect.RouteValues!["submitted"]);
    }

    [Fact]
    public async Task Submit_PriceComputedByServer()
    {
        // 命令沒有價格欄位，表單夾帶的 Price 之類欄位不會被綁定；單價與總額完全由菜單與加料重算
        var r = await Submit(Cmd(OrderChannel.DineIn,
            Item(OrderControllerTestHost.CustomItemId, 2, 3, addOns: [new(OrderControllerTestHost.EggAddOnId, 2)]),
            Item(DrinkItemId, 1)));

        var redirect = Assert.IsType<RedirectToActionResult>(r);
        Assert.Equal("Order", redirect.ActionName);
        var order = await LoadSingleAsync();
        Assert.Equal(order.Id, redirect.RouteValues!["id"]);
        // (120 + 10*2) * 2 + 40 = 320
        Assert.Equal(320m, order.TotalAmount);
        var custom = order.Items.Single(i => i.MenuItemId == OrderControllerTestHost.CustomItemId);
        Assert.Equal("爆辣冷麵", custom.MenuItemName);
        Assert.Equal(120m, custom.UnitPrice);
        Assert.Equal(3, custom.SpiceLevel);
        var addOn = Assert.Single(custom.AddOns);
        Assert.Equal("加蛋", addOn.AddOnName);
        Assert.Equal(10m, addOn.UnitPrice);
        Assert.Equal(2, addOn.Quantity);
        Assert.Equal(MobileOrderStatus.Pending, order.Status);
        Assert.Equal(MobileDevice.Hash("dev1"), order.DeviceHash);
        Assert.Equal(1, order.KeyVersion);
        Assert.Equal(EveningUtc, order.SubmittedAt);
        Assert.Equal(new DateTime(2026, 12, 8), order.BusinessDate);
    }

    [Fact]
    public async Task Submit_SpiceDefaultsWhenOmitted()
    {
        await Submit(Cmd(OrderChannel.DineIn, Item(OrderControllerTestHost.CustomItemId)));

        var order = await LoadSingleAsync();
        Assert.Equal(OrderLimits.DefaultSpiceLevel, order.Items.Single().SpiceLevel);
    }

    [Fact]
    public async Task Submit_SpiceOutOfRangeOrOnUnsupportedItem_Rejected()
    {
        await AssertRejectedAsync(await Submit(Cmd(OrderChannel.DineIn,
            Item(OrderControllerTestHost.CustomItemId, spice: 8))));
        await AssertRejectedAsync(await Submit(Cmd(OrderChannel.DineIn,
            Item(OrderControllerTestHost.SimpleItemId, spice: 3))));
    }

    [Fact]
    public async Task Submit_InactiveItemOrCategory_Rejected()
    {
        await AssertRejectedAsync(await Submit(Cmd(OrderChannel.DineIn, Item(OrderControllerTestHost.InactiveItemId))));
        await AssertRejectedAsync(await Submit(Cmd(OrderChannel.DineIn, Item(ItemInInactiveCategoryId))));
        await AssertRejectedAsync(await Submit(Cmd(OrderChannel.DineIn, Item(9999))));
    }

    [Fact]
    public async Task Submit_DuplicateAddOnQuantitiesOverflow_ReturnsValidationError()
    {
        // 單筆都在 1–99 內、但重複合併後超過 99：要回一般驗證錯誤，不可丟例外
        await AssertRejectedAsync(await Submit(Cmd(OrderChannel.DineIn,
            Item(OrderControllerTestHost.CustomItemId, addOns: [new(OrderControllerTestHost.EggAddOnId, 99), new(OrderControllerTestHost.EggAddOnId, 99)]))),
            MobileOrderBuilder.AddOnQuantityMessage);
        // 單筆就超出範圍（int.MaxValue 相加原本會溢位）
        await AssertRejectedAsync(await Submit(Cmd(OrderChannel.DineIn,
            Item(OrderControllerTestHost.CustomItemId, addOns: [new(OrderControllerTestHost.EggAddOnId, int.MaxValue), new(OrderControllerTestHost.EggAddOnId, int.MaxValue)]))),
            MobileOrderBuilder.AddOnQuantityMessage);
    }

    [Fact]
    public async Task Submit_OverMaxOrderTotal_UsesOwnMessage()
    {
        // 單行 (120 + 99 × 10) × 30 份 = $33,300；4 行 = $133,200 > $100,000
        var lines = Enumerable.Range(0, 4).Select(_ => Item(OrderControllerTestHost.CustomItemId, 30,
            addOns: [new(OrderControllerTestHost.EggAddOnId, 99)])).ToArray();

        var r = await Submit(Cmd(OrderChannel.DineIn, lines));

        await AssertRejectedAsync(r, MobileOrderBuilder.AmountTooHighMessage);
        Assert.DoesNotContain("點單較多", Error(r));
    }

    [Fact]
    public async Task Submit_CustomerNote_StripsBidiAndZeroWidthFormatChars()
    {
        // U+202E 由右至左覆寫、U+2066 隔離、U+200B 零寬空白、U+FEFF BOM 都屬 Cf，要移除；一般字與全形字保留
        var r = await Submit(Cmd(OrderChannel.DineIn, Item(note: "‮醬⁦少​一﻿點‬")));

        Assert.IsType<RedirectToActionResult>(r);
        Assert.Equal("醬少一點", (await LoadSingleAsync()).Items.Single().CustomerNote);
    }

    [Fact]
    public async Task Submit_CustomerNoteOnlyFormatChars_TreatedAsEmpty()
    {
        var r = await Submit(Cmd(OrderChannel.DineIn, Item(note: "‮​")));

        Assert.IsType<RedirectToActionResult>(r);
        Assert.Null((await LoadSingleAsync()).Items.Single().CustomerNote);
    }

    [Fact]
    public async Task Submit_AddOnOnUnsupportedItem_Rejected()
    {
        await AssertRejectedAsync(await Submit(Cmd(OrderChannel.DineIn,
            Item(OrderControllerTestHost.SimpleItemId, addOns: [new(OrderControllerTestHost.EggAddOnId, 1)]))));
        // 停用或不存在的加料也擋
        await AssertRejectedAsync(await Submit(Cmd(OrderChannel.DineIn,
            Item(OrderControllerTestHost.CustomItemId, addOns: [new(OrderControllerTestHost.InactiveAddOnId, 1)]))));
        await AssertRejectedAsync(await Submit(Cmd(OrderChannel.DineIn,
            Item(OrderControllerTestHost.CustomItemId, addOns: [new(9999, 1)]))));
    }

    [Fact]
    public async Task Submit_QuickNoteOfOtherCategory_Rejected()
    {
        // 「少冰」只屬於飲料分類，不能套在主餐上
        await AssertRejectedAsync(await Submit(Cmd(OrderChannel.DineIn,
            Item(OrderControllerTestHost.SimpleItemId, notes: [DrinkNoteId]))));
        await AssertRejectedAsync(await Submit(Cmd(OrderChannel.DineIn,
            Item(OrderControllerTestHost.SimpleItemId, notes: [9999]))));
    }

    [Fact]
    public async Task Submit_QuickNotesSharedAndOwnCategory_Accepted()
    {
        await Submit(Cmd(OrderChannel.DineIn,
            Item(OrderControllerTestHost.SimpleItemId, notes: [SharedNoteId, FoodNoteId, FoodNoteId], note: "  醬少一點  ")));

        var item = (await LoadSingleAsync()).Items.Single();
        Assert.Equal("不要蔥、加辣", item.QuickNotes);
        Assert.Equal("醬少一點", item.CustomerNote);
    }

    [Fact]
    public async Task Submit_CustomerNoteOver20_Rejected()
    {
        await AssertRejectedAsync(await Submit(Cmd(OrderChannel.DineIn, Item(note: new string('字', 21)))));

        var ok = await Submit(Cmd(OrderChannel.DineIn, Item(note: new string('字', 20))));
        Assert.IsType<RedirectToActionResult>(ok);
    }

    [Fact]
    public async Task Submit_CombinedNoteTooLong_Rejected()
    {
        // 控制者裁示：快選 + 「；顧客備註：」+ 顧客備註 + 預留「；打包」3 字，合計不得超過 OrderItem.Note 的 100 字
        await using (var db = _host.CreateDbContext())
        {
            for (var i = 0; i < 6; i++)
                db.QuickNotes.Add(new QuickNote { Id = 100 + i, Text = new string((char)('甲' + i), 14), CategoryId = null, SortOrder = 10 + i });
            await db.SaveChangesAsync();
        }
        // 6 × 14 字 + 5 個「、」= 89；加「；顧客備註：」6 字 + 備註 5 字 = 100，再預留 3 字 = 103 > 100
        var ids = Enumerable.Range(100, 6).ToList();
        var r = await Submit(Cmd(OrderChannel.DineIn, Item(notes: ids, note: "不要太鹹吼")));
        await AssertRejectedAsync(r, "備註太長");

        // 只勾快選：89 + 3 = 92 ≤ 100，可以送出
        Assert.IsType<RedirectToActionResult>(await Submit(Cmd(OrderChannel.DineIn, Item(notes: ids))));
    }

    [Fact]
    public async Task Submit_Quantity31_Or21Items_Rejected()
    {
        await AssertRejectedAsync(await Submit(Cmd(OrderChannel.DineIn, Item(qty: 31))));
        await AssertRejectedAsync(await Submit(Cmd(OrderChannel.DineIn, Item(qty: 0))));
        await AssertRejectedAsync(await Submit(Cmd(OrderChannel.DineIn,
            Enumerable.Range(0, 21).Select(_ => Item()).ToArray())));
        await AssertRejectedAsync(await Submit(Cmd(OrderChannel.DineIn)));

        // 邊界：30 份、20 項可以
        Assert.IsType<RedirectToActionResult>(await Submit(Cmd(OrderChannel.DineIn, Item(qty: 30))));
        Assert.IsType<RedirectToActionResult>(await Submit(Cmd(OrderChannel.DineIn,
            Enumerable.Range(0, 20).Select(_ => Item()).ToArray()), deviceId: "dev2"));
    }

    [Fact]
    public async Task Submit_Takeout_GetsPickupCodeAnd20MinExpiry()
    {
        await Submit(Cmd(OrderChannel.Takeout, Item()));

        var order = await LoadSingleAsync();
        Assert.Equal(OrderChannel.Takeout, order.Channel);
        Assert.Matches("^[ABCDEFGHJKMNPQRSTUVWXYZ][2-9]$", order.PickupCode);
        Assert.Equal(EveningUtc.AddMinutes(20), order.ExpiresAt);
    }

    [Fact]
    public async Task Submit_DineIn_10MinExpiry_NoPickupCode()
    {
        await Submit(Cmd(OrderChannel.DineIn, Item()));

        var order = await LoadSingleAsync();
        Assert.Null(order.PickupCode);
        Assert.Equal(EveningUtc.AddMinutes(10), order.ExpiresAt);
    }

    [Fact]
    public async Task Submit_FourthPendingFromSameDevice_Rejected()
    {
        for (var i = 0; i < 3; i++)
            Assert.IsType<RedirectToActionResult>(await Submit(Cmd(OrderChannel.DineIn, Item())));

        var r = await Submit(Cmd(OrderChannel.DineIn, Item()));
        Assert.Equal("已有 3 張點單等待確認，請稍候或洽櫃台", Error(r));
        await using var db = _host.CreateDbContext();
        Assert.Equal(3, await db.MobileOrders.CountAsync());

        // 別支手機不受影響
        Assert.IsType<RedirectToActionResult>(await Submit(Cmd(OrderChannel.DineIn, Item()), deviceId: "other"));
    }

    [Fact]
    public async Task Submit_ExpiredOrNonPendingNotCountedTowardLimit()
    {
        await using (var db = _host.CreateDbContext())
        {
            var hash = MobileDevice.Hash("dev1");
            var day = new DateTime(2026, 12, 8);
            db.MobileOrders.AddRange(
                // 已逾時（ExpiresAt 在過去）但狀態仍是 Pending（尚未被清理）：不算
                new MobileOrder { DeviceHash = hash, BusinessDate = day, SubmittedAt = EveningUtc.AddMinutes(-30), ExpiresAt = EveningUtc.AddMinutes(-20) },
                new MobileOrder { DeviceHash = hash, BusinessDate = day, SubmittedAt = EveningUtc.AddMinutes(-5), ExpiresAt = EveningUtc.AddMinutes(5), Status = MobileOrderStatus.Confirmed },
                new MobileOrder { DeviceHash = hash, BusinessDate = day, SubmittedAt = EveningUtc.AddMinutes(-5), ExpiresAt = EveningUtc.AddMinutes(5), Status = MobileOrderStatus.StoreDeleted },
                new MobileOrder { DeviceHash = hash, BusinessDate = day, SubmittedAt = EveningUtc.AddMinutes(-5), ExpiresAt = EveningUtc.AddMinutes(5), Status = MobileOrderStatus.CustomerCancelled });
            await db.SaveChangesAsync();
        }

        Assert.IsType<RedirectToActionResult>(await Submit(Cmd(OrderChannel.DineIn, Item())));
    }

    [Fact]
    public async Task Submit_16thPendingInStore_Rejected()
    {
        await using (var db = _host.CreateDbContext())
        {
            for (var i = 0; i < MobileOrderLimits.MaxPendingTotal; i++)
                db.MobileOrders.Add(new MobileOrder
                {
                    DeviceHash = MobileDevice.Hash($"other{i}"),
                    BusinessDate = new DateTime(2026, 12, 8),
                    SubmittedAt = EveningUtc.AddMinutes(-1),
                    ExpiresAt = EveningUtc.AddMinutes(9)
                });
            await db.SaveChangesAsync();
        }

        var r = await Submit(Cmd(OrderChannel.DineIn, Item()));
        Assert.Equal("目前點單較多，請到櫃台點餐", Error(r));
        await using var check = _host.CreateDbContext();
        Assert.Equal(15, await check.MobileOrders.CountAsync());
    }

    [Fact]
    public async Task Submit_Stopped_Rejected()
    {
        await new MobileOrderSettings(_host.CreateDbContext(), new EphemeralDataProtectionProvider()).StopAcceptingAsync();

        var r = await Submit(Cmd(OrderChannel.DineIn, Item()));

        var view = Assert.IsType<ViewResult>(r);
        Assert.Equal("Invalid", view.ViewName);
        Assert.Equal(MobileController.ClosedMessage, view.Model);
        await using var db = _host.CreateDbContext();
        Assert.Equal(0, await db.MobileOrders.CountAsync());
    }

    [Fact]
    public async Task Submit_NoCookie_InvalidPage()
    {
        var c = Create();
        c.Request.Headers.Cookie = default;

        var view = Assert.IsType<ViewResult>(await c.Submit(Cmd(OrderChannel.DineIn, Item())));
        Assert.Equal("Invalid", view.ViewName);
        Assert.Equal(MobileController.InvalidMessage, view.Model);
    }

    [Fact]
    public async Task Order_OtherDevice_NotFound()
    {
        await Submit(Cmd(OrderChannel.DineIn, Item()));
        var id = (await LoadSingleAsync()).Id;

        Assert.IsType<ViewResult>(await Create().Order(id));
        Assert.IsType<NotFoundResult>(await Create("someone-else").Order(id));
    }
}
