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

/// <summary>活動頁（v45）：事先登記未來活動、管理活動標籤。店長限定。</summary>
[Authorize(Roles = AppRoles.Manager)]
public sealed class EventController : Controller
{
    private readonly AppDbContext _db;

    public EventController(AppDbContext db)
    {
        _db = db;
    }

    public async Task<IActionResult> Index(string? tab)
    {
        var today = TaipeiTime.BusinessToday;
        var tags = await _db.EventTags.OrderBy(t => t.SortOrder).ThenBy(t => t.Id).ToListAsync();

        // 只列「今天以後且有標籤」的日子；停用的標籤也要顯示，已記錄的日子照常呈現
        var days = await _db.DayInfos
            .Include(d => d.EventTags).ThenInclude(t => t.EventTag)
            .Where(d => d.BusinessDate >= today && d.EventTags.Any())
            .OrderBy(d => d.BusinessDate)
            .ToListAsync();

        var upcoming = days
            .Select(d => new UpcomingEventRow(
                d.BusinessDate.Date,
                d.EventTags.Select(t => t.EventTag!).OrderBy(t => t.SortOrder).ThenBy(t => t.Id).ToList(),
                HolidayCalendar.For(d.BusinessDate)))
            .ToList();

        return View(new EventIndexViewModel
        {
            Tab = tab == "tags" ? "tags" : "events",
            Today = today,
            Upcoming = upcoming,
            Tags = tags
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterEventCommand command)
    {
        var date = command.Date.Date;
        if (date < TaipeiTime.BusinessToday)
        {
            TempData["Error"] = "只能登記今天以後的活動。";
            return RedirectToAction(nameof(Index));
        }

        // 上限與查詢範圍一致（一年後）；9999-12-31 之類的日期存進去後，算節日時會因日期溢位讓活動頁永久 500
        if (date > QueryDates.MaxDate)
        {
            TempData["Error"] = $"最多只能登記到 {QueryDates.MaxDate:yyyy/MM/dd}（一年內）的活動。";
            return RedirectToAction(nameof(Index));
        }

        var ids = command.EventTagIds ?? [];
        if (ids.Count == 0)
        {
            TempData["Error"] = "請選擇活動。";
            return RedirectToAction(nameof(Index));
        }

        // DayInfoStore 不存檔；每個請求只呼叫一次，避免同一天的新資料重複建立
        await DayInfoStore.AddTagsAsync(_db, date, ids, CurrentEmployeeId());
        await _db.SaveChangesAsync();
        TempData["Success"] = $"已登記 {date:MM/dd} 的活動。";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveRegistration(DateTime date, int eventTagId)
    {
        date = date.Date;
        if (date < TaipeiTime.BusinessToday)
        {
            // 過去的紀錄是日結留下的，不能在這裡改
            TempData["Error"] = "只能移除今天以後的活動。";
            return RedirectToAction(nameof(Index));
        }

        var link = await _db.DayInfoEventTags
            .FirstOrDefaultAsync(l => l.DayInfo!.BusinessDate == date && l.EventTagId == eventTagId);
        if (link is not null)
        {
            _db.DayInfoEventTags.Remove(link);
            await _db.SaveChangesAsync();
        }
        TempData["Success"] = "已移除活動。";
        return RedirectToAction(nameof(Index));
    }

    // ── 活動標籤管理：做法同備註選項（MenuController 的 *QuickNote） ──

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateTag(string? name)
    {
        name = name?.Trim() ?? string.Empty;
        var error = await ValidateTagNameAsync(name, excludeId: null);
        if (error is not null)
        {
            TempData["Error"] = error;
            return RedirectToAction(nameof(Index), new { tab = "tags" });
        }

        // 新標籤排在最後；店長再以上移調整
        var maxSortOrder = await _db.EventTags.MaxAsync(t => (int?)t.SortOrder) ?? 0;
        _db.EventTags.Add(new EventTag { Name = name, SortOrder = maxSortOrder + 1 });
        await _db.SaveChangesAsync();
        TempData["Success"] = "已新增活動標籤。";
        return RedirectToAction(nameof(Index), new { tab = "tags" });
    }

    [HttpGet]
    public async Task<IActionResult> EditTag(int id)
    {
        var tag = await _db.EventTags.FindAsync(id);
        if (tag is null)
        {
            return NotFound();
        }
        return View(tag);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditTag(int id, string? name)
    {
        var tag = await _db.EventTags.FindAsync(id);
        if (tag is null)
        {
            return NotFound();
        }

        name = name?.Trim() ?? string.Empty;
        var error = await ValidateTagNameAsync(name, excludeId: id);
        if (error is not null)
        {
            ModelState.AddModelError("name", error);
            tag.Name = name; // 只供重新顯示輸入；不存檔
            return View(tag);
        }

        tag.Name = name;
        await _db.SaveChangesAsync();
        TempData["Success"] = "已更新活動標籤。";
        return RedirectToAction(nameof(Index), new { tab = "tags" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleTag(int id)
    {
        var tag = await _db.EventTags.FindAsync(id);
        if (tag is null)
        {
            return NotFound();
        }

        tag.IsActive = !tag.IsActive;
        await _db.SaveChangesAsync();
        return RedirectToAction(nameof(Index), new { tab = "tags" });
    }

    /// <summary>與上一個／下一個標籤交換位置（direction：-1 上移、1 下移），交換後全部重新編號，即使排序值重複也能正確移動。</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MoveTag(int id, int direction)
    {
        var tags = await _db.EventTags.OrderBy(t => t.SortOrder).ThenBy(t => t.Id).ToListAsync();
        var index = tags.FindIndex(t => t.Id == id);
        if (index < 0)
        {
            return NotFound();
        }

        var target = index + Math.Sign(direction);
        if (target != index && target >= 0 && target < tags.Count)
        {
            (tags[index], tags[target]) = (tags[target], tags[index]);
            for (var i = 0; i < tags.Count; i++)
            {
                tags[i].SortOrder = i + 1;
            }
            await _db.SaveChangesAsync();
        }
        return RedirectToAction(nameof(Index), new { tab = "tags" });
    }

    /// <summary>名稱必填、最多 20 字、不可與其他標籤（含已停用）重名；回傳錯誤訊息，通過時為 null。</summary>
    private async Task<string?> ValidateTagNameAsync(string name, int? excludeId)
    {
        if (name.Length == 0) return "請輸入標籤名稱";
        if (name.Length > EventTagLimits.MaxNameLength) return $"標籤名稱不得超過 {EventTagLimits.MaxNameLength} 字";
        if (await _db.EventTags.AnyAsync(t => t.Name == name && (excludeId == null || t.Id != excludeId)))
            return "已有同名標籤";
        return null;
    }

    private int CurrentEmployeeId() => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
}
