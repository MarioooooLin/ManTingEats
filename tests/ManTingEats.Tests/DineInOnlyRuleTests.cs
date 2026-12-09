using ManTingEats.Models.Entities;
using ManTingEats.Services;
using Xunit;

namespace ManTingEats.Tests;

/// <summary>v47 限內用品項共用規則：店員端、手機端共用同一份品名組字與四種訊息。</summary>
public sealed class DineInOnlyRuleTests
{
    private static MenuItem Item(string name, bool dineInOnly) =>
        new() { Name = name, DineInOnly = dineInOnly };

    [Fact]
    public void DineInOnlyRule_Names_StripEmojiAndJoin()
    {
        var items = new[]
        {
            Item("🍺 啤酒", true),
            Item("酸梅湯", false),
            Item("台啤", true),
            Item("啤酒", true),   // 去 emoji 後與第一筆同名，要去重
        };

        Assert.Equal("啤酒、台啤", DineInOnlyRule.TakeoutViolationNames(items));
    }

    [Fact]
    public void DineInOnlyRule_NoneReturnsNull()
    {
        Assert.Null(DineInOnlyRule.TakeoutViolationNames([Item("酸梅湯", false)]));
        Assert.Null(DineInOnlyRule.TakeoutViolationNames([]));
    }

    [Fact]
    public void DineInOnlyRule_Messages_MatchSpec()
    {
        Assert.Equal("「啤酒、台啤」限內用，外帶單不能點", DineInOnlyRule.StaffAddMessage("啤酒、台啤"));
        Assert.Equal("這張單有限內用品項（啤酒），不能改外帶", DineInOnlyRule.ChangeToTakeoutMessage("啤酒"));
        Assert.Equal("「啤酒」限內用，請改選內用或移除", DineInOnlyRule.MobileSubmitMessage("啤酒"));
        Assert.Equal("「啤酒」已改為限內用，請刪除此單並請客人到櫃台點餐", DineInOnlyRule.MobileConfirmMessage("啤酒"));
    }
}
