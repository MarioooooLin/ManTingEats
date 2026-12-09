using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Xunit;

namespace ManTingEats.Tests;

/// <summary>
/// 正式環境的日誌設定（v44.4 安全審查）：EF Core 在 Information 等級會記錄 SQL 全文，
/// 而 Pomelo 會把 List.Contains 的值直接內嵌進 SQL（例如佇列的 IP 鍵、手機雜湊），所以正式設定必須把這個分類壓到 Warning，
/// 客人 IP 才不會寫進 docker 日誌、違反「IP 只保留 7 天」。
/// 只讀 appsettings.json（正式環境沒有 appsettings.Production.json），並用真正的 LoggerFactory 套用分類前綴規則，
/// 驗證的是實際生效的等級，而不只是某個鍵的字串值。
/// </summary>
public sealed class LoggingConfigTests
{
    private sealed class AnyProvider : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new AnyLogger();
        public void Dispose() { }

        private sealed class AnyLogger : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) { }
        }
    }

    private static string ProjectRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ManTingEats.csproj"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("找不到 ManTingEats.csproj");
    }

    [Fact]
    public void ProductionSettings_EfCommandLogging_AtLeastWarning()
    {
        var config = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(ProjectRoot(), "appsettings.json"), optional: false)
            .Build();
        using var factory = LoggerFactory.Create(b => b.AddConfiguration(config.GetSection("Logging")).AddProvider(new AnyProvider()));

        var efCommand = factory.CreateLogger("Microsoft.EntityFrameworkCore.Database.Command");
        Assert.False(efCommand.IsEnabled(LogLevel.Information));
        Assert.True(efCommand.IsEnabled(LogLevel.Warning));
        // 對照：程式自己的日誌（封鎖紀錄、訂單異動）仍維持 Information，確認不是整體被關掉
        Assert.True(factory.CreateLogger("ManTingEats.Controllers.OrderController").IsEnabled(LogLevel.Information));
    }
}
