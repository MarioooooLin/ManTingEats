using ManTingEats.Services;
using Xunit;

namespace ManTingEats.Tests;

public class PrintFailureMessageTests
{
    [Fact]
    public void For_PrinterUnreachable_Confirm()
    {
        Assert.Equal("出單失敗：連不到印表機。請檢查印表機電源與 USB 線，再按下方「確認訂單」重印。",
            PrintFailureMessage.For("4", false));
    }

    [Fact]
    public void For_OtherCode_Confirm_AppendsCode()
    {
        Assert.Equal("出單失敗：請檢查紙張、蓋子、電源與 USB 線，再按下方「確認訂單」重印。（代碼 1）",
            PrintFailureMessage.For("1", false));
    }

    [Fact]
    public void For_PrinterUnreachable_Reprint()
    {
        Assert.Equal("補印失敗：連不到印表機。請檢查印表機電源與 USB 線，再按下方「補印出單」重印。",
            PrintFailureMessage.For("4", true));
    }

    [Fact]
    public void For_OtherCode_Reprint_AppendsCode()
    {
        Assert.Equal("補印失敗：請檢查紙張、蓋子、電源與 USB 線，再按下方「補印出單」重印。（代碼 1）",
            PrintFailureMessage.For("1", true));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void For_MissingCode_OmitsCodeSuffix(string? code)
    {
        Assert.Equal("出單失敗：請檢查紙張、蓋子、電源與 USB 線，再按下方「確認訂單」重印。",
            PrintFailureMessage.For(code, false));
    }
}
