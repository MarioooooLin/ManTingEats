using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ManTingEats.Data;
using ManTingEats.Models;
using ManTingEats.Models.Enums;
using ManTingEats.Services;

namespace ManTingEats.Controllers;

public class HomeController : Controller
{
    private readonly ILogger<HomeController> _logger;
    private readonly AppDbContext _db;

    public HomeController(ILogger<HomeController> logger, AppDbContext db)
    {
        _logger = logger;
        _db = db;
    }

    /// <summary>
    /// 首頁改為店長的「今日概況」（v35）。原本的功能卡片與上方選單重複、每次登入都多點一下；
    /// 未登入由 [Authorize] 轉登入頁（與其他 Controller 一致），員工轉訂單頁（員工的工作都在訂單頁）。
    /// </summary>
    [Authorize]
    public async Task<IActionResult> Index()
    {
        if (!User.IsInRole(AppRoles.Manager))
        {
            return RedirectToAction("Index", "Order");
        }

        var today = TaipeiTime.BusinessToday;
        var dayStartUtc = TaipeiTime.BusinessDayStartUtc(today);
        var dayEndUtc = TaipeiTime.BusinessDayStartUtc(today.AddDays(1));
        var tomorrow = today.AddDays(1);
        var previousDay = today.AddDays(-1);

        // 金額取回後在記憶體加總：筆數只有當天的量，也避開 SQLite（測試）不支援 decimal 彙總
        var completed = await _db.Orders
            .Where(o => o.Status == OrderStatus.Completed && o.CompletedAt >= dayStartUtc && o.CompletedAt < dayEndUtc)
            .Select(o => o.TotalAmount - o.DiscountAmount)
            .ToListAsync();
        var openAmounts = await _db.Orders
            .Where(o => o.Status == OrderStatus.Open)
            .Select(o => o.TotalAmount)
            .ToListAsync();
        var expenses = await _db.Expenses
            .Where(e => e.Date >= today && e.Date < tomorrow)
            .Select(e => e.Amount)
            .ToListAsync();

        // 訂位時間存台灣當地時間（見 ReservationController），以營業日 06:00～隔天 06:00 的當地時間比對
        var reservationStart = today.AddHours(6);
        var reservationEnd = tomorrow.AddHours(6);
        var todayReservations = await _db.Reservations
            .Where(r => r.ReservedAt >= reservationStart && r.ReservedAt < reservationEnd)
            .OrderBy(r => r.ReservedAt)
            .ToListAsync();

        return View(new TodayOverviewViewModel
        {
            TodayReservations = todayReservations,
            BusinessDate = today,
            Revenue = completed.Sum(),
            CompletedOrderCount = completed.Count,
            OpenOrderCount = openAmounts.Count,
            OpenOrderAmount = openAmounts.Sum(),
            PendingPrintOrderCount = await _db.Orders.CountAsync(o => o.Status == OrderStatus.Open && o.Items.Any(i => !i.IsPrinted)),
            ExpenseTotal = expenses.Sum(),
            PreviousDayClosed = await _db.DailyClosings.AnyAsync(c => c.BusinessDate == previousDay),
            Reminders = await DayReminders.BuildAsync(_db, today),
            CalendarWarning = DayReminders.CalendarWarning(today)
        });
    }

    [AllowAnonymous]
    public IActionResult Privacy()
    {
        return View();
    }

    // 錯誤頁（UseExceptionHandler 重新執行）未登入時也要能顯示
    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
