using System.ComponentModel.DataAnnotations;
using ManTingEats.Models.Commands;
using Xunit;

namespace ManTingEats.Tests;

public sealed class PasswordPolicyTests
{
    private static bool IsValid(string password)
    {
        var command = new ResetPasswordCommand { NewPassword = password, ConfirmNewPassword = password };
        return Validator.TryValidateObject(command, new ValidationContext(command), [], validateAllProperties: true);
    }

    [Theory]
    [InlineData("123", false)]             // 少於 4 碼
    [InlineData("1234", true)]
    [InlineData("123456789012", true)]     // 剛好 12 碼
    [InlineData("1234567890123", false)]   // 超過 12 碼
    public void NewPassword_Length4To12(string password, bool expected)
    {
        // 密碼 4～12 碼（v37，使用者決定）
        Assert.Equal(expected, IsValid(password));
    }
}
