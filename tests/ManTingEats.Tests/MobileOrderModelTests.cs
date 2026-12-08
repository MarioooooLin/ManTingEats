using Xunit;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace ManTingEats.Tests;

public class MobileOrderModelTests
{
    private static MobileOrder NewMobileOrder(DateTime businessDate, string? code) => new()
    {
        Channel = OrderChannel.Takeout,
        PickupCode = code,
        SubmittedAt = new DateTime(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc),
        ExpiresAt = new DateTime(2026, 12, 8, 10, 20, 0, DateTimeKind.Utc),
        BusinessDate = businessDate,
        DeviceHash = new string('a', 64),
        Items =
        {
            new MobileOrderItem
            {
                MenuItemId = OrderControllerTestHost.SimpleItemId, MenuItemName = "酸梅湯", UnitPrice = 100m, Quantity = 1
            }
        }
    };

    [Fact]
    public void PickupCode_UniquePerBusinessDate()
    {
        using var host = new OrderControllerTestHost();
        var day1 = new DateTime(2026, 12, 8);
        var day2 = new DateTime(2026, 12, 9);
        using (var db = host.CreateDbContext())
        {
            db.MobileOrders.Add(NewMobileOrder(day1, "A2"));
            // 未配發代碼（null）可有多筆
            db.MobileOrders.Add(NewMobileOrder(day1, null));
            db.MobileOrders.Add(NewMobileOrder(day1, null));
            // 不同營業日可重複
            db.MobileOrders.Add(NewMobileOrder(day2, "A2"));
            db.SaveChanges();
        }
        using var dup = host.CreateDbContext();
        dup.MobileOrders.Add(NewMobileOrder(day1, "A2"));
        Assert.Throws<DbUpdateException>(() => dup.SaveChanges());
    }

    [Fact]
    public void Order_SubmittedAt_NullableForCounterOrders()
    {
        using var host = new OrderControllerTestHost();
        var counterId = host.SeedOrder(OrderStatus.Open, OrderControllerTestHost.Item());
        var submitted = new DateTime(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);
        using (var db = host.CreateDbContext())
        {
            var order = db.Orders.Single(o => o.Id == counterId);
            Assert.Null(order.SubmittedAt);
            order.SubmittedAt = submitted;
            db.SaveChanges();
        }
        using var check = host.CreateDbContext();
        Assert.Equal(submitted, check.Orders.Single(o => o.Id == counterId).SubmittedAt);
    }
}
