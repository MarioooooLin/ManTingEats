using System.Net;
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

    private MobileController Create(string deviceId = "dev1", DateTime? now = null, string? ip = null)
    {
        var time = new FixedTime(now ?? EveningUtc);
        var device = new MobileDevice(_dp, time);
        var cookie = device.Protect(new MobileDeviceTicket(deviceId, 1, NextBusinessDayUtc));
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) };
        http.Request.Headers.Cookie = $"{MobileDevice.CookieName}={Uri.EscapeDataString(cookie)}";
        if (ip is not null) http.Connection.RemoteIpAddress = IPAddress.Parse(ip);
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

    private async Task<IActionResult> Submit(MobileSubmitCommand cmd, string deviceId = "dev1", DateTime? now = null, string? ip = null) =>
        await Create(deviceId, now, ip).Submit(cmd);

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
    public async Task Submit_CustomerNote_LineSeparatorsAndSupplementaryFormatChars_Cleaned()
    {
        // U+2028／U+2029 是換行（Zl／Zp），與 \n 一樣換成空白；U+E0041 是補充平面的 Tag 格式字元（Cf，以 surrogate pair 編碼），
        // 逐 char 判斷只看得到 Surrogate 而漏掉，要以 Rune 判斷才移除。中文與 emoji（同樣是 surrogate pair）保留
        var note = "醬" + (char)0x2028 + "少" + (char)0x2029 + "一" + char.ConvertFromUtf32(0xE0041) + "點🍜";
        var r = await Submit(Cmd(OrderChannel.DineIn, Item(note: note)));

        Assert.IsType<RedirectToActionResult>(r);
        Assert.Equal("醬 少 一點🍜", (await LoadSingleAsync()).Items.Single().CustomerNote);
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
    public async Task Submit_SixthFromSameIpIn10Min_Rejected()
    {
        // 每張用不同手機，避開「同手機 3 張」上限，只驗 IP 頻率
        for (var i = 0; i < MobileOrderLimits.MaxSubmitsPerIp; i++)
            Assert.IsType<RedirectToActionResult>(await Submit(Cmd(OrderChannel.DineIn, Item()), deviceId: $"ip{i}",
                now: EveningUtc.AddMinutes(i), ip: "203.0.113.7"));

        var r = await Submit(Cmd(OrderChannel.DineIn, Item()), deviceId: "ip-sixth", now: EveningUtc.AddMinutes(9), ip: "203.0.113.7");
        Assert.Equal("送出太頻繁，請稍後再試或洽櫃台", Error(r));
        await using (var db = _host.CreateDbContext())
            Assert.Equal(5, await db.MobileOrders.CountAsync());

        // 顧客取消、逾時、已確認的點單一樣算：限制的是「送出」次數，送完再取消不能繞過
        await using (var db = _host.CreateDbContext())
            await db.MobileOrders.ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, MobileOrderStatus.CustomerCancelled));
        Assert.Equal("送出太頻繁，請稍後再試或洽櫃台",
            Error(await Submit(Cmd(OrderChannel.DineIn, Item()), deviceId: "ip-sixth", now: EveningUtc.AddMinutes(9), ip: "203.0.113.7")));

        // 別的 IP 不受影響；IPv4-mapped IPv6（雙堆疊連線時 RemoteIpAddress 可能是這種形式）視同原本的 IPv4
        Assert.IsType<RedirectToActionResult>(await Submit(Cmd(OrderChannel.DineIn, Item()), deviceId: "ip-other", now: EveningUtc.AddMinutes(9), ip: "203.0.113.8"));
        Assert.Equal("送出太頻繁，請稍後再試或洽櫃台",
            Error(await Submit(Cmd(OrderChannel.DineIn, Item()), deviceId: "ip-mapped", now: EveningUtc.AddMinutes(9), ip: "::ffff:203.0.113.7")));
    }

    [Fact]
    public async Task Ipv6_SamePrefix64_CountedTogether()
    {
        // 同一 /64 的不同位址視為同一來源：IPv6 手機會自動輪換後 64 位元（隱私擴充），以完整位址計算形同沒有限制
        Assert.Equal(MobileIp.Normalize(IPAddress.Parse("2001:db8:1:2::1")), MobileIp.Normalize(IPAddress.Parse("2001:db8:1:2:aaaa:bbbb:cccc:dddd")));
        Assert.NotEqual(MobileIp.Normalize(IPAddress.Parse("2001:db8:1:2::1")), MobileIp.Normalize(IPAddress.Parse("2001:db8:1:3::1")));

        for (var i = 0; i < MobileOrderLimits.MaxSubmitsPerIp; i++)
            Assert.IsType<RedirectToActionResult>(await Submit(Cmd(OrderChannel.DineIn, Item()), deviceId: $"v6-{i}",
                ip: $"2001:db8:1:2:{i + 1:x}::{i + 10:x}"));

        var r = await Submit(Cmd(OrderChannel.DineIn, Item()), deviceId: "v6-sixth", ip: "2001:db8:1:2:ffff:ffff:ffff:ffff");
        Assert.Equal("送出太頻繁，請稍後再試或洽櫃台", Error(r));

        // 相鄰的 /64 是另一個來源
        Assert.IsType<RedirectToActionResult>(await Submit(Cmd(OrderChannel.DineIn, Item()), deviceId: "v6-other", ip: "2001:db8:1:3::1"));
    }

    [Fact]
    public void MobileIp_Prefix56_Keys()
    {
        // /56 是第 4 組的前 8 位元：2001:db8:1:ff:: 與 2001:db8:1:100:: 字串前綴相同卻是不同 /56，所以不能用字串前綴比對
        Assert.Equal("2001:db8:1::/56", MobileIp.Prefix56("2001:db8:1:ff::/64"));
        Assert.Equal("2001:db8:1:100::/56", MobileIp.Prefix56("2001:db8:1:1ff::/64"));
        Assert.Equal("2001:db8:1:ab00::/56", MobileIp.Prefix56(MobileIp.Normalize(IPAddress.Parse("2001:db8:1:abcd:1:2:3:4"))));
        // IPv4、沒有 IP、無法解析的值都沒有 /56
        Assert.Null(MobileIp.Prefix56("203.0.113.7"));
        Assert.Null(MobileIp.Prefix56(null));
        Assert.Null(MobileIp.Prefix56(""));
        Assert.Null(MobileIp.Prefix56("garbage/64"));
    }

    [Fact]
    public async Task Ipv6_SamePrefix56_EleventhRejected()
    {
        // 同一 /56、每張換一個 /64（第 4 組 0x0–0x9，高 8 位元都是 00）：每個 /64 只送 1 張，/64 上限擋不到，要靠 /56 上限
        for (var i = 0; i < MobileOrderLimits.MaxSubmitsPerIpv6Prefix56; i++)
            Assert.IsType<RedirectToActionResult>(await Submit(Cmd(OrderChannel.DineIn, Item()), deviceId: $"p56-{i}",
                now: EveningUtc.AddSeconds(i), ip: $"2001:db8:1:{i:x}::1"));

        // 第 11 張（另一個 /64，但同 /56）被擋，訊息與 /64 上限相同
        var r = await Submit(Cmd(OrderChannel.DineIn, Item()), deviceId: "p56-11th", now: EveningUtc.AddMinutes(1), ip: "2001:db8:1:ff::1");
        Assert.Equal(MobileOrderBuilder.TooFrequentFromIpMessage, Error(r));

        // 不同 /56（第 4 組高 8 位元為 01）不受影響；IPv4 也不受影響
        Assert.IsType<RedirectToActionResult>(await Submit(Cmd(OrderChannel.DineIn, Item()), deviceId: "p56-other", now: EveningUtc.AddMinutes(1), ip: "2001:db8:1:100::1"));
        Assert.IsType<RedirectToActionResult>(await Submit(Cmd(OrderChannel.DineIn, Item()), deviceId: "p56-v4", now: EveningUtc.AddMinutes(1), ip: "203.0.113.9"));

        // 視窗滿 10 分鐘後，前面那批不再計算
        Assert.IsType<RedirectToActionResult>(await Submit(Cmd(OrderChannel.DineIn, Item()), deviceId: "p56-late",
            now: EveningUtc.AddMinutes(10).AddSeconds(MobileOrderLimits.MaxSubmitsPerIpv6Prefix56), ip: "2001:db8:1:fe::1"));
    }

    [Fact]
    public async Task Submit_AfterWindow_Allowed()
    {
        for (var i = 0; i < MobileOrderLimits.MaxSubmitsPerIp; i++)
            Assert.IsType<RedirectToActionResult>(await Submit(Cmd(OrderChannel.DineIn, Item()), deviceId: $"w{i}", ip: "198.51.100.1"));

        // 差 1 秒滿 10 分鐘：仍在視窗內
        Assert.Equal("送出太頻繁，請稍後再試或洽櫃台",
            Error(await Submit(Cmd(OrderChannel.DineIn, Item()), deviceId: "w-late", now: EveningUtc.AddMinutes(10).AddSeconds(-1), ip: "198.51.100.1")));
        // 滿 10 分鐘，先前那批已不在視窗內
        Assert.IsType<RedirectToActionResult>(await Submit(Cmd(OrderChannel.DineIn, Item()), deviceId: "w-late", now: EveningUtc.AddMinutes(10), ip: "198.51.100.1"));
    }

    [Fact]
    public void MobileIp_Normalize_Keys()
    {
        Assert.Equal("203.0.113.7", MobileIp.Normalize(IPAddress.Parse("203.0.113.7")));
        Assert.Equal("203.0.113.7", MobileIp.Normalize(IPAddress.Parse("::ffff:203.0.113.7")));
        Assert.Equal("2001:db8:1:2::/64", MobileIp.Normalize(IPAddress.Parse("2001:db8:1:2:aaaa:bbbb:cccc:dddd")));
        // 取不到來源位址（測試環境、Unix socket）時回空字串：呼叫端不做 IP 限制、也不存 IP
        Assert.Equal("", MobileIp.Normalize(null));
        // 最長的 /64 鍵也放得進 IpAddress 欄位（長度 45）
        Assert.True(MobileIp.Normalize(IPAddress.Parse("ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff")).Length <= 45);
    }

    [Fact]
    public async Task Submit_StoresNormalizedIpKey()
    {
        // 存正規化鍵，頻率才能直接在資料庫比對（IPv6 同 /64 合併）；空鍵存 null
        Assert.IsType<RedirectToActionResult>(await Submit(Cmd(OrderChannel.DineIn, Item()), ip: "2001:db8:1:2:aaaa:bbbb:cccc:dddd"));
        Assert.Equal("2001:db8:1:2::/64", (await LoadSingleAsync()).IpAddress);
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

    // ── v47 限內用 ──

    private async Task SetDineInOnlyAsync(params int[] ids)
    {
        await using var db = _host.CreateDbContext();
        foreach (var m in db.MenuItems.Where(m => ids.Contains(m.Id))) m.DineInOnly = true;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Submit_TakeoutWithDineInOnly_Rejected()
    {
        // 前端只是提早提示，伺服器仍要擋：頁面是舊的或表單被改過都可能送到這裡
        await SetDineInOnlyAsync(DrinkItemId);

        var r = await Submit(Cmd(OrderChannel.Takeout, Item(), Item(DrinkItemId), Item(DrinkItemId, 2)));

        Assert.Equal("「冬瓜茶」限內用，請改選內用或移除", Error(r));
        await AssertRejectedAsync(r);
    }

    [Fact]
    public async Task Submit_DineInWithDineInOnly_Allowed()
    {
        await SetDineInOnlyAsync(DrinkItemId);

        Assert.IsType<RedirectToActionResult>(await Submit(Cmd(OrderChannel.DineIn, Item(DrinkItemId))));
        Assert.Equal(OrderChannel.DineIn, (await LoadSingleAsync()).Channel);
    }

    [Fact]
    public async Task Submit_AddOnWithDineInOnly_Allowed()
    {
        // 加點一律內用：即使表單通路被改成外帶，也不受限內用影響
        await SetDineInOnlyAsync(DrinkItemId);
        var targetId = _host.SeedOrder(OrderStatus.Open, OrderControllerTestHost.Item(isPrinted: true));
        await using (var db = _host.CreateDbContext())
        {
            db.Orders.Single(o => o.Id == targetId).Channel = OrderChannel.DineIn;
            db.MobileOrders.Add(new MobileOrder
            {
                Channel = OrderChannel.DineIn, Status = MobileOrderStatus.Confirmed, SubmittedAt = EveningUtc.AddMinutes(-30),
                ExpiresAt = EveningUtc.AddMinutes(-20), BusinessDate = TaipeiTime.BusinessDateOfUtc(EveningUtc),
                DeviceHash = MobileDevice.Hash("dev1"), KeyVersion = 1, ResultOrderId = targetId, TotalAmount = 100m,
            });
            await db.SaveChangesAsync();
        }

        var r = await Submit(new MobileSubmitCommand(OrderChannel.Takeout, [Item(DrinkItemId)], targetId));

        Assert.IsType<RedirectToActionResult>(r);
        await using var check = _host.CreateDbContext();
        var added = await check.MobileOrders.SingleAsync(o => o.TargetOrderId == targetId);
        Assert.Equal(OrderChannel.DineIn, added.Channel);
    }

    [Fact]
    public async Task Menu_DineInOnlyFlagPassedToView()
    {
        await SetDineInOnlyAsync(DrinkItemId);

        var model = Assert.IsType<MobileMenuViewModel>(Assert.IsType<ViewResult>(await Create().Index(null)).Model);

        var items = model.Categories.SelectMany(c => c.Items).ToDictionary(i => i.Id);
        Assert.True(items[DrinkItemId].DineInOnly);
        Assert.False(items[OrderControllerTestHost.SimpleItemId].DineInOnly);
    }
}
