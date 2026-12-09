using ManTingEats.Models.Entities;
using ManTingEats.Services;
using Xunit;

namespace ManTingEats.Tests;

public class OrderItemSnapshotTests
{
    private static OrderItem CreateItem(int quantity = 2, int? spiceLevel = 3, string? note = "不要蔥", params (int AddOnId, string Name, int Quantity)[] addOns)
    {
        var item = new OrderItem { Quantity = quantity, SpiceLevel = spiceLevel, Note = note };
        foreach (var (addOnId, name, qty) in addOns)
        {
            item.AddOns.Add(new OrderItemAddOn { AddOnId = addOnId, AddOnName = name, Quantity = qty, UnitPrice = 10m });
        }
        return item;
    }

    private static ItemContent Content(int quantity = 1, int? spiceLevel = null, string? note = null, params ItemAddOnContent[] addOns) =>
        new(quantity, spiceLevel, note, addOns);

    [Fact]
    public void Capture_RoundTripsThroughJson_WithChinese()
    {
        var content = OrderItemSnapshot.Capture(CreateItem(addOns: (5, "起司", 1)));

        var json = OrderItemSnapshot.Serialize(content);

        Assert.Contains("起司", json);
        Assert.DoesNotContain("\\u", json);
        var parsed = OrderItemSnapshot.Parse(json);
        Assert.NotNull(parsed);
        Assert.True(OrderItemSnapshot.SameContent(content, parsed));
    }

    [Fact]
    public void SameContent_AddOnOrderIgnored()
    {
        var a = Content(addOns: [new(1, "蛋", 1), new(2, "起司", 2)]);
        var b = Content(addOns: [new(2, "起司", 2), new(1, "蛋", 1)]);

        Assert.True(OrderItemSnapshot.SameContent(a, b));
    }

    [Fact]
    public void SameContent_NullAndEmptyNoteEqual()
    {
        Assert.True(OrderItemSnapshot.SameContent(Content(note: null), Content(note: "")));
    }

    [Fact]
    public void Diff_QuantityDecrease_ShowsBeforeAfter()
    {
        var diffs = OrderItemSnapshot.Diff(Content(quantity: 2), Content(quantity: 1));

        Assert.Equal(["份數", "辣度", "加料", "備註"], diffs.Select(d => d.Label));
        Assert.Equal(new FieldDiff("份數", "2", "1", true), diffs[0]);
        Assert.All(diffs.Skip(1), d => Assert.False(d.Changed));
    }

    [Fact]
    public void Diff_AddOnRemoved_ShowsNone()
    {
        var diffs = OrderItemSnapshot.Diff(Content(addOns: [new(1, "蛋", 1)]), Content());

        Assert.Equal(new FieldDiff("加料", "蛋 x1", "不加", true), diffs[2]);
    }

    [Fact]
    public void Diff_NoteCleared()
    {
        var diffs = OrderItemSnapshot.Diff(Content(note: "不要蔥"), Content(note: null));

        Assert.Equal(new FieldDiff("備註", "不要蔥", "（無）", true), diffs[3]);
    }

    [Fact]
    public void Parse_Garbage_ReturnsNull()
    {
        Assert.Null(OrderItemSnapshot.Parse(null));
        Assert.Null(OrderItemSnapshot.Parse(""));
        Assert.Null(OrderItemSnapshot.Parse("not json {"));
    }

    [Fact]
    public void Fingerprint_ChangesWhenAnyFieldChanges()
    {
        var original = OrderItemSnapshot.Fingerprint(CreateItem(addOns: (1, "蛋", 1)));

        var variants = new[]
        {
            CreateItem(quantity: 3, addOns: (1, "蛋", 1)),
            CreateItem(spiceLevel: 4, addOns: (1, "蛋", 1)),
            CreateItem(note: "少辣", addOns: (1, "蛋", 1)),
            CreateItem(addOns: (1, "蛋", 2))
        }.Select(OrderItemSnapshot.Fingerprint).ToList();

        Assert.Equal(16, original.Length);
        Assert.All(variants, v => Assert.NotEqual(original, v));
        Assert.Equal(original, OrderItemSnapshot.Fingerprint(CreateItem(addOns: (1, "蛋", 1))));
    }
}
