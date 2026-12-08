using System.Security.Cryptography;
using ManTingEats.Services;
using Xunit;

namespace ManTingEats.Tests;

public sealed class PickupCodeTests
{
    [Fact]
    public void PickupCode_ExcludesConfusingChars_AndSkipsUsed()
    {
        // 字母排除 I、O、L，數字排除 0、1（與 1、I、0、O 易混）
        Assert.Equal(23, PickupCode.Letters.Length);
        Assert.DoesNotContain('I', PickupCode.Letters);
        Assert.DoesNotContain('O', PickupCode.Letters);
        Assert.DoesNotContain('L', PickupCode.Letters);
        Assert.DoesNotContain('0', PickupCode.Digits);
        Assert.DoesNotContain('1', PickupCode.Digits);

        // 只留 1 個空位：不管亂數怎麼抽，都必須抽到那一個
        var used = new HashSet<string>();
        foreach (var l in PickupCode.Letters)
            foreach (var d in PickupCode.Digits)
                used.Add($"{l}{d}");
        used.Remove("K7");

        using var rng = RandomNumberGenerator.Create();
        for (var i = 0; i < 20; i++)
            Assert.Equal("K7", PickupCode.Next(used, rng));

        // 一般情況：格式為 1 字母 + 1 數字，且不在已用清單內
        var code = PickupCode.Next(new HashSet<string> { "A2" }, rng)!;
        Assert.Equal(2, code.Length);
        Assert.Contains(code[0], PickupCode.Letters);
        Assert.Contains(code[1], PickupCode.Digits);
        Assert.NotEqual("A2", code);
    }

    [Fact]
    public void PickupCode_AllUsed_ReturnsNull()
    {
        var used = new HashSet<string>();
        foreach (var l in PickupCode.Letters)
            foreach (var d in PickupCode.Digits)
                used.Add($"{l}{d}");

        using var rng = RandomNumberGenerator.Create();
        Assert.Null(PickupCode.Next(used, rng));
    }
}
