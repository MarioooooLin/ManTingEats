namespace ManTingEats.Services;

/// <summary>
/// 回應安全標頭集中在這裡設定，而不是放在 Caddy：本機開發與測試沒有 Caddy，放在 ASP.NET 才能在各環境行為一致，
/// 並能以單元測試驗證標頭確實存在；正式環境 Caddy 會原樣轉送上游標頭，不必重複設定。
/// </summary>
public static class SecurityHeaders
{
    /// <summary>
    /// HSTS 由預設 30 天提高到 1 年，降低首次連線後被降級成 HTTP 的機會。
    /// 不加 preload：送進瀏覽器內建清單後難以撤回，日後若網域需要 HTTP 子網域會無法回頭。
    /// </summary>
    public static readonly TimeSpan HstsMaxAge = TimeSpan.FromDays(365);

    /// <summary>
    /// 盤點結果（2026-12）：前端套件全部在 wwwroot/lib（不用 CDN）、沒有 fetch／iframe／外部字型；
    /// 但 Views 內有大量 inline &lt;script&gt;、onsubmit="return confirm(...)"、style 屬性（出單版面 PassPRNT 不吃外部 CSS，只能 inline），
    /// 以及 ASP.NET 產生的 inline importmap，因此 script-src／style-src 暫時保留 'unsafe-inline'，避免現有功能壞掉。
    /// 即使保留 'unsafe-inline'，仍能擋下載入外部腳本、外部表單送出（form-action）、被嵌入框架（frame-ancestors）與 &lt;base&gt; 竄改。
    /// 日後方向：inline 腳本搬到 wwwroot/js 或改用每次請求產生的 nonce、onsubmit 改用 addEventListener，再拿掉 script-src 的 'unsafe-inline'。
    /// img-src 需要 data:：Bootstrap CSS 的下拉箭頭、勾選框等圖示以 data: SVG 內嵌。
    /// PassPRNT 以 location.href = 'starpassprnt://...' 開啟 App 屬於頂層導覽，不受 CSP 限制。
    /// </summary>
    public const string ContentSecurityPolicy =
        "default-src 'self'; " +
        "script-src 'self' 'unsafe-inline'; " +
        "style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data:; " +
        "font-src 'self'; " +
        "connect-src 'self'; " +
        "object-src 'none'; " +
        "base-uri 'self'; " +
        "form-action 'self'; " +
        "frame-ancestors 'none'";

    /// <summary>
    /// 關閉系統用不到的瀏覽器功能，即使頁面被注入腳本也無法要求相機、麥克風、定位等權限。
    /// 顧客掃碼點餐是用手機相機 App 掃 QR Code 開網址，網站本身不需要相機；若日後要在網頁內掃碼，再改為 camera=(self)。
    /// </summary>
    public const string PermissionsPolicy =
        "camera=(), microphone=(), geolocation=(), payment=(), usb=(), " +
        "accelerometer=(), gyroscope=(), magnetometer=()";

    /// <summary>要求搜尋引擎不收錄、不追蹤連結（含登入頁與靜態檔）。之後顧客掃碼點餐頁也不需要被搜尋到。</summary>
    public const string RobotsTag = "noindex, nofollow";

    /// <summary>設定 HSTS 參數；UseHsts 只在非 Development 環境啟用（見 Program.cs）。</summary>
    public static IServiceCollection AddSecurityHeaders(this IServiceCollection services) =>
        services.AddHsts(options => options.MaxAge = HstsMaxAge);

    /// <summary>
    /// 在進入後續管線前就寫入標頭，靜態檔、404、錯誤頁都會帶到。
    /// 例外處理會清空回應標頭後重新執行管線，因此本中介軟體須放在 UseExceptionHandler 之後，重新執行時才會再補上。
    /// </summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            var headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            // 之後顧客掃碼點餐的 URL 會帶金鑰，不能經由 Referer 外洩給其他網站
            headers["Referrer-Policy"] = "no-referrer";
            // 舊瀏覽器不認得 CSP frame-ancestors，以 X-Frame-Options 雙重防止點擊劫持
            headers.XFrameOptions = "DENY";
            headers["Permissions-Policy"] = PermissionsPolicy;
            headers.ContentSecurityPolicy = ContentSecurityPolicy;
            // 店內管理系統不該出現在搜尋結果（v37）：被搜到會引來更多人嘗試登入。
            // 刻意不用 robots.txt 的 Disallow：禁止爬取後 Google 看不到這個標頭，已收錄的網址反而會一直留在結果中
            headers["X-Robots-Tag"] = RobotsTag;
            // 跨來源隔離（v37）：別的網站開啟本站視窗時拿不到 window 控制權、也不能直接引用本站資源。
            // PassPRNT 以頂層導覽開啟 App、回呼為同站網址，不受影響
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            headers["Cross-Origin-Resource-Policy"] = "same-origin";
            await next();
        });
}
