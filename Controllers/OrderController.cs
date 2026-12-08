using System.Globalization;
using System.Security.Claims;
using ManTingEats.Data;
using ManTingEats.Models;
using ManTingEats.Models.Commands;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ManTingEats.Controllers;

[Authorize]
public sealed class OrderController : Controller
{
    private readonly AppDbContext _db;
    private readonly ILogger<OrderController> _logger;

    public OrderController(AppDbContext db, ILogger<OrderController> logger)
    {
        _db = db;
        _logger = logger;
    }

    private int CurrentEmployeeId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    /// <summary>手機不接印表機（v14）：送出後不自動出單、不顯示「確認訂單」，改提示到 iPad 出單。</summary>
    private bool IsPhoneRequest => PrintDevice.IsPhone(Request.Headers.UserAgent);

    /// <summary>訂單列表每頁筆數（v11）：預設畫面只看今天最新幾張，查詢結果也以同樣筆數分頁。</summary>
    public const int OrderListSize = 10;

    /// <summary>
    /// 訂單工作頁（v35）：營業中只看這頁——一鍵開單、依單號找單、未結帳（可直接結帳）。
    /// 今天全部訂單與歷史查詢移到 <see cref="Search"/>，營業中的畫面不再被已結帳的單拉長。
    /// </summary>
    public async Task<IActionResult> Index(DateTime? start, DateTime? end, OrderStatus? status, int page = 1)
    {
        // 舊的查詢網址（v34 以前查詢表單送到這裡）仍可用：帶查詢條件時轉到訂單查詢頁
        if (start.HasValue || end.HasValue || status.HasValue)
        {
            return RedirectToAction(nameof(Search), new { start = start?.ToString("yyyy-MM-dd"), end = end?.ToString("yyyy-MM-dd"), status, page });
        }

        var openOrders = await OpenOrdersAsync();
        return View(new OrderIndexViewModel
        {
            OpenOrders = openOrders,
            PendingPrintCounts = await PendingPrintCountsAsync(openOrders)
        });
    }

    /// <summary>
    /// 依單號找單（v35）：客人報單號加點或結帳時直接輸入，不必在列表裡找。
    /// 單號每個營業日重來，先找今天營業日的單（未結帳優先），沒有再找前幾天遺留的未結帳單（同號以最新的為準）。
    /// 2026-12-07 使用者決定改為今天優先（原 v35 為未結帳優先）：客人報的單號是今天的單，不應被帶到前幾天遺留的同號單。
    /// </summary>
    public async Task<IActionResult> Find(int? number)
    {
        if (number is not > 0)
        {
            TempData["Error"] = "請輸入單號。";
            return RedirectToAction(nameof(Index));
        }

        var today = TaipeiTime.BusinessToday;
        var orderId = await _db.Orders
                .Where(o => o.DailyNumber == number && o.BusinessDate == today)
                .OrderByDescending(o => o.Status == OrderStatus.Open)
                .ThenByDescending(o => o.CreatedAt)
                .Select(o => (int?)o.Id)
                .FirstOrDefaultAsync();
        if (orderId is null)
        {
            // 今天沒有這個單號，改找前幾天遺留的未結帳單，並註明日期（v43.3），避免把舊單誤當今天的單
            var old = await _db.Orders
                .Where(o => o.DailyNumber == number && o.Status == OrderStatus.Open)
                .OrderByDescending(o => o.CreatedAt)
                .Select(o => new { o.Id, o.BusinessDate })
                .FirstOrDefaultAsync();
            if (old is not null)
            {
                TempData["Warning"] = $"這是 {old.BusinessDate.ToString("MM/dd", CultureInfo.InvariantCulture)} 的單，今天沒有 #{number}。";
                return RedirectToAction(nameof(Details), new { id = old.Id });
            }

            TempData["Error"] = $"找不到 #{number}：沒有這個單號的未結帳訂單，今天也沒有這張單。";
            return RedirectToAction(nameof(Index));
        }

        return RedirectToAction(nameof(Details), new { id = orderId });
    }

    /// <summary>
    /// 未結帳列表的「結帳」（v35）：內用吃完要結帳時少點一次，直接開訂單頁並打開結帳視窗
    /// （沿用 v16 外帶自動結帳的 AutoCheckout 標記；仍有待出單品項時訂單頁不會自動打開，維持結帳前須出完單的規則）。
    /// </summary>
    public IActionResult StartCheckout(int id)
    {
        TempData["AutoCheckout"] = true;
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>
    /// 訂單查詢（v35 從訂單頁拆出）：未帶查詢條件時為今天營業日最新 10 筆，不分結帳狀態、依時間倒序、不分頁（v11）。
    /// 帶了營業日區間或狀態任一條件即為查詢，結果每頁 10 筆分頁。
    /// </summary>
    public async Task<IActionResult> Search(DateTime? start, DateTime? end, OrderStatus? status, int page = 1)
    {
        // 起訖日拉回合理範圍並自動對調、未定義的狀態視為未篩選（v40）；9999-12-31 原本在加一天時丟例外
        (start, end) = QueryDates.Normalize(start, end);
        status = QueryDates.Defined(status);
        var isSearch = start.HasValue || end.HasValue || status.HasValue;
        var todayStartUtc = TaipeiTime.BusinessDayStartUtc(TaipeiTime.BusinessToday);

        if (!isSearch)
        {
            var todayOrders = _db.Orders
                .Where(o => o.CreatedAt >= todayStartUtc)
                .OrderByDescending(o => o.CreatedAt)
                .ThenByDescending(o => o.Id)
                .Take(OrderListSize);

            var todayResults = await PagedList<Order>.CreateAsync(todayOrders, 1, OrderListSize);
            return View(new OrderSearchViewModel
            {
                Results = todayResults,
                PendingPrintCounts = await PendingPrintCountsAsync(todayResults.Items)
            });
        }

        var query = _db.Orders.AsQueryable();

        // 起訖皆為營業日（含當天）：起日 06:00 起，到訖日隔天 06:00 前；留空代表該端不限
        if (start.HasValue)
        {
            var startUtc = TaipeiTime.BusinessDayStartUtc(start.Value.Date);
            query = query.Where(o => o.CreatedAt >= startUtc);
        }

        if (end.HasValue)
        {
            var endExclusiveUtc = TaipeiTime.BusinessDayStartUtc(end.Value.Date.AddDays(1));
            query = query.Where(o => o.CreatedAt < endExclusiveUtc);
        }

        if (status.HasValue)
        {
            query = query.Where(o => o.Status == status.Value);
        }

        var ordered = query
            .OrderByDescending(o => o.CreatedAt)
            .ThenByDescending(o => o.Id);

        var results = await PagedList<Order>.CreateAsync(ordered, page, OrderListSize);
        return View(new OrderSearchViewModel
        {
            IsSearch = true,
            Start = start,
            End = end,
            Status = status,
            Results = results,
            PendingPrintCounts = await PendingPrintCountsAsync(results.Items)
        });
    }

    /// <summary>
    /// 所有未結帳訂單（v19），不限營業日、不受筆數限制，先開的在前。
    /// 沒有桌號安排後，加點與結帳都靠客人報單號找單，因此全部列在訂單工作頁。
    /// </summary>
    private async Task<List<Order>> OpenOrdersAsync() =>
        await _db.Orders
            .Where(o => o.Status == OrderStatus.Open)
            .OrderBy(o => o.CreatedAt)
            .ThenBy(o => o.Id)
            .ToListAsync();

    /// <summary>
    /// 列表上未結帳訂單的待出單品項數（v14）：手機點餐不出單，讓 iPad 從列表一眼看出哪張單要出單。
    /// 只查畫面上的訂單（這一頁＋未結帳區塊）；沒有待出單的不會出現在結果中。
    /// </summary>
    private async Task<Dictionary<int, int>> PendingPrintCountsAsync(IEnumerable<Order> orders)
    {
        var openIds = orders.Where(o => o.Status == OrderStatus.Open).Select(o => o.Id).Distinct().ToList();
        return await _db.OrderItems
            .Where(i => openIds.Contains(i.OrderId) && !i.IsPrinted)
            .GroupBy(i => i.OrderId)
            // 以總份數計（v24）：客人點單用畫記寫份數，店員對單時數的是幾份而不是幾種品項
            .Select(g => new { OrderId = g.Key, Count = g.Sum(i => i.Quantity) })
            .ToDictionaryAsync(x => x.OrderId, x => x.Count);
    }

    [HttpGet]
    public IActionResult Create()
    {
        return View(new CreateOrderCommand(OrderChannel.DineIn, null));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateOrderCommand command, bool confirmDuplicateTable = false)
    {
        // 去除前後空白，避免「A1」與「A1 」被視為不同桌而漏掉同桌未結帳提醒
        command = command with { TableNumber = command.TableNumber?.Trim() };

        // 桌號改為選填（v19）：店內沒有固定桌號安排，改以顧客聯上的單號辨識訂單；空白一律存 null
        var tableNumber = string.IsNullOrWhiteSpace(command.TableNumber) ? null : command.TableNumber;

        if (!ModelState.IsValid)
        {
            return View(command);
        }

        // 同桌可能因併桌而合理地開第二張單，僅提示不強制擋下，需使用者主動勾選確認
        // 沒填桌號就沒有「同桌」可比對（v19），只在有填桌號時提醒
        if (command.Channel == OrderChannel.DineIn && tableNumber is not null && !confirmDuplicateTable)
        {
            var existingOpenOrder = await _db.Orders
                .Where(o => o.Status == OrderStatus.Open && o.TableNumber == tableNumber)
                .OrderByDescending(o => o.CreatedAt)
                .FirstOrDefaultAsync();
            if (existingOpenOrder is not null)
            {
                ViewBag.DuplicateTableOrder = existingOpenOrder;
                return View(command);
            }
        }

        // 取號與存檔之間，另一台裝置可能搶先拿走同一個單號；資料庫的 (營業日, 單號) 唯一限制會擋下，
        // 這裡重取單號重試，最多 3 次（v43.3）
        const int maxAttempts = 3;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var order = new Order
            {
                Channel = command.Channel,
                TableNumber = command.Channel == OrderChannel.DineIn ? tableNumber : null,
                Status = OrderStatus.Open,
                TotalAmount = 0,
                BusinessDate = TaipeiTime.BusinessToday,
                DailyNumber = await GetNextDailyNumberAsync(),
                CreatedByEmployeeId = CurrentEmployeeId
            };
            _db.Orders.Add(order);
            try
            {
                await _db.SaveChangesAsync();
                return RedirectToAction(nameof(Details), new { id = order.Id });
            }
            catch (DbUpdateException ex) when (ex is not DbUpdateConcurrencyException)
            {
                // 失敗的訂單要從 context 移除，否則下一輪存檔會再送出舊單號
                _db.Entry(order).State = EntityState.Detached;
                _logger.LogWarning(ex, "開單單號 #{DailyNumber} 已被其他裝置使用，第 {Attempt}/{Max} 次嘗試失敗",
                    order.DailyNumber, attempt, maxAttempts);
            }
        }

        TempData["Error"] = "開單失敗，請再按一次。";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>以營業日（06:00 切換，v9）計算本營業日下一個流水號；跨午夜營業時單號不會歸零。</summary>
    private async Task<int> GetNextDailyNumberAsync()
    {
        var maxDailyNumber = await _db.Orders
            .Where(o => o.BusinessDate == TaipeiTime.BusinessToday)
            .Select(o => (int?)o.DailyNumber)
            .MaxAsync();

        return (maxDailyNumber ?? 0) + 1;
    }

    public async Task<IActionResult> Details(int id)
    {
        var order = await _db.Orders
            .Include(o => o.Items)
                .ThenInclude(i => i.MenuItem)
            .Include(o => o.Items)
                .ThenInclude(i => i.AddOns)
            .Include(o => o.CreatedByEmployee)
            .Include(o => o.VoidedByEmployee)
            .Include(o => o.DiscountedByEmployee)
            .SingleOrDefaultAsync(o => o.Id == id);
        if (order is null)
        {
            return NotFound();
        }

        // 分類分頁依店長設定的順序（v17）；上架品項的分類必為啟用，仍一併過濾以防萬一
        var activeMenuItems = await _db.MenuItems
            .Include(m => m.Category)
            .Where(m => m.IsActive && m.Category.IsActive)
            .OrderBy(m => m.Category.SortOrder).ThenBy(m => m.CategoryId).ThenBy(m => m.SortOrder).ThenBy(m => m.Name)
            .ToListAsync();
        var activeAddOns = await _db.AddOns
            .Where(a => a.IsActive)
            .OrderBy(a => a.Name)
            .ToListAsync();

        // 備註快選（v21）：共用選項排在前面，接著該分類專屬的，各自依店長設定的順序
        var quickNotes = await _db.QuickNotes
            .OrderBy(n => n.SortOrder).ThenBy(n => n.Id)
            .Select(n => new { n.Text, n.CategoryId })
            .ToListAsync();
        var sharedNotes = quickNotes.Where(n => n.CategoryId == null).Select(n => n.Text).ToList();
        var quickNotesByCategory = activeMenuItems
            .Select(m => m.CategoryId)
            .Distinct()
            .ToDictionary(
                categoryId => categoryId,
                categoryId => sharedNotes.Concat(quickNotes.Where(n => n.CategoryId == categoryId).Select(n => n.Text)).ToList());

        return View(new OrderDetailsViewModel
        {
            Order = order,
            ActiveMenuItems = activeMenuItems,
            ActiveAddOns = activeAddOns,
            QuickNotesByCategory = quickNotesByCategory,
            IsPhone = IsPhoneRequest
        });
    }

    /// <summary>包含加料金額的訂單總額重算，項目集合需已 Include AddOns。</summary>
    private static decimal ComputeTotal(Order order) =>
        order.Items.Sum(i => i.Subtotal);

    /// <summary>
    /// 讀取到存檔之間訂單被其他裝置改過（版本號不符，v43.3）：不照舊資料存檔，請店員重新整理後再操作。
    /// 結帳、作廢這類會影響金額或整張單的動作不能自動重做，否則可能照舊金額收錢或把新品項一起作廢。
    /// </summary>
    private IActionResult ConcurrencyConflict(int orderId)
    {
        TempData["Error"] = ConcurrencyConflictMessage;
        return RedirectToAction(nameof(Details), new { id = orderId });
    }

    private const string ConcurrencyConflictMessage = "訂單剛被其他裝置修改，請重新整理後再操作。";

    /// <summary>並行衝突屬預期中的正常情況（兩台裝置同時操作），記 Information 供事後查詢，不是錯誤。</summary>
    private void LogConcurrencyConflict(int orderId, string action) =>
        _logger.LogInformation("訂單 {OrderId} 執行 {Action} 時已被其他裝置修改，本次未存檔", orderId, action);

    /// <summary>
    /// 加點、標記已出單用（v43.3，使用者核准）：這兩個動作不依賴畫面上的舊金額，衝突時清掉追蹤中的實體、
    /// 重新讀取並重跑檢查與變更再存一次；第二次仍衝突才請店員重新整理。
    /// loadAndApply 回傳非 null 表示檢查未過（直接回傳該結果、不存檔）；本方法回傳 null 表示已存檔成功。
    /// </summary>
    private async Task<IActionResult?> SaveWithOneRetryAsync(int orderId, string action, Func<Task<IActionResult?>> loadAndApply)
    {
        const int maxAttempts = 2;
        for (var attempt = 1; ; attempt++)
        {
            var stop = await loadAndApply();
            if (stop is not null)
            {
                return stop;
            }

            try
            {
                await _db.SaveChangesAsync();
                return null;
            }
            catch (DbUpdateConcurrencyException)
            {
                LogConcurrencyConflict(orderId, $"{action}（第 {attempt}/{maxAttempts} 次）");
                if (attempt >= maxAttempts)
                {
                    return ConcurrencyConflict(orderId);
                }
                // 清掉舊版本的訂單與這次新建的品項，重新讀取時才會拿到資料庫的最新內容，也不會把品項重複加入
                _db.ChangeTracker.Clear();
            }
        }
    }

    /// <summary>
    /// 整批點餐（v14）：畫面上的「本次點餐」清單一次送出。任一品項不合法即整批退回，
    /// 全部建好後才一次 SaveChanges，因此不會只寫入一半。
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddItems(int orderId, AddOrderItemsCommand command)
    {
        List<OrderItem> newItems = [];
        var stop = await SaveWithOneRetryAsync(orderId, nameof(AddItems), async () =>
        {
            (var result, newItems) = await ApplyAddItemsAsync(orderId, command);
            return result;
        });
        if (stop is not null)
        {
            return stop;
        }

        var summary = $"已送出 {newItems.Sum(i => i.Quantity)} 份";
        if (IsPhoneRequest)
        {
            TempData["Success"] = $"{summary}，請到 iPad 按「確認訂單」出單。";
        }
        else
        {
            // 送出即出單（v14）：導回訂單頁後由頁面自動送出「確認訂單」，沿用原本的出單與回寫流程；
            // 不直接在此回傳出單頁，避免在出單頁重新整理時瀏覽器重送本表單而重複點餐
            TempData["Success"] = $"{summary}。";
            TempData["AutoPrint"] = true;
        }

        return RedirectToAction(nameof(Details), new { id = orderId });
    }

    /// <summary>
    /// 加點的「讀取＋檢查＋變更」（v43.3 抽出）：並行衝突重試時會再呼叫一次，以最新的訂單重新檢查上限。
    /// 回傳 Stop 非 null 表示檢查未過、不可存檔。
    /// </summary>
    private async Task<(IActionResult? Stop, List<OrderItem> NewItems)> ApplyAddItemsAsync(int orderId, AddOrderItemsCommand command)
    {
        var order = await _db.Orders
            .Include(o => o.Items)
                .ThenInclude(i => i.AddOns)
            .SingleOrDefaultAsync(o => o.Id == orderId);
        if (order is null)
        {
            return (NotFound(), []);
        }

        if (!ModelState.IsValid)
        {
            TempData["Error"] = string.Join("；", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).Distinct());
            return (RedirectToAction(nameof(Details), new { id = orderId }), []);
        }

        if (order.Status != OrderStatus.Open)
        {
            TempData["Error"] = "訂單已鎖定，無法加點。";
            return (RedirectToAction(nameof(Details), new { id = orderId }), []);
        }

        if (command.Items is not { Count: > 0 })
        {
            TempData["Error"] = "請先選擇品項。";
            return (RedirectToAction(nameof(Details), new { id = orderId }), []);
        }

        // 畫面也會擋，但清單在瀏覽器中可能已過時（例如另一台裝置剛加點），後端以資料庫為準再檢查一次
        var pendingCount = order.Items.Count(i => !i.IsPrinted);
        if (pendingCount + command.Items.Count > OrderLimits.MaxPendingItems)
        {
            // 上限仍以品項列數計：出單長度看的是行數（滷肉飯 x5 只佔一行），與份數無關
            TempData["Error"] = $"待出單最多 {OrderLimits.MaxPendingItems} 種品項（目前 {pendingCount} 種，本次 {command.Items.Count} 種），請分批送出；若有待出單品項，請先在 iPad 出單。";
            return (RedirectToAction(nameof(Details), new { id = orderId }), []);
        }

        var newItems = new List<OrderItem>();
        foreach (var itemCommand in command.Items)
        {
            var (newItem, error) = await BuildOrderItemAsync(itemCommand);
            if (newItem is null)
            {
                TempData["Error"] = error;
                return (RedirectToAction(nameof(Details), new { id = orderId }), []);
            }
            newItems.Add(newItem);
        }

        newItems.ForEach(order.Items.Add);
        // 每次加點都重新加總，確保金額與品項清單一致（含加料）
        order.TotalAmount = ComputeTotal(order);
        // 單行份數與價格的上限加總後仍可能超出資料庫 decimal(10,2)，存檔會失敗成錯誤頁；
        // 以結帳收款上限為準，超過的單本來就收不了錢，先在這裡擋下並說明
        if (order.TotalAmount > OrderLimits.MaxOrderTotal)
        {
            TempData["Error"] = $"訂單總額不可超過 ${OrderLimits.MaxOrderTotal:N0}，請檢查份數或品項售價。";
            return (RedirectToAction(nameof(Details), new { id = orderId }), []);
        }

        return (null, newItems);
    }

    /// <summary>依點餐內容建立一筆品項（含加料），只建物件不存檔；品項下架或加料停用時回傳錯誤訊息。</summary>
    private async Task<(OrderItem? Item, string? Error)> BuildOrderItemAsync(AddOrderItemCommand command)
    {
        var menuItem = await _db.MenuItems.SingleOrDefaultAsync(m => m.Id == command.MenuItemId && m.IsActive);
        if (menuItem is null)
        {
            return (null, "品項不存在或已下架，請重新選擇。");
        }

        // 客製化品項也可點多份（v10）：辣度、加料、備註套用到每一份，加料數量為每份的量
        var newItem = new OrderItem
        {
            MenuItemId = menuItem.Id,
            UnitPrice = menuItem.Price,
            Quantity = command.Quantity,
            Note = TextInput.Clean(command.Note),
            SpiceLevel = menuItem.SupportsSpiceLevel ? (command.SpiceLevel ?? OrderLimits.DefaultSpiceLevel) : null
        };

        if (menuItem.SupportsAddOns && command.AddOns is { Count: > 0 })
        {
            var addOnIds = command.AddOns.Select(a => a.AddOnId).Distinct().ToList();
            var activeAddOns = await _db.AddOns.Where(a => addOnIds.Contains(a.Id) && a.IsActive).ToListAsync();
            if (activeAddOns.Count != addOnIds.Count)
            {
                return (null, $"{menuItem.Name} 的部分加料已下架，請重新選擇。");
            }

            foreach (var selection in command.AddOns)
            {
                var addOn = activeAddOns.Single(a => a.Id == selection.AddOnId);
                newItem.AddOns.Add(new OrderItemAddOn
                {
                    AddOnId = addOn.Id,
                    AddOnName = addOn.Name,
                    UnitPrice = addOn.Price,
                    Quantity = selection.Quantity
                });
            }
        }

        return (newItem, null);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmPrint(int orderId)
    {
        var order = await _db.Orders
            .Include(o => o.Items)
                .ThenInclude(i => i.MenuItem)
            .Include(o => o.Items)
                .ThenInclude(i => i.AddOns)
            .SingleOrDefaultAsync(o => o.Id == orderId);
        if (order is null)
        {
            return NotFound();
        }

        // 確認出單僅限未結帳訂單；結帳前必須先出完單，作廢訂單則不應再送廚房
        if (order.Status != OrderStatus.Open)
        {
            TempData["Error"] = "訂單已鎖定，無法出單。";
            return RedirectToAction(nameof(Details), new { id = orderId });
        }

        var pendingItems = OrderTicket.PendingItems(order);
        if (pendingItems.Count == 0)
        {
            TempData["Error"] = "目前沒有尚未出單的品項。";
            return RedirectToAction(nameof(Details), new { id = orderId });
        }

        // 此處只產生出單內容、不標記已出單：要等 PassPRNT 回報成功（PrintResult → MarkPrinted）才算數
        var isFirstBatch = OrderTicket.IsFirstBatch(order);
        return View("Print", new PrintTicketViewModel
        {
            Order = order,
            Title = isFirstBatch ? "全　單" : "加　點",
            Items = isFirstBatch ? order.Items.ToList() : pendingItems,
            TotalLabel = isFirstBatch ? "總金額" : "訂單目前總金額",
            PrintedAt = TaipeiTime.Now,
            ResultPath = Url.Action(nameof(PrintResult), new { orderId, items = OrderTicket.FormatItemIds(pendingItems) })!,
            // 顧客聯（v19）只隨全單附上；全單出單失敗重按「確認訂單」時仍是全單，會再附一次
            IncludeCustomerCopy = isFirstBatch
        });
    }

    /// <summary>
    /// PassPRNT 印完後回到此處（GET），帶回 passprnt_code（0 = 成功）與 passprnt_message。
    /// items 為送印當下的待出單品項 ID；補印時為空，成功與否都不改變出單狀態。
    /// </summary>
    [HttpGet]
    public IActionResult PrintResult(
        int orderId,
        string? items,
        [FromQuery(Name = "passprnt_code")] string? printCode,
        [FromQuery(Name = "passprnt_message")] string? printMessage)
    {
        var isReprint = string.IsNullOrEmpty(items);
        var succeeded = printCode == "0";
        _logger.LogInformation("訂單 {OrderId} {TicketKind}列印結果：代碼 {Code}，訊息 {Message}",
            orderId, isReprint ? "補印" : "出單", printCode, printMessage);

        if (succeeded && !isReprint)
        {
            return View("PrintSucceeded", new PrintSucceededViewModel(orderId, items!));
        }

        if (succeeded)
        {
            TempData["Success"] = "已補印。";
        }
        else
        {
            // 定案決議：只要不是成功一律視為未出單，由店長處理印表機後人工重印（v5 第 6 節）
            var reason = string.IsNullOrWhiteSpace(printMessage) ? $"代碼 {printCode}" : printMessage;
            TempData["Warning"] = isReprint
                ? $"⬆ 補印失敗（{reason}），請確認印表機後再按「補印出單」。"
                : $"⬆ 出單失敗（{reason}），請確認印表機（紙張、電源、USB）後重新按「確認訂單」。";
        }

        return RedirectToAction(nameof(Details), new { id = orderId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkPrinted(int orderId, string? items)
    {
        // 紙本已印出，出單狀態一定要寫回；衝突時自動重讀重寫一次（v43.3）
        Order order = null!; // 存檔成功時必定已由下方讀到並指定
        var stop = await SaveWithOneRetryAsync(orderId, nameof(MarkPrinted), async () =>
        {
            var loaded = await ApplyMarkPrintedAsync(orderId, items);
            if (loaded is null)
            {
                return NotFound();
            }
            order = loaded;
            return null;
        });
        if (stop is not null)
        {
            return stop;
        }

        TempData["Success"] = "已出單。";

        // 外帶點完即結帳（v16）：出完單、已無待出單品項時，回到訂單頁自動打開結帳視窗；
        // 仍須出完單才能結帳（v5），因此只在出單成功後觸發，出單失敗不會跳出
        if (order.Channel == OrderChannel.Takeout && order.Status == OrderStatus.Open && order.Items.All(i => i.IsPrinted))
        {
            TempData["AutoCheckout"] = true;
        }

        // 內用出完單即回訂單列表（v23）：內用吃完才結帳，出單後留在訂單頁沒有下一步，
        // 回到列表可直接開下一張單；仍有待出單品項時留在訂單頁，方便重按「確認訂單」
        if (order.Channel == OrderChannel.DineIn && order.Status == OrderStatus.Open && order.Items.All(i => i.IsPrinted))
        {
            // 回到列表時以大字顯示單號並暫停一鍵開單 1.5 秒（v40）：從 PassPRNT 切回要等一兩秒，
            // 店員以為沒反應再點一下，會剛好按到最上方的「內用／外帶」而多開一張單；改用專用標記，不再顯示一般成功訊息
            TempData.Remove("Success");
            TempData["PrintedOrderNumber"] = order.DailyNumber;
            return RedirectToAction(nameof(Index));
        }
        return RedirectToAction(nameof(Details), new { id = orderId });
    }

    /// <summary>
    /// 標記已出單的「讀取＋變更」（v43.3 抽出）：並行衝突重試時會再呼叫一次，以最新的訂單重新標記。
    /// 找不到訂單時回傳 null。
    /// </summary>
    private async Task<Order?> ApplyMarkPrintedAsync(int orderId, string? items)
    {
        var order = await _db.Orders
            .Include(o => o.Items)
            .SingleOrDefaultAsync(o => o.Id == orderId);
        if (order is null)
        {
            return null;
        }

        // 不檢查訂單狀態：紙本已實際印出，出單狀態應如實反映
        OrderTicket.MarkPrinted(order, OrderTicket.ParseItemIds(items));
        return order;
    }

    /// <summary>
    /// 切換內用／外帶（v43）：開錯按鈕或客人改變主意時，未結帳的單直接改，不必取消或作廢重開。
    /// 由訂單頁在背景送出（不重新載入），畫面上尚未送出的「本次點餐」清單才不會被清掉；
    /// 因此成功回 204、失敗回狀態碼與訊息，由前端顯示。已出單的不補印（2026-12-06 使用者決定）。
    /// 送出的是「要改成哪一種」而非「切換」：兩台裝置同時按時結果一致，不會互相抵銷。
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangeChannel(int orderId, OrderChannel channel)
    {
        if (!Enum.IsDefined(channel))
        {
            return BadRequest("請選擇內用或外帶。");
        }

        var order = await _db.Orders.SingleOrDefaultAsync(o => o.Id == orderId);
        if (order is null)
        {
            return NotFound();
        }

        // 結帳後營收已依通路入帳、作廢單不再異動，只限未結帳的單（2026-12-06 使用者決定）
        if (order.Status != OrderStatus.Open)
        {
            return Conflict("這張單已結帳或作廢，不能再改內用／外帶。請重新整理頁面。");
        }

        if (order.Channel != channel)
        {
            _logger.LogInformation("員工 {EmployeeId} 將訂單 {OrderId}（單號 #{DailyNumber}）由 {From} 改為 {To}",
                CurrentEmployeeId, order.Id, order.DailyNumber, order.Channel, channel);
            order.Channel = channel;
            // 外帶不記桌號，與開單時的規則一致（Create）；外帶改內用則維持空白，店內為叫號制不必補填
            if (channel == OrderChannel.Takeout)
            {
                order.TableNumber = null;
            }
            try
            {
                await _db.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                // 背景送出的請求，沿用上方 409 的回應方式讓前端顯示訊息（v43.3）
                LogConcurrencyConflict(orderId, nameof(ChangeChannel));
                return Conflict(ConcurrencyConflictMessage);
            }
        }

        return NoContent();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelPendingItems(int orderId)
    {
        var order = await _db.Orders
            .Include(o => o.Items)
                .ThenInclude(i => i.AddOns)
            .SingleOrDefaultAsync(o => o.Id == orderId);
        if (order is null)
        {
            return NotFound();
        }

        if (order.Status != OrderStatus.Open)
        {
            TempData["Error"] = "訂單已鎖定，無法取消。";
            return RedirectToAction(nameof(Details), new { id = orderId });
        }

        // 「取消」只用於未成立（從未出單）的訂單（v15）；已成立的訂單廚房已收到，整張不要須「作廢」留下原因，
        // 個別待出單品項則逐項「移除」。畫面上已成立的訂單不會顯示「取消」，此處為後端再檢查一次
        if (order.Items.Any(i => i.IsPrinted))
        {
            TempData["Error"] = "訂單已出單，無法取消；整張訂單請使用「作廢」，個別待出單品項請逐項移除。";
            return RedirectToAction(nameof(Details), new { id = orderId });
        }

        // 未成立（誤觸、測試）：直接刪除整張訂單，不留單號、不進訂單列表與日結；品項與加料由資料庫連動刪除。
        // 資料庫不留紀錄，因此在伺服器日誌記下操作者與內容，有疑問時可查
        _logger.LogInformation("員工 {EmployeeId} 取消未成立訂單 {OrderId}（單號 #{DailyNumber}，{ItemCount} 項品項），已刪除",
            CurrentEmployeeId, order.Id, order.DailyNumber, order.Items.Count);
        _db.Orders.Remove(order);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // 另一台剛加點或出單：不可連同新品項一起刪掉（v43.3）
            LogConcurrencyConflict(orderId, nameof(CancelPendingItems));
            return ConcurrencyConflict(orderId);
        }
        TempData["Success"] = $"已取消訂單 #{order.DailyNumber}。";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveItem(int orderId, int orderItemId)
    {
        var order = await _db.Orders
            .Include(o => o.Items)
                .ThenInclude(i => i.AddOns)
            .SingleOrDefaultAsync(o => o.Id == orderId);
        if (order is null)
        {
            return NotFound();
        }

        if (order.Status != OrderStatus.Open)
        {
            TempData["Error"] = "訂單已鎖定，無法移除品項。";
            return RedirectToAction(nameof(Details), new { id = orderId });
        }

        var item = order.Items.SingleOrDefault(i => i.Id == orderItemId);
        // 已出單品項也可移除（v43.4，小攤的出單只是參考，點錯要能直接改；畫面會先請店員確認廚房做了沒）。
        // 但至少要留一道已出單品項：否則移光後訂單變回「未成立」，可「取消」整張刪除、不留紀錄（稽核第 1 項）；整張不要請作廢
        if (item is { IsPrinted: true } && !order.Items.Any(i => i.IsPrinted && i.Id != item.Id))
        {
            TempData["Error"] = "最後一道不能移除，整張不要請作廢";
            return RedirectToAction(nameof(Details), new { id = orderId });
        }

        if (item is not null)
        {
            if (item.IsPrinted)
            {
                // 已出單品項被移除時金額會變少，留日誌供事後對帳
                _logger.LogInformation("員工 {EmployeeId} 移除訂單 {OrderId}（單號 #{DailyNumber}）已出單品項 {MenuItemId} x{Quantity}，小計 {Subtotal}",
                    CurrentEmployeeId, order.Id, order.DailyNumber, item.MenuItemId, item.Quantity, item.Subtotal);
            }

            order.Items.Remove(item);
            _db.OrderItems.Remove(item);
            order.TotalAmount = ComputeTotal(order);
            try
            {
                await _db.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                // 總額是用讀到的舊品項清單重算的，照存會蓋掉別台的變更（v43.3）
                LogConcurrencyConflict(orderId, nameof(RemoveItem));
                return ConcurrencyConflict(orderId);
            }
            TempData["Success"] = "已移除品項。";
        }

        return RedirectToAction(nameof(Details), new { id = orderId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Checkout(
        int id,
        decimal? receivedAmount,
        decimal? discountedAmount = null,
        DiscountReason? discountReason = null,
        string? discountNote = null,
        decimal? expectedTotal = null)
    {
        var order = await _db.Orders
            .Include(o => o.Items)
                .ThenInclude(i => i.MenuItem)
            .Include(o => o.Items)
                .ThenInclude(i => i.AddOns)
            .SingleOrDefaultAsync(o => o.Id == id);
        if (order is null)
        {
            return NotFound();
        }

        if (order.Status != OrderStatus.Open || order.Items.Count == 0)
        {
            TempData["Error"] = "訂單狀態不允許結帳，或尚未加入任何品項。";
            return RedirectToAction(nameof(Details), new { id });
        }

        // 結帳不補印（v5 決議）：待出單品項代表廚房從未收到，必須先出單或取消，避免漏做卻照收錢
        var pendingServings = OrderTicket.PendingItems(order).Sum(i => i.Quantity);
        if (pendingServings > 0)
        {
            TempData["Error"] = $"尚有 {pendingServings} 份未出單，請先確認訂單或取消這些品項。";
            return RedirectToAction(nameof(Details), new { id });
        }

        // 每次改動品項都會重算總額，正常情況兩者一致；結帳是收錢前最後一關，再以品項重算比對一次，
        // 萬一日後有路徑漏了重算，寧可擋下也不要照錯的金額收錢（2026-12-07 稽核建議）
        if (ComputeTotal(order) != order.TotalAmount)
        {
            _logger.LogWarning("訂單 {OrderId} 總額 {Stored} 與品項重算 {Computed} 不一致，已擋下結帳",
                order.Id, order.TotalAmount, ComputeTotal(order));
            TempData["Error"] = "訂單金額與品項不一致，無法結帳，請聯絡系統管理員。";
            return RedirectToAction(nameof(Details), new { id });
        }

        // 結帳視窗開著時另一台裝置可能已加點，畫面上的原價與折扣都以舊金額計算，照收會讓新品項變免費；
        // 前端送出畫面上的原價，與目前總額不同就擋下請重新整理（2026-12-07）
        if (expectedTotal is not null && expectedTotal.Value != order.TotalAmount)
        {
            TempData["Error"] = $"訂單金額已變動（目前 ${order.TotalAmount:F0}），請重新開啟結帳視窗確認後再結帳。";
            return RedirectToAction(nameof(Details), new { id });
        }

        // 折扣（v8）：前端把改收金額／打折／抹零都換算成折扣後應收金額送來；未給折扣時為 null
        var note = string.IsNullOrWhiteSpace(discountNote) ? null : discountNote.Trim();
        if (discountedAmount is not null)
        {
            var discountError = OrderDiscount.Validate(order.TotalAmount, discountedAmount.Value, discountReason, note);
            if (discountError is not null)
            {
                TempData["Error"] = discountError;
                return RedirectToAction(nameof(Details), new { id });
            }
        }
        var amountDue = discountedAmount ?? order.TotalAmount;

        // 收款金額只用來檢查與算找零，不存資料庫（v6 決議）；後端仍需檢查，防止繞過結帳視窗直接送出
        var paymentError = CashPayment.Validate(receivedAmount, amountDue);
        if (paymentError is not null)
        {
            TempData["Error"] = paymentError;
            return RedirectToAction(nameof(Details), new { id });
        }

        if (discountedAmount is not null)
        {
            // 折扣影響實收與營收報表，需留下金額、原因與操作者供事後對帳
            order.DiscountAmount = order.TotalAmount - discountedAmount.Value;
            order.DiscountReason = discountReason;
            order.DiscountNote = note;
            order.DiscountedByEmployeeId = CurrentEmployeeId;
        }

        order.Status = OrderStatus.Completed;
        order.CompletedAt = DateTime.UtcNow;
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // 上面的總額比對都是用讀到的舊資料，讀取後另一台若加點，照存會讓新品項沒收到錢；一律擋下不自動重試（v43.3）
            LogConcurrencyConflict(id, nameof(Checkout));
            return ConcurrencyConflict(id);
        }
        // 找零放在成功訊息中，店長找錢時可再看一次
        var discountText = order.DiscountAmount > 0 ? $"（折扣 ${order.DiscountAmount:F0}，應收 ${amountDue:F0}）" : string.Empty;
        TempData["Success"] = $"結帳完成{discountText}，收 ${receivedAmount!.Value:F0}，找零 ${receivedAmount.Value - amountDue:F0}。";

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Void(int id, VoidOrderCommand command)
    {
        var order = await _db.Orders
            .Include(o => o.Items)
                .ThenInclude(i => i.AddOns)
            .SingleOrDefaultAsync(o => o.Id == id);
        if (order is null)
        {
            return NotFound();
        }

        if (order.Status != OrderStatus.Open && order.Status != OrderStatus.Completed)
        {
            TempData["Error"] = "此訂單狀態不可作廢。";
            return RedirectToAction(nameof(Details), new { id });
        }

        // 作廢只用於已成立（出過單）的訂單（v15）；未成立的訂單請用「取消」直接刪除
        if (!order.Items.Any(i => i.IsPrinted))
        {
            TempData["Error"] = "訂單尚未出單，請使用「取消」。";
            return RedirectToAction(nameof(Details), new { id });
        }

        if (!ModelState.IsValid)
        {
            TempData["Error"] = string.Join("；", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
            return RedirectToAction(nameof(Details), new { id });
        }

        // 未出單品項廚房從未收到，作廢時一併刪除（v15，2026-10-13 使用者決議），
        // 讓作廢紀錄與總金額只反映實際出過單的品項，與紙本出單一致；結帳前必須出完單，因此只有未結帳訂單會有
        var pendingItems = order.Items.Where(i => !i.IsPrinted).ToList();
        foreach (var item in pendingItems)
        {
            order.Items.Remove(item);
            _db.OrderItems.Remove(item);
        }
        order.TotalAmount = ComputeTotal(order);

        // 作廢需留下操作者與原因，供稽核追蹤；不列印作廢通知，由店長在原出單紙本上手動打叉
        order.Status = OrderStatus.Voided;
        order.VoidReason = command.Reason;
        order.VoidedByEmployeeId = CurrentEmployeeId;
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // 作廢會刪掉未出單品項並重算總額，以舊資料存檔可能誤刪別台剛加的品項（v43.3）
            LogConcurrencyConflict(id, nameof(Void));
            return ConcurrencyConflict(id);
        }
        TempData["Success"] = pendingItems.Count > 0
            ? $"訂單已作廢，並移除 {pendingItems.Count} 項未出單品項。"
            : "訂單已作廢。";

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reprint(int id)
    {
        var order = await _db.Orders
            .Include(o => o.Items)
                .ThenInclude(i => i.MenuItem)
            .Include(o => o.Items)
                .ThenInclude(i => i.AddOns)
            .SingleOrDefaultAsync(o => o.Id == id);
        if (order is null)
        {
            return NotFound();
        }

        // 已作廢訂單若再印出「全單」，廚房可能誤以為要製作，一律不允許補印
        if (order.Status == OrderStatus.Voided)
        {
            TempData["Error"] = "訂單已作廢，無法補印。";
            return RedirectToAction(nameof(Details), new { id });
        }

        // 補印只是重印一張紙，不改變任何品項的出單狀態，因此回呼網址不帶品項 ID
        return View("Print", new PrintTicketViewModel
        {
            Order = order,
            Title = "補　印",
            Items = order.Items.ToList(),
            TotalLabel = "總金額",
            PrintedAt = TaipeiTime.Now,
            ResultPath = Url.Action(nameof(PrintResult), new { orderId = order.Id })!,
            // 補印是給店內對單用，客人手上已有顧客聯（v19），不再附上
            IncludeCustomerCopy = false
        });
    }
}
