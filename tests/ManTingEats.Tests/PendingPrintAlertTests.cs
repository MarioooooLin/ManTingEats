using ManTingEats.Models.Enums;
using ManTingEats.ViewComponents;
using Microsoft.AspNetCore.Mvc.ViewComponents;
using Xunit;
using static ManTingEats.Tests.OrderControllerTestHost;

namespace ManTingEats.Tests;

public sealed class PendingPrintAlertTests : IDisposable
{
    private readonly OrderControllerTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private async Task<IReadOnlyList<PendingPrintOrder>> InvokeAsync(int? excludeOrderId = null)
    {
        var result = await new PendingPrintAlertViewComponent(_host.CreateDbContext()).InvokeAsync(excludeOrderId);
        return Assert.IsAssignableFrom<IReadOnlyList<PendingPrintOrder>>(Assert.IsType<ViewViewComponentResult>(result).ViewData!.Model);
    }

    [Fact]
    public async Task ListsOpenOrdersWithUnprintedServings_ExcludingViewedOrder()
    {
        // 全站待出單提醒（v35）：只列未結帳且有未出單品項的單，份數為未出單份數；正在看的那張不列
        var pending = _host.SeedOrder(OrderStatus.Open, Item(quantity: 2), Item(isPrinted: true));
        var viewing = _host.SeedOrder(OrderStatus.Open, Item());
        _host.SeedOrder(OrderStatus.Open, Item(isPrinted: true));
        _host.SeedOrder(OrderStatus.Voided, Item());

        var all = await InvokeAsync();
        var excluded = await InvokeAsync(viewing);

        Assert.Equal([pending, viewing], all.Select(o => o.Id));
        Assert.Equal(2, all[0].Servings);
        Assert.Equal(pending, Assert.Single(excluded).Id);
    }
}
