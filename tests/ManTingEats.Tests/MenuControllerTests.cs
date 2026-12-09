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

/// <summary>v17 店長自行管理菜單分類：新增、改名、排序、停用規則，以及品項與分類的連動。</summary>
public sealed class MenuControllerTests : IDisposable
{
    // 沿用 OrderController 的測試環境：已有分類「吃」（Id 1）與其下的兩個上架、一個下架品項
    private readonly OrderControllerTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private MenuController CreateController()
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

    private int SeedItem(string name, int categoryId, bool isActive)
    {
        using var db = _host.CreateDbContext();
        var item = new MenuItem { Name = name, Price = 50m, CategoryId = categoryId, IsActive = isActive };
        db.MenuItems.Add(item);
        db.SaveChanges();
        return item.Id;
    }

    private List<string> CategoryNamesInOrder()
    {
        using var db = _host.CreateDbContext();
        return db.MenuCategories.OrderBy(c => c.SortOrder).ThenBy(c => c.Id).Select(c => c.Name).ToList();
    }

    private MenuCategory LoadCategory(int id)
    {
        using var db = _host.CreateDbContext();
        return db.MenuCategories.AsNoTracking().Single(c => c.Id == id);
    }

    private MenuItem LoadItem(int id)
    {
        using var db = _host.CreateDbContext();
        return db.MenuItems.AsNoTracking().Single(m => m.Id == id);
    }

    [Fact]
    public async Task CreateCategory_TrimsNameAndAppendsToEnd()
    {
        SeedCategory("喝", sortOrder: 5);

        var result = await CreateController().CreateCategory(new CreateMenuCategoryCommand("  湯品  "));

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(["吃", "喝", "湯品"], CategoryNamesInOrder());
    }

    [Fact]
    public async Task CreateCategory_DuplicateOfInactiveCategory_ReturnsError()
    {
        SeedCategory("季節限定", sortOrder: 1, isActive: false);
        var controller = CreateController();

        var result = await controller.CreateCategory(new CreateMenuCategoryCommand("季節限定"));

        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
        Assert.Equal(2, CategoryNamesInOrder().Count);
    }

    [Fact]
    public async Task EditCategory_Rename_Saves()
    {
        var result = await CreateController().EditCategory(new UpdateMenuCategoryCommand(OrderControllerTestHost.CategoryId, "主食"));

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("主食", LoadCategory(OrderControllerTestHost.CategoryId).Name);
    }

    [Fact]
    public async Task EditCategory_DuplicateName_ReturnsError()
    {
        var drinkId = SeedCategory("喝", sortOrder: 1);
        var controller = CreateController();

        var result = await controller.EditCategory(new UpdateMenuCategoryCommand(drinkId, "吃"));

        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
        Assert.Equal("喝", LoadCategory(drinkId).Name);
    }

    [Fact]
    public async Task ToggleCategoryActive_WithActiveItems_IsRejected()
    {
        // 停用會讓上架品項從點餐頁消失，必須先移走或下架（使用者決議擋下）
        var controller = CreateController();

        await controller.ToggleCategoryActive(OrderControllerTestHost.CategoryId);

        Assert.True(LoadCategory(OrderControllerTestHost.CategoryId).IsActive);
        Assert.Contains("2 個上架品項", controller.TempData["Error"] as string);
    }

    [Fact]
    public async Task ToggleCategoryActive_OnlyInactiveItems_DisablesThenEnables()
    {
        var seasonalId = SeedCategory("季節限定", sortOrder: 1);
        SeedItem("冬瓜茶", seasonalId, isActive: false);

        await CreateController().ToggleCategoryActive(seasonalId);
        Assert.False(LoadCategory(seasonalId).IsActive);

        await CreateController().ToggleCategoryActive(seasonalId);
        Assert.True(LoadCategory(seasonalId).IsActive);
    }

    [Fact]
    public async Task ReorderCategories_AppliesDraggedOrder()
    {
        var drinkId = SeedCategory("喝", sortOrder: 1);
        var otherId = SeedCategory("其他", sortOrder: 2);

        var result = await CreateController().ReorderCategories([otherId, OrderControllerTestHost.CategoryId, drinkId]);

        Assert.IsType<NoContentResult>(result);
        Assert.Equal(["其他", "吃", "喝"], CategoryNamesInOrder());
    }

    [Fact]
    public async Task ReorderCategories_InactiveCategoryKeepsItsPosition()
    {
        // 停用分類收在列表最下方、不在點餐頁出現，也不能拖；啟用分類依新順序填回原本的位置，停用的不動
        SeedCategory("季節限定", sortOrder: 1, isActive: false);
        var drinkId = SeedCategory("喝", sortOrder: 2);

        await CreateController().ReorderCategories([drinkId, OrderControllerTestHost.CategoryId]);

        Assert.Equal(["喝", "季節限定", "吃"], CategoryNamesInOrder());
    }

    [Fact]
    public async Task ReorderCategories_IdsNotMatchingActiveCategories_ReturnsConflict()
    {
        var seasonalId = SeedCategory("季節限定", sortOrder: 1, isActive: false);
        var drinkId = SeedCategory("喝", sortOrder: 2);

        Assert.IsType<ConflictResult>(await CreateController().ReorderCategories([drinkId]));
        Assert.IsType<ConflictResult>(await CreateController().ReorderCategories([drinkId, OrderControllerTestHost.CategoryId, seasonalId]));
        Assert.Equal(["吃", "季節限定", "喝"], CategoryNamesInOrder());
    }

    [Fact]
    public async Task ReorderCategories_DuplicateSortOrders_Renumbers()
    {
        // 舊資料排序值重複時，依新順序整批重新編號 0..n
        var drinkId = SeedCategory("喝", sortOrder: 0);

        await CreateController().ReorderCategories([drinkId, OrderControllerTestHost.CategoryId]);

        Assert.Equal(["喝", "吃"], CategoryNamesInOrder());
        using var db = _host.CreateDbContext();
        Assert.Equal([0, 1], db.MenuCategories.OrderBy(c => c.SortOrder).Select(c => c.SortOrder).ToList());
    }

    [Fact]
    public async Task CreateItem_InactiveCategory_ReturnsError()
    {
        var seasonalId = SeedCategory("季節限定", sortOrder: 1, isActive: false);
        var controller = CreateController();

        var result = await controller.Create(new CreateMenuItemCommand("冬瓜茶", seasonalId, 30m));

        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
        using var db = _host.CreateDbContext();
        Assert.DoesNotContain(db.MenuItems, m => m.Name == "冬瓜茶");
    }

    [Fact]
    public async Task CreateItem_ActiveCategory_Saves()
    {
        var drinkId = SeedCategory("喝", sortOrder: 1);

        var result = await CreateController().Create(new CreateMenuItemCommand("冬瓜茶", drinkId, 30m));

        Assert.IsType<RedirectToActionResult>(result);
        using var db = _host.CreateDbContext();
        Assert.Equal(drinkId, db.MenuItems.Single(m => m.Name == "冬瓜茶").CategoryId);
    }

    [Fact]
    public async Task EditItem_KeepsCurrentInactiveCategory_Saves()
    {
        // 停用分類中的下架品項改價格時，不應被迫換分類
        var seasonalId = SeedCategory("季節限定", sortOrder: 1);
        var itemId = SeedItem("冬瓜茶", seasonalId, isActive: false);
        await CreateController().ToggleCategoryActive(seasonalId);

        var result = await CreateController().Edit(new UpdateMenuItemCommand(itemId, "冬瓜茶", seasonalId, 35m));

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(35m, LoadItem(itemId).Price);
    }

    [Fact]
    public async Task EditItem_MoveToOtherInactiveCategory_ReturnsError()
    {
        var seasonalId = SeedCategory("季節限定", sortOrder: 1, isActive: false);
        var controller = CreateController();

        var result = await controller.Edit(new UpdateMenuItemCommand(OrderControllerTestHost.SimpleItemId, "酸梅湯", seasonalId, 100m));

        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
        Assert.Equal(OrderControllerTestHost.CategoryId, LoadItem(OrderControllerTestHost.SimpleItemId).CategoryId);
    }

    [Fact]
    public async Task ToggleItemActive_CategoryInactive_IsRejected()
    {
        // 否則可繞過「停用前須先下架」，讓上架品項落在停用分類中
        var seasonalId = SeedCategory("季節限定", sortOrder: 1);
        var itemId = SeedItem("冬瓜茶", seasonalId, isActive: false);
        await CreateController().ToggleCategoryActive(seasonalId);
        var controller = CreateController();

        await controller.ToggleActive(itemId);

        Assert.False(LoadItem(itemId).IsActive);
        Assert.Contains("已停用", controller.TempData["Error"] as string);
    }

    [Fact]
    public async Task Index_CategoriesInSortOrderWithItemCounts()
    {
        var drinkId = SeedCategory("喝", sortOrder: -1);
        SeedItem("冬瓜茶", drinkId, isActive: false);

        var result = await CreateController().Index();

        var model = Assert.IsType<MenuIndexViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(["喝", "吃"], model.Categories.Select(c => c.Category.Name));
        var food = model.Categories.Single(c => c.Category.Id == OrderControllerTestHost.CategoryId);
        Assert.Equal((2, 3), (food.ActiveItemCount, food.ItemCount));
        Assert.Equal("冬瓜茶", model.Items.First().Name);
    }

    [Fact]
    public async Task OrderDetails_MenuItemsFollowCategorySortOrder()
    {
        var drinkId = SeedCategory("喝", sortOrder: -1);
        SeedItem("冬瓜茶", drinkId, isActive: true);
        var orderId = _host.SeedOrder();

        var result = await _host.CreateController().Details(orderId);

        var model = Assert.IsType<OrderDetailsViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(["冬瓜茶", "爆辣冷麵", "酸梅湯"], model.ActiveMenuItems.Select(m => m.Name));
    }

    // ── 限內用（v47） ───────────────────────────────────────────

    [Fact]
    public async Task Create_DineInOnly_Saved()
    {
        await CreateController().Create(new CreateMenuItemCommand("啤酒", OrderControllerTestHost.CategoryId, 60m, DineInOnly: true));
        await CreateController().Create(new CreateMenuItemCommand("麻醬麵", OrderControllerTestHost.CategoryId, 80m));

        using var db = _host.CreateDbContext();
        Assert.True(db.MenuItems.Single(m => m.Name == "啤酒").DineInOnly);
        Assert.False(db.MenuItems.Single(m => m.Name == "麻醬麵").DineInOnly);
    }

    [Fact]
    public async Task Update_DineInOnly_Saved()
    {
        var itemId = OrderControllerTestHost.SimpleItemId;
        var view = Assert.IsType<ViewResult>(await CreateController().Edit(itemId));
        Assert.False(Assert.IsType<UpdateMenuItemCommand>(view.Model).DineInOnly);

        await CreateController().Edit(new UpdateMenuItemCommand(itemId, "酸梅湯", OrderControllerTestHost.CategoryId, 100m, DineInOnly: true));

        using (var db = _host.CreateDbContext())
        {
            Assert.True(db.MenuItems.Single(m => m.Id == itemId).DineInOnly);
        }
        var reload = Assert.IsType<ViewResult>(await CreateController().Edit(itemId));
        Assert.True(Assert.IsType<UpdateMenuItemCommand>(reload.Model).DineInOnly);

        // 取消勾選要能存回 false
        await CreateController().Edit(new UpdateMenuItemCommand(itemId, "酸梅湯", OrderControllerTestHost.CategoryId, 100m));
        using var db2 = _host.CreateDbContext();
        Assert.False(db2.MenuItems.Single(m => m.Id == itemId).DineInOnly);
    }

    // ── 品項編號（v35） ─────────────────────────────────────────

    [Fact]
    public async Task Create_WithCode_Saves_AndDuplicateIncludingInactiveIsRejected()
    {
        await CreateController().Create(new CreateMenuItemCommand("排骨飯", OrderControllerTestHost.CategoryId, 120m, Code: 12));
        using (var db = _host.CreateDbContext())
        {
            Assert.Equal(12, db.MenuItems.Single(m => m.Name == "排骨飯").Code);
            db.MenuItems.Single(m => m.Id == OrderControllerTestHost.InactiveItemId).Code = 30;   // 已下架品項占用 30
            db.SaveChanges();
        }

        var controller = CreateController();
        var result = await controller.Create(new CreateMenuItemCommand("雞腿飯", OrderControllerTestHost.CategoryId, 130m, Code: 30));

        Assert.IsType<ViewResult>(result);
        Assert.True(controller.ModelState.ContainsKey(nameof(CreateMenuItemCommand.Code)));
    }

    [Fact]
    public async Task Edit_KeepOwnCode_IsAllowed_AndClearingCodeWorks()
    {
        using (var db = _host.CreateDbContext())
        {
            db.MenuItems.Single(m => m.Id == OrderControllerTestHost.SimpleItemId).Code = 5;
            db.SaveChanges();
        }

        Assert.IsType<RedirectToActionResult>(await CreateController().Edit(
            new UpdateMenuItemCommand(OrderControllerTestHost.SimpleItemId, "酸梅湯", OrderControllerTestHost.CategoryId, 100m, Code: 5)));
        Assert.IsType<RedirectToActionResult>(await CreateController().Edit(
            new UpdateMenuItemCommand(OrderControllerTestHost.SimpleItemId, "酸梅湯", OrderControllerTestHost.CategoryId, 100m, Code: null)));

        using var check = _host.CreateDbContext();
        Assert.Null(check.MenuItems.Single(m => m.Id == OrderControllerTestHost.SimpleItemId).Code);
    }
    // ── 品項在分類內排序（v40） ──────────────────────────

    /// <summary>直接設定排序值：酸梅湯 0、停賣品（已下架）1、爆辣冷麵 2。</summary>
    private void SetItemOrder()
    {
        using var db = _host.CreateDbContext();
        db.MenuItems.Single(m => m.Id == OrderControllerTestHost.SimpleItemId).SortOrder = 0;
        db.MenuItems.Single(m => m.Id == OrderControllerTestHost.InactiveItemId).SortOrder = 1;
        db.MenuItems.Single(m => m.Id == OrderControllerTestHost.CustomItemId).SortOrder = 2;
        db.SaveChanges();
    }

    private List<string> ItemNamesInOrder(int categoryId)
    {
        using var db = _host.CreateDbContext();
        return db.MenuItems.Where(m => m.CategoryId == categoryId).OrderBy(m => m.SortOrder).ThenBy(m => m.Name).Select(m => m.Name).ToList();
    }

    [Fact]
    public async Task ReorderItems_AppliesDraggedOrder_InactiveKeepsPosition_OtherCategoryUntouched()
    {
        SetItemOrder();
        var drinkId = SeedCategory("喝", sortOrder: 1);
        SeedItem("可樂", drinkId, isActive: true);

        var result = await CreateController().ReorderItems(OrderControllerTestHost.CategoryId,
            [OrderControllerTestHost.CustomItemId, OrderControllerTestHost.SimpleItemId]);

        // 只送上架品項；已下架的停賣品留在原本的第 2 位，重新上架後回到原處
        Assert.IsType<NoContentResult>(result);
        Assert.Equal(["爆辣冷麵", "停賣品", "酸梅湯"], ItemNamesInOrder(OrderControllerTestHost.CategoryId));
        Assert.Equal(["可樂"], ItemNamesInOrder(drinkId));
    }

    [Theory]
    [InlineData(new[] { OrderControllerTestHost.CustomItemId })]                                                              // 少一個
    [InlineData(new[] { OrderControllerTestHost.CustomItemId, OrderControllerTestHost.CustomItemId })]                        // 重複
    [InlineData(new[] { OrderControllerTestHost.CustomItemId, OrderControllerTestHost.SimpleItemId, OrderControllerTestHost.InactiveItemId })] // 含已下架
    public async Task ReorderItems_StaleIds_ReturnsConflict_AndKeepsOrder(int[] ids)
    {
        SetItemOrder();

        var result = await CreateController().ReorderItems(OrderControllerTestHost.CategoryId, ids);

        // 頁面過期（別台改過上下架）時不依舊畫面亂排，前端收到 409 會還原並請使用者重新整理
        Assert.IsType<ConflictResult>(result);
        Assert.Equal(["酸梅湯", "停賣品", "爆辣冷麵"], ItemNamesInOrder(OrderControllerTestHost.CategoryId));
    }

    [Fact]
    public async Task CreateAndChangeCategory_PlaceItemAtEndOfCategory()
    {
        SetItemOrder();
        var drinkId = SeedCategory("喝", sortOrder: 1);
        SeedItem("可樂", drinkId, isActive: true);

        await CreateController().Create(new CreateMenuItemCommand("麻醬麵", OrderControllerTestHost.CategoryId, 80m));
        await CreateController().Edit(new UpdateMenuItemCommand(OrderControllerTestHost.SimpleItemId, "酸梅湯", drinkId, 100m));

        Assert.Equal("麻醬麵", ItemNamesInOrder(OrderControllerTestHost.CategoryId).Last());
        Assert.Equal(["可樂", "酸梅湯"], ItemNamesInOrder(drinkId));
    }

    [Fact]
    public async Task OrderDetails_ListsMenuItemsInSortOrder()
    {
        SetItemOrder();
        await CreateController().ReorderItems(OrderControllerTestHost.CategoryId,
            [OrderControllerTestHost.CustomItemId, OrderControllerTestHost.SimpleItemId]);
        var orderId = _host.SeedOrder();

        var result = await _host.CreateController().Details(orderId);

        var model = Assert.IsType<OrderDetailsViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(["爆辣冷麵", "酸梅湯"], model.ActiveMenuItems.Select(m => m.Name));
    }
}
