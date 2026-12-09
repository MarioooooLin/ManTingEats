using ManTingEats.Models.Entities;
using ManTingEats.Services;
using Xunit;

namespace ManTingEats.Tests;

public class OrderTicketTests
{
    private static Order CreateOrder(params (int Id, bool IsPrinted)[] items)
    {
        var order = new Order();
        foreach (var (id, isPrinted) in items)
        {
            order.Items.Add(new OrderItem { Id = id, Quantity = 1, IsPrinted = isPrinted });
        }
        return order;
    }

    [Fact]
    public void IsFirstBatch_NoItemPrinted_ReturnsTrue()
    {
        var order = CreateOrder((1, false), (2, false));

        Assert.True(OrderTicket.IsFirstBatch(order));
    }

    [Fact]
    public void IsFirstBatch_SomeItemPrinted_ReturnsFalse()
    {
        var order = CreateOrder((1, true), (2, false));

        Assert.False(OrderTicket.IsFirstBatch(order));
        Assert.Equal([2], OrderTicket.PendingItems(order).Select(i => i.Id));
    }

    [Fact]
    public void IsFirstBatch_EditedPrintedItemOnly_ReturnsFalse()
    {
        // v46：唯一一道已出單品項被修改後變回待出單，但廚房早已收過，不可再印全單與顧客聯
        var order = CreateOrder((1, false));
        order.Items.Single().PrintedSnapshot = "{}";

        Assert.False(OrderTicket.IsFirstBatch(order));
    }

    [Fact]
    public void MarkPrinted_ClearsSnapshot()
    {
        var order = CreateOrder((1, false));
        order.Items.Single().PrintedSnapshot = "{}";

        OrderTicket.MarkPrinted(order, [1]);

        var item = order.Items.Single();
        Assert.True(item.IsPrinted);
        Assert.Null(item.PrintedSnapshot);
    }

    [Fact]
    public void MarkPrinted_IdNotInList_KeepsSnapshot()
    {
        // 改單沒有隨這次送印出去，廚房手上仍是舊內容，原內容要留著
        var order = CreateOrder((1, false), (2, false));
        order.Items.Single(i => i.Id == 2).PrintedSnapshot = "{}";

        OrderTicket.MarkPrinted(order, [1]);

        var item = order.Items.Single(i => i.Id == 2);
        Assert.False(item.IsPrinted);
        Assert.Equal("{}", item.PrintedSnapshot);
    }

    [Fact]
    public void MarkPrinted_OnlyMarksItemsSentToPrinter()
    {
        // 送印時只有 1、2；列印期間加點了 3，回呼後 3 必須維持待出單
        var order = CreateOrder((1, false), (2, false), (3, false));

        var marked = OrderTicket.MarkPrinted(order, [1, 2]);

        Assert.Equal(2, marked);
        Assert.Equal([3], OrderTicket.PendingItems(order).Select(i => i.Id));
    }

    [Fact]
    public void MarkPrinted_IgnoresRemovedOrAlreadyPrintedItems()
    {
        // 9 在送印後被移除；1 已經是已出單（例如重複送出回呼）
        var order = CreateOrder((1, true), (2, false));

        var marked = OrderTicket.MarkPrinted(order, [1, 2, 9]);

        Assert.Equal(1, marked);
        Assert.All(order.Items, i => Assert.True(i.IsPrinted));
    }

    [Fact]
    public void ItemIds_RoundTripThroughCallbackUrl()
    {
        var order = CreateOrder((5, false), (12, false));

        var formatted = OrderTicket.FormatItemIds(order.Items);

        Assert.Equal("5,12", formatted);
        Assert.Equal([5, 12], OrderTicket.ParseItemIds(formatted));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc,,")]
    public void ParseItemIds_InvalidInput_ReturnsEmpty(string? value)
    {
        Assert.Empty(OrderTicket.ParseItemIds(value));
    }

    [Fact]
    public void ParseItemIds_SkipsInvalidSegments()
    {
        Assert.Equal([3, 7], OrderTicket.ParseItemIds("3, x ,7"));
    }

    [Theory]
    [InlineData(true, true, true, "全　單")]     // 第一次出單一律全單，不分改單區
    [InlineData(true, false, false, "全　單")]
    [InlineData(false, true, true, "改單＋加點")]
    [InlineData(false, true, false, "改　單")]
    [InlineData(false, false, true, "加　點")]
    public void Title_ReturnsExpected(bool isFirstBatch, bool hasChanged, bool hasAdded, string expected)
    {
        Assert.Equal(expected, OrderTicket.Title(isFirstBatch, hasChanged, hasAdded));
    }

    [Theory]
    [InlineData("🐟魚卵麵", "魚卵麵")]
    [InlineData("🌶️泡菜豬肉麵", "泡菜豬肉麵")]          // 含 emoji 樣式選擇字元 U+FE0F
    [InlineData("🧋 奶茶 ✨", "奶茶")]                  // 去掉後的前後空白一併收掉
    [InlineData("👨‍🍳主廚推薦", "主廚推薦")]             // ZWJ 組合字
    [InlineData("加辣（大份）、少冰！", "加辣（大份）、少冰！")]   // 中文與全形標點不受影響
    [InlineData("Coke Zero", "Coke Zero")]
    [InlineData(null, "")]
    public void StripEmoji_RemovesEmojiButKeepsText(string? text, string expected)
    {
        Assert.Equal(expected, OrderTicket.StripEmoji(text));
    }
}
