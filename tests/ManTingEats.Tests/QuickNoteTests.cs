using ManTingEats.Controllers;
using ManTingEats.Models;
using ManTingEats.Models.Commands;
using ManTingEats.Models.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ManTingEats.Tests;

/// <summary>v21 店長自行管理備註快選選項：分類範圍、重複、每分類上限、排序、刪除，以及點餐頁依分類帶出選項。</summary>
public sealed class QuickNoteTests : IDisposable
{
    // 沿用 OrderController 的測試環境：已有分類「吃」（Id 1）與其下的上架品項；EnsureCreated 不跑 Migration，選項從空的開始
    private readonly OrderControllerTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private MenuController CreateMenuController()
    {
        var httpContext = new DefaultHttpContext();
        return new MenuController(_host.CreateDbContext())
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
            TempData = new TempDataDictionary(httpContext, new OrderControllerTestHost.NullTempDataProvider())
        };
    }

    private int SeedCategory(string name, int sortOrder, bool isActive = true)
    {
        using var db = _host.CreateDbContext();
        var category = new MenuCategory { Name = name, SortOrder = sortOrder, IsActive = isActive };
        db.MenuCategories.Add(category);
        db.SaveChanges();
        return category.Id;
    }

    private void SeedNotes(int? categoryId, params string[] texts)
    {
        using var db = _host.CreateDbContext();
        var sortOrder = db.QuickNotes.Max(n => (int?)n.SortOrder) ?? -1;
        foreach (var text in texts)
        {
            db.QuickNotes.Add(new QuickNote { Text = text, CategoryId = categoryId, SortOrder = ++sortOrder });
        }
        db.SaveChanges();
    }

    private List<string> NoteTexts(int? categoryId)
    {
        using var db = _host.CreateDbContext();
        return db.QuickNotes.Where(n => n.CategoryId == categoryId)
            .OrderBy(n => n.SortOrder).ThenBy(n => n.Id)
            .Select(n => n.Text).ToList();
    }

    private int NoteId(string text)
    {
        using var db = _host.CreateDbContext();
        return db.QuickNotes.Single(n => n.Text == text).Id;
    }

    [Fact]
    public async Task CreateQuickNote_SharedAndCategory_TrimsAndAppends()
    {
        await CreateMenuController().CreateQuickNote(new CreateQuickNoteCommand("  不要蔥  ", null));
        var result = await CreateMenuController().CreateQuickNote(new CreateQuickNoteCommand("少冰", OrderControllerTestHost.CategoryId));

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(["不要蔥"], NoteTexts(null));
        Assert.Equal(["少冰"], NoteTexts(OrderControllerTestHost.CategoryId));
    }

    [Fact]
    public async Task CreateQuickNote_SameTextInSameCategory_ReturnsError()
    {
        SeedNotes(OrderControllerTestHost.CategoryId, "少冰");
        var controller = CreateMenuController();

        var result = await controller.CreateQuickNote(new CreateQuickNoteCommand("少冰", OrderControllerTestHost.CategoryId));

        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
    }

    [Fact]
    public async Task CreateQuickNote_SameTextAsShared_ReturnsError()
    {
        // 共用選項已出現在每個分類，再設成分類專屬會讓同一個按鈕出現兩次
        SeedNotes(null, "分開裝");
        var controller = CreateMenuController();

        var result = await controller.CreateQuickNote(new CreateQuickNoteCommand("分開裝", OrderControllerTestHost.CategoryId));

        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
    }

    [Fact]
    public async Task CreateQuickNote_SameTextInOtherCategory_Allowed()
    {
        var drinkId = SeedCategory("喝", sortOrder: 1);
        SeedNotes(OrderControllerTestHost.CategoryId, "少一點");

        var result = await CreateMenuController().CreateQuickNote(new CreateQuickNoteCommand("少一點", drinkId));

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(["少一點"], NoteTexts(drinkId));
    }

    [Fact]
    public async Task CreateQuickNote_CategoryReachesLimitWithShared_ReturnsError()
    {
        // 共用 5 個＋專屬 7 個 = 12 個，已達上限
        SeedNotes(null, "共1", "共2", "共3", "共4", "共5");
        SeedNotes(OrderControllerTestHost.CategoryId, "吃1", "吃2", "吃3", "吃4", "吃5", "吃6", "吃7");
        var controller = CreateMenuController();

        var result = await controller.CreateQuickNote(new CreateQuickNoteCommand("吃8", OrderControllerTestHost.CategoryId));

        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
        Assert.Equal(7, NoteTexts(OrderControllerTestHost.CategoryId).Count);
    }

    [Fact]
    public async Task CreateQuickNote_SharedWouldExceedAnyCategory_ReturnsError()
    {
        // 「喝」沒有專屬選項，但「吃」已滿 12 個，新增共用選項會讓「吃」變 13 個
        SeedCategory("喝", sortOrder: 1);
        SeedNotes(null, "共1", "共2");
        SeedNotes(OrderControllerTestHost.CategoryId, "吃1", "吃2", "吃3", "吃4", "吃5", "吃6", "吃7", "吃8", "吃9", "吃10");
        var controller = CreateMenuController();

        var result = await controller.CreateQuickNote(new CreateQuickNoteCommand("共3", null));

        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
        Assert.Equal(2, NoteTexts(null).Count);
    }

    [Fact]
    public async Task CreateQuickNote_InactiveCategory_ReturnsError()
    {
        var inactiveId = SeedCategory("季節限定", sortOrder: 1, isActive: false);
        var controller = CreateMenuController();

        var result = await controller.CreateQuickNote(new CreateQuickNoteCommand("少冰", inactiveId));

        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
    }

    [Fact]
    public async Task EditQuickNote_ChangeTextAndCategory_Saves()
    {
        SeedNotes(null, "不要蔥");
        var id = NoteId("不要蔥");

        var result = await CreateMenuController().EditQuickNote(new UpdateQuickNoteCommand(id, "不要洋蔥", OrderControllerTestHost.CategoryId));

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Empty(NoteTexts(null));
        Assert.Equal(["不要洋蔥"], NoteTexts(OrderControllerTestHost.CategoryId));
    }

    [Fact]
    public async Task DeleteQuickNote_RemovesOption()
    {
        SeedNotes(null, "不要蔥", "少辣");

        await CreateMenuController().DeleteQuickNote(NoteId("不要蔥"));

        Assert.Equal(["少辣"], NoteTexts(null));
    }

    [Fact]
    public async Task MoveQuickNote_SwapsOnlyWithinSameScope()
    {
        // 全域排序：共A、吃X、共B；「共B」上移應跳過專屬的「吃X」，與「共A」交換
        SeedNotes(null, "共A");
        SeedNotes(OrderControllerTestHost.CategoryId, "吃X");
        SeedNotes(null, "共B");

        await CreateMenuController().MoveQuickNote(NoteId("共B"), -1);

        Assert.Equal(["共B", "共A"], NoteTexts(null));
        Assert.Equal(["吃X"], NoteTexts(OrderControllerTestHost.CategoryId));
    }

    [Fact]
    public async Task OrderDetails_QuickNotesBySharedThenCategory()
    {
        var drinkId = SeedCategory("喝", sortOrder: 1);
        using (var db = _host.CreateDbContext())
        {
            db.MenuItems.Add(new MenuItem { Name = "紅茶", Price = 30m, CategoryId = drinkId });
            db.SaveChanges();
        }
        SeedNotes(OrderControllerTestHost.CategoryId, "不要蔥");
        SeedNotes(null, "分開裝");
        SeedNotes(drinkId, "少冰", "去冰");
        var orderId = _host.SeedOrder();

        var result = await _host.CreateController().Details(orderId);

        var model = Assert.IsType<OrderDetailsViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(["分開裝", "不要蔥"], model.QuickNotesByCategory[OrderControllerTestHost.CategoryId]);
        Assert.Equal(["分開裝", "少冰", "去冰"], model.QuickNotesByCategory[drinkId]);
    }
}
