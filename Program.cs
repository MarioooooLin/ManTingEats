using System.Threading.RateLimiting;
using ManTingEats.Controllers;
using ManTingEats.Data;
using ManTingEats.Models.Entities;
using ManTingEats.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllersWithViews()
    .AddMvcOptions(options =>
    {
        // 防偽驗證失敗改為導回登入頁或顯示「頁面已過期」（v38），不再只回空白 400
        options.Filters.Add<ManTingEats.Services.AntiforgeryFailureFilter>();

        // ASP.NET Core 內建的 Model Binding 失敗訊息（如輸入非數字、日期格式錯誤）預設為英文，這裡覆寫為中文
        var provider = options.ModelBindingMessageProvider;
        provider.SetValueMustNotBeNullAccessor(fieldName => $"{fieldName} 為必填欄位。");
        provider.SetValueIsInvalidAccessor(value => $"「{value}」為無效的值。");
        provider.SetValueMustBeANumberAccessor(fieldName => $"{fieldName} 必須為數字。");
        provider.SetAttemptedValueIsInvalidAccessor((value, fieldName) => $"「{value}」不是有效的 {fieldName} 值。");
        provider.SetMissingKeyOrValueAccessor(() => "此欄位為必填。");
        provider.SetMissingRequestBodyRequiredValueAccessor(() => "必須提供要求內容。");
        provider.SetNonPropertyAttemptedValueIsInvalidAccessor(value => $"「{value}」不是有效的值。");
        provider.SetNonPropertyUnknownValueIsInvalidAccessor(() => "提供的值無效。");
        provider.SetNonPropertyValueMustBeANumberAccessor(() => "欄位必須為數字。");
        provider.SetUnknownValueIsInvalidAccessor(fieldName => $"{fieldName} 提供的值無效。");
    });

// 容器化部署時 Key 需持久化於掛載的 volume，否則容器重啟會導致所有登入 session 失效
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(AppContext.BaseDirectory, "keys")));

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("找不到 ConnectionStrings:DefaultConnection 設定，請確認 appsettings.Development.json 或環境變數。");

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseMySql(connectionString, ServerVersion.Create(new Version(8, 0, 0), Pomelo.EntityFrameworkCore.MySql.Infrastructure.ServerType.MySql)));

builder.Services.AddScoped<IPasswordHasher<Employee>, PasswordHasher<Employee>>();
builder.Services.AddMemoryCache();
builder.Services.AddScoped<MobileOrderSettings>();
builder.Services.AddScoped<MobileOrderBuilder>();
// 店員開單與手機點單確認轉單共用的建單與品項驗證（v44.1）
builder.Services.AddScoped<OrderItemFactory>();
builder.Services.AddScoped<OrderCreator>();
builder.Services.AddScoped<MobileOrderConfirmer>();
// 手機 cookie 驗票與到期判斷用可注入的時鐘，測試才能固定時間
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<MobileDevice>();

// 正式環境的登入與防偽 Cookie 一律加 Secure（v37）：不依賴代理轉送的協定判斷，萬一設定出錯也不會以 HTTP 傳送；
// 本機開發走 http://localhost，維持跟著請求走，否則無法登入
var cookieSecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
builder.Services.AddAntiforgery(options => options.Cookie.SecurePolicy = cookieSecurePolicy);

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        // 已登入但角色不足（員工進入店長功能）時顯示「沒有權限」，而非導回登入頁造成困惑
        options.AccessDeniedPath = "/Account/AccessDenied";
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = cookieSecurePolicy;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        // 停用帳號或重設密碼後，讓已登入的裝置在下一次請求就被登出（見 EmployeeSession.IsValidAsync）
        options.Events.OnValidatePrincipal = async context =>
        {
            var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
            if (context.Principal is null || !await EmployeeSession.IsValidAsync(context.Principal, db))
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };
    });
// 全站預設需登入（v44.1）：顧客手機點餐開始有匿名頁面，改成「沒標 [AllowAnonymous] 就要登入」，
// 避免日後新增 Controller／action 忘了加 [Authorize] 而外洩。匿名白名單見 AccountPermissionTests。
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
});
builder.Services.AddSecurityHeaders();

// 不送出 Server: Kestrel 標頭（v36）：避免對外透露伺服器軟體，減少被針對特定版本弱點掃描的線索
builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

// 登入端點依來源 IP 限流，防止換帳號大小寫或多帳號輪流嘗試的暴力破解
builder.Services.AddRateLimiter(options =>
{
    options.AddPolicy(AccountController.LoginRateLimitPolicy, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.HttpContext.Response.ContentType = "text/plain; charset=utf-8";
        await context.HttpContext.Response.WriteAsync("登入嘗試過於頻繁，請稍候一分鐘再試。", cancellationToken);
    };
});

var app = builder.Build();

// 套用 Migration 後，首次啟動時若無任何員工帳號，種一組管理者帳號（帳密來自設定檔，不寫死於程式碼）
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    // 啟動時自動套用尚未執行的 Migration，正式環境 runtime image 不含 dotnet-ef 工具，無法手動執行 database update
    await db.Database.MigrateAsync();
    var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<Employee>>();
    await DbSeeder.SeedManagerAsync(db, hasher, app.Configuration);
}

// 反向代理（Caddy）終止 TLS 後以 HTTP 轉發，需信任其 X-Forwarded-* 標頭才能正確判斷原始 scheme
// 必須放在管線最前面：UseHsts 只對 HTTPS 請求加標頭，若排在此之後會把 Caddy 轉來的請求當成 HTTP，HSTS 永遠不會送出
var forwardedHeadersOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
};
// Caddy 與 web 在同一個 Docker Compose 內部網路，來源 IP 為動態分配，故信任所有內部代理
forwardedHeadersOptions.KnownIPNetworks.Clear();   // .NET 10 起 KnownNetworks 改名為 KnownIPNetworks
forwardedHeadersOptions.KnownProxies.Clear();
app.UseForwardedHeaders(forwardedHeadersOptions);

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // 有效期限見 SecurityHeaders.HstsMaxAge（1 年）
    app.UseHsts();
}

// 需在 UseExceptionHandler 之後：錯誤頁重新執行管線時才會再補上安全標頭
app.UseSecurityHeaders();

app.UseHttpsRedirection();

// wwwroot/dev/ 為開發測試頁（例如 PassPRNT 出單測試），正式環境一律回 404
if (!app.Environment.IsDevelopment())
{
    app.Use(async (context, next) =>
    {
        if (context.Request.Path.StartsWithSegments("/dev"))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        await next();
    });
}

app.UseRouting();
// 需在 UseRouting 之後，端點上的 [EnableRateLimiting] 才會生效
app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

// FallbackPolicy 會套用到所有沒有授權中繼資料的端點，MapStaticAssets 是端點路由，需明確匿名，
// 否則未登入時登入頁的 CSS／JS 也會被擋（轉址到登入頁）。
app.MapStaticAssets().AllowAnonymous();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();
