using System.Reflection;
using System.Security.Claims;
using ManTingEats.Controllers;
using ManTingEats.Models;
using ManTingEats.Models.Commands;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Xunit;
using static ManTingEats.Tests.OrderControllerTestHost;

namespace ManTingEats.Tests;

public sealed class EventControllerTests : IDisposable
{
    private readonly OrderControllerTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private static DateTime Today => TaipeiTime.BusinessToday;

    private EventController CreateController()
    {
        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, EmployeeId.ToString())], "Test"))
        };
        return new EventController(_host.CreateDbContext())
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
            TempData = new TempDataDictionary(httpContext, new NullTempDataProvider())
        };
    }

    private List<int> TagIdsOn(DateTime date)
    {
        using var db = _host.CreateDbContext();
        return db.DayInfoEventTags.Where(l => l.DayInfo!.BusinessDate == date.Date)
            .Select(l => l.EventTagId).OrderBy(i => i).ToList();
    }

    [Fact]
    public async Task Register_FutureDate_AddsTags()
    {
        var date = Today.AddDays(3);
        var controller = CreateController();

        var result = await controller.Register(new RegisterEventCommand(date, [1, 3]));

        Assert.Equal(nameof(EventController.Index), Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Equal($"已登記 {date:MM/dd} 的活動。", controller.TempData["Success"]);
        Assert.Equal([1, 3], TagIdsOn(date));
    }

    [Fact]
    public async Task Register_PastDate_Rejected()
    {
        var date = Today.AddDays(-1);
        var controller = CreateController();

        await controller.Register(new RegisterEventCommand(date, [1]));

        Assert.Equal("只能登記今天以後的活動。", controller.TempData["Error"]);
        using var db = _host.CreateDbContext();
        Assert.Empty(db.DayInfos);
    }

    [Fact]
    public async Task Register_FarFutureDate_Rejected()
    {
        // 9999-12-31 存進去會讓活動頁算節日時日期溢位而永久 500
        var controller = CreateController();

        await controller.Register(new RegisterEventCommand(new DateTime(9999, 12, 31), [1]));

        Assert.Contains("最多只能登記到", (string)controller.TempData["Error"]!);
        using var db = _host.CreateDbContext();
        Assert.Empty(db.DayInfos);
    }

    [Fact]
    public async Task Register_NoTags_Rejected()
    {
        var controller = CreateController();

        await controller.Register(new RegisterEventCommand(Today.AddDays(1), null));

        Assert.Equal("請選擇活動。", controller.TempData["Error"]);
        using var db = _host.CreateDbContext();
        Assert.Empty(db.DayInfos);
    }

    [Fact]
    public async Task RemoveRegistration_RemovesOnlyThatTag()
    {
        var date = Today.AddDays(2);
        await CreateController().Register(new RegisterEventCommand(date, [1, 2]));

        await CreateController().RemoveRegistration(date, 1);

        Assert.Equal([2], TagIdsOn(date));
    }

    [Fact]
    public async Task CreateTag_TrimsAndAppendsSortOrder()
    {
        await CreateController().CreateTag("  市集日  ");

        using var db = _host.CreateDbContext();
        var tag = db.EventTags.Single(t => t.Name == "市集日");
        Assert.True(tag.IsActive);
        Assert.Equal(db.EventTags.Max(t => t.SortOrder), tag.SortOrder);
        Assert.Equal(7, tag.SortOrder); // 預設 6 個標籤的 SortOrder 為 1–6
    }

    [Theory]
    [InlineData("🎪附近活動或廟會", "已有同名標籤")]
    [InlineData("一二三四五六七八九十一二三四五六七八九十一", "標籤名稱不得超過 20 字")]
    [InlineData("   ", "請輸入標籤名稱")]
    public async Task CreateTag_DuplicateOrTooLong_Rejected(string name, string expectedError)
    {
        var controller = CreateController();

        await controller.CreateTag(name);

        Assert.Equal(expectedError, controller.TempData["Error"]);
        using var db = _host.CreateDbContext();
        Assert.Equal(6, db.EventTags.Count());
    }

    [Fact]
    public async Task ToggleTag_InactiveTagStillShownOnRecordedDay()
    {
        var date = Today.AddDays(5);
        await CreateController().Register(new RegisterEventCommand(date, [4]));
        await CreateController().ToggleTag(4);

        var model = Assert.IsType<EventIndexViewModel>(
            Assert.IsType<ViewResult>(await CreateController().Index(null)).Model);

        var row = Assert.Single(model.Upcoming);
        Assert.Equal(date, row.Date);
        Assert.Equal([4], row.Tags.Select(t => t.Id));
        Assert.False(model.Tags.Single(t => t.Id == 4).IsActive);
    }

    [Fact]
    public async Task MoveTag_SwapsWithNeighbor()
    {
        await CreateController().MoveTag(2, -1);

        using var db = _host.CreateDbContext();
        var order = db.EventTags.OrderBy(t => t.SortOrder).Select(t => t.Id).ToList();
        Assert.Equal([2, 1, 3, 4, 5, 6], order);
    }

    [Fact]
    public void Controller_RequiresManagerRole()
    {
        var attribute = typeof(EventController).GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(attribute);
        Assert.Equal(AppRoles.Manager, attribute.Roles);
    }
}
