using ManTingEats.Models.Entities;
using ManTingEats.Services;
using Xunit;

namespace ManTingEats.Tests;

public class OrderNumberTextTests
{
    [Fact]
    public void Format_TodayOrder_NumberOnly()
    {
        var order = new Order { DailyNumber = 3, BusinessDate = new DateTime(2026, 12, 7) };

        Assert.Equal("#3", OrderNumberText.Format(order, new DateTime(2026, 12, 7)));
    }

    [Fact]
    public void Format_OldOrder_AppendsBusinessDate()
    {
        var order = new Order { DailyNumber = 3, BusinessDate = new DateTime(2026, 12, 6) };

        Assert.Equal("#3（12/06）", OrderNumberText.Format(order, new DateTime(2026, 12, 7)));
    }
}
