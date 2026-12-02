using ManTingEats.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ManTingEats.Tests;

public sealed class SecurityHeadersTests
{
    [Fact]
    public async Task UseSecurityHeaders_AddsAllHeaders()
    {
        var context = await SendAsync(app => app.UseSecurityHeaders(), scheme: "http");

        var headers = context.Response.Headers;
        Assert.Equal("nosniff", headers.XContentTypeOptions);
        Assert.Equal("no-referrer", headers["Referrer-Policy"]);
        Assert.Equal("DENY", headers.XFrameOptions);
        Assert.Equal(SecurityHeaders.PermissionsPolicy, headers["Permissions-Policy"]);
        Assert.Equal(SecurityHeaders.ContentSecurityPolicy, headers.ContentSecurityPolicy);
        Assert.Equal("noindex, nofollow", headers["X-Robots-Tag"]);   // 不被搜尋引擎收錄（v37）
        Assert.Equal("same-origin", headers["Cross-Origin-Opener-Policy"]);
        Assert.Equal("same-origin", headers["Cross-Origin-Resource-Policy"]);
    }

    [Fact]
    public void ContentSecurityPolicy_KeepsFeaturesExistingPagesRelyOn()
    {
        var csp = SecurityHeaders.ContentSecurityPolicy;
        // 防止日後收緊 CSP 時誤拿掉：Views 的 inline 腳本與 onsubmit 確認框、出單版面 inline style、Bootstrap 的 data: 圖示都依賴這些
        Assert.Contains("script-src 'self' 'unsafe-inline'", csp);
        Assert.Contains("style-src 'self' 'unsafe-inline'", csp);
        Assert.Contains("img-src 'self' data:", csp);
        Assert.Contains("frame-ancestors 'none'", csp);
        Assert.Contains("form-action 'self'", csp);
    }

    [Fact]
    public async Task Hsts_BehindProxy_SendsOneYearWithoutPreload()
    {
        // 模擬正式環境：Caddy 以 HTTP 轉發並帶 X-Forwarded-Proto: https，管線順序與 Program.cs 相同（轉送標頭在 HSTS 之前）
        var context = await SendAsync(app =>
        {
            app.UseForwardedHeaders(ProxyOptions());
            app.UseHsts();
        }, scheme: "http", forwardedProto: "https");

        Assert.Equal("max-age=31536000", context.Response.Headers.StrictTransportSecurity);
    }

    [Fact]
    public async Task Hsts_BeforeForwardedHeaders_IsNeverSent()
    {
        // 記錄修正前的問題：UseHsts 排在 UseForwardedHeaders 之前時，經 Caddy 轉來的請求被當成 HTTP，不會送出 HSTS
        var context = await SendAsync(app =>
        {
            app.UseHsts();
            app.UseForwardedHeaders(ProxyOptions());
        }, scheme: "http", forwardedProto: "https");

        Assert.False(context.Response.Headers.ContainsKey("Strict-Transport-Security"));
    }

    private static ForwardedHeadersOptions ProxyOptions()
    {
        var options = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto };
        options.KnownNetworks.Clear();
        options.KnownProxies.Clear();
        return options;
    }

    private static async Task<HttpContext> SendAsync(Action<IApplicationBuilder> configure, string scheme, string? forwardedProto = null)
    {
        var services = new ServiceCollection().AddLogging().AddSecurityHeaders().BuildServiceProvider();
        var app = new ApplicationBuilder(services);
        configure(app);
        app.Run(_ => Task.CompletedTask);
        var pipeline = app.Build();

        var responseFeature = new StartingResponseFeature();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Features.Set<IHttpResponseFeature>(responseFeature);
        context.Request.Scheme = scheme;
        context.Request.Host = new HostString("shop.example.com");
        if (forwardedProto is not null)
        {
            context.Request.Headers["X-Forwarded-Proto"] = forwardedProto;
            context.Request.Headers["X-Forwarded-For"] = "203.0.113.10";
        }

        await pipeline(context);
        await responseFeature.FireOnStartingAsync();
        return context;
    }

    /// <summary>DefaultHttpContext 不會觸發 Response.OnStarting，HSTS 標頭是在該回呼寫入的，需自行觸發才能檢查。</summary>
    private sealed class StartingResponseFeature : HttpResponseFeature
    {
        private readonly List<(Func<object, Task> Callback, object State)> _callbacks = [];

        public override void OnStarting(Func<object, Task> callback, object state) => _callbacks.Add((callback, state));

        public async Task FireOnStartingAsync()
        {
            foreach (var (callback, state) in _callbacks)
                await callback(state);
        }
    }
}
