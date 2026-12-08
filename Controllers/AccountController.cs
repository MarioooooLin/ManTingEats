using ManTingEats.Data;
using ManTingEats.Models;
using ManTingEats.Models.Entities;
using ManTingEats.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace ManTingEats.Controllers;

public sealed class AccountController : Controller
{
    public const string LoginRateLimitPolicy = "login";

    private const int MaxFailedAttempts = 5;
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    private readonly AppDbContext _db;
    private readonly IPasswordHasher<Employee> _passwordHasher;
    private readonly IMemoryCache _cache;

    public AccountController(AppDbContext db, IPasswordHasher<Employee> passwordHasher, IMemoryCache cache)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _cache = cache;
    }

    // 登入頁必須匿名：全站預設需登入（v44.1），否則未登入者會無限轉址
    [AllowAnonymous]
    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToAction("Index", "Order");
        }

        ViewData["ReturnUrl"] = returnUrl;
        return View();
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(LoginRateLimitPolicy)]
    public async Task<IActionResult> Login(LoginViewModel model, string? returnUrl = null)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        // 帳號比對在 MySQL 為不分大小寫，key 需正規化避免以大小寫變化繞過次數限制；
        // 並綁定來源 IP，避免外部攻擊者故意輸錯密碼把店內管理者帳號鎖住（總嘗試次數另由 IP 限流把關）
        var clientIp = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var lockoutKey = $"login-lockout:{model.Username.Trim().ToUpperInvariant()}:{clientIp}";
        if (_cache.TryGetValue<int>(lockoutKey, out var failedCount) && failedCount >= MaxFailedAttempts)
        {
            ModelState.AddModelError(string.Empty, "登入嘗試次數過多，請 15 分鐘後再試。");
            return View(model);
        }

        var employee = await _db.Employees.SingleOrDefaultAsync(e => e.Username == model.Username);
        // 帳號不存在與密碼錯誤回傳同一則訊息，避免洩漏帳號是否存在
        if (employee is null || _passwordHasher.VerifyHashedPassword(employee, employee.PasswordHash, model.Password) == PasswordVerificationResult.Failed)
        {
            _cache.Set(lockoutKey, failedCount + 1, LockoutDuration);
            ModelState.AddModelError(string.Empty, "帳號或密碼錯誤。");
            return View(model);
        }

        _cache.Remove(lockoutKey);

        // 密碼正確才告知帳號已停用，避免未知密碼的人藉此探測帳號狀態
        if (!employee.IsActive)
        {
            ModelState.AddModelError(string.Empty, "此帳號已停用，請洽店長。");
            return View(model);
        }

        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, EmployeeSession.CreatePrincipal(employee));

        if (Url.IsLocalUrl(returnUrl))
        {
            return Redirect(returnUrl);
        }

        return RedirectToAction("Index", "Order");
    }

    /// <summary>員工進入店長限定功能時的提示頁（Cookie 驗證的 AccessDeniedPath）。</summary>
    [AllowAnonymous]
    [HttpGet]
    public IActionResult AccessDenied() => View();

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Login));
    }
}
