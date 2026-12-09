using ManTingEats.Data;
using ManTingEats.Models;
using ManTingEats.Models.Commands;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace ManTingEats.Controllers;

// 店長限定（v7）：員工只能使用訂單與訂位
[Authorize(Roles = AppRoles.Manager)]
public sealed class MenuController : Controller
{
    private readonly AppDbContext _db;

    public MenuController(AppDbContext db)
    {
        _db = db;
    }

    public async Task<IActionResult> Index()
    {
        var items = await _db.MenuItems
            .Include(m => m.Category)
            .OrderBy(m => m.Category.SortOrder).ThenBy(m => m.CategoryId)
            .ThenBy(m => m.SortOrder).ThenBy(m => m.Name)
            .ToListAsync();
        var addOns = await _db.AddOns
            .OrderBy(a => a.Name)
            .ToListAsync();
        var categories = await _db.MenuCategories
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Id)
            .Select(c => new MenuCategoryRow(c, c.MenuItems.Count(m => m.IsActive), c.MenuItems.Count))
            .ToListAsync();
        var quickNotes = await _db.QuickNotes
            .Include(n => n.Category)
            .OrderBy(n => n.SortOrder).ThenBy(n => n.Id)
            .ToListAsync();
        return View(new MenuIndexViewModel { Items = items, AddOns = addOns, Categories = categories, QuickNotes = quickNotes });
    }

    [HttpGet]
    public async Task<IActionResult> Create()
    {
        await SetCategoryOptionsAsync(currentCategoryId: null);
        var defaultCategoryId = await ActiveCategories().Select(c => c.Id).FirstOrDefaultAsync();
        return View(new CreateMenuItemCommand(string.Empty, defaultCategoryId, 0));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateMenuItemCommand command)
    {
        command = command with { Name = command.Name?.Trim() ?? string.Empty };
        await ValidateUniqueNameAsync(command.Name, excludeId: null);
        await ValidateUniqueCodeAsync(command.Code, excludeId: null);
        await ValidateCategoryAsync(command.CategoryId, currentCategoryId: null);
        if (!ModelState.IsValid)
        {
            await SetCategoryOptionsAsync(currentCategoryId: null);
            return View(command);
        }

        _db.MenuItems.Add(new MenuItem
        {
            Name = command.Name,
            CategoryId = command.CategoryId,
            Price = command.Price,
            IsActive = true,
            SupportsAddOns = command.SupportsAddOns,
            SupportsSpiceLevel = command.SupportsSpiceLevel,
            Code = command.Code,
            DineInOnly = command.DineInOnly,
            // 新品項排在分類最後（v40），店長再依需要上移
            SortOrder = await NextItemSortOrderAsync(command.CategoryId)
        });
        await _db.SaveChangesAsync();
        TempData["Success"] = "已新增品項。";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var item = await _db.MenuItems.FindAsync(id);
        if (item is null)
        {
            return NotFound();
        }

        await SetCategoryOptionsAsync(item.CategoryId);
        return View(new UpdateMenuItemCommand(item.Id, item.Name, item.CategoryId, item.Price, item.SupportsAddOns, item.SupportsSpiceLevel, item.Code, item.DineInOnly));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(UpdateMenuItemCommand command)
    {
        command = command with { Name = command.Name?.Trim() ?? string.Empty };
        var item = await _db.MenuItems.FindAsync(command.Id);
        if (item is null)
        {
            return NotFound();
        }

        await ValidateUniqueNameAsync(command.Name, excludeId: command.Id);
        await ValidateUniqueCodeAsync(command.Code, excludeId: command.Id);
        await ValidateCategoryAsync(command.CategoryId, item.CategoryId);
        if (!ModelState.IsValid)
        {
            await SetCategoryOptionsAsync(item.CategoryId);
            return View(command);
        }

        item.Name = command.Name;
        if (item.CategoryId != command.CategoryId)
        {
            // 換分類時排到新分類最後（v40），不會插進新分類原有順序的中間
            item.SortOrder = await NextItemSortOrderAsync(command.CategoryId);
        }
        item.CategoryId = command.CategoryId;
        item.Price = command.Price;
        item.SupportsAddOns = command.SupportsAddOns;
        item.SupportsSpiceLevel = command.SupportsSpiceLevel;
        item.Code = command.Code;
        item.DineInOnly = command.DineInOnly;
        await _db.SaveChangesAsync();
        TempData["Success"] = "已更新品項。";
        return RedirectToAction(nameof(Index));
    }

    private async Task<int> NextItemSortOrderAsync(int categoryId) =>
        (await _db.MenuItems.Where(m => m.CategoryId == categoryId).MaxAsync(m => (int?)m.SortOrder) ?? -1) + 1;

    /// <summary>
    /// 品項在分類內拖曳排序（v40）：前端放開後送出該分類「上架中」品項的新順序（ids），只回狀態碼，頁面不重新載入。
    /// 已下架的品項不在點餐頁、列表上也不能拖，維持原本的位置，重新上架後回到原處；規則見 <see cref="ApplyDraggedOrder"/>。
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReorderItems(int categoryId, int[] ids)
    {
        var items = await _db.MenuItems
            .Where(m => m.CategoryId == categoryId)
            .OrderBy(m => m.SortOrder).ThenBy(m => m.Name)
            .ToListAsync();
        if (!ApplyDraggedOrder(items, ids, m => m.Id, m => m.IsActive, (m, order) => m.SortOrder = order))
        {
            return Conflict();
        }

        await _db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>營收報表的品項排行以名稱分組，同名品項會被合併計算，故名稱不可重複（含已下架品項）。</summary>
    private async Task ValidateUniqueNameAsync(string name, int? excludeId)
    {
        if (string.IsNullOrEmpty(name))
        {
            return;
        }

        var isDuplicate = await _db.MenuItems.AnyAsync(m => m.Name == name && (excludeId == null || m.Id != excludeId));
        if (isDuplicate)
        {
            ModelState.AddModelError(nameof(CreateMenuItemCommand.Name), "已有相同名稱的品項（含已下架），請改用其他名稱");
        }
    }

    /// <summary>品項編號（v35）不可重複，含已下架品項：重新上架時才不會和其他品項撞號。</summary>
    private async Task ValidateUniqueCodeAsync(int? code, int? excludeId)
    {
        if (code is null)
        {
            return;
        }

        var owner = await _db.MenuItems
            .Where(m => m.Code == code && (excludeId == null || m.Id != excludeId))
            .Select(m => m.Name)
            .FirstOrDefaultAsync();
        if (owner is not null)
        {
            ModelState.AddModelError(nameof(CreateMenuItemCommand.Code), $"編號 {code} 已經給「{owner}」使用（含已下架），請改用其他編號");
        }
    }

    private IQueryable<MenuCategory> ActiveCategories() =>
        _db.MenuCategories.Where(c => c.IsActive).OrderBy(c => c.SortOrder).ThenBy(c => c.Id);

    /// <summary>
    /// 品項只能放在啟用中的分類（v17），維持「上架品項的分類一定啟用」。
    /// 編輯時保留原本已停用的分類可以通過（品項必為下架），否則改其他欄位存檔時會被迫換分類。
    /// </summary>
    private async Task ValidateCategoryAsync(int categoryId, int? currentCategoryId)
    {
        if (categoryId == currentCategoryId)
        {
            return;
        }

        if (!await _db.MenuCategories.AnyAsync(c => c.Id == categoryId && c.IsActive))
        {
            ModelState.AddModelError(nameof(CreateMenuItemCommand.CategoryId), "分類不存在或已停用，請重新選擇");
        }
    }

    /// <summary>分類下拉選單：啟用中的分類，編輯時另含品項目前的分類（即使已停用）。</summary>
    private async Task SetCategoryOptionsAsync(int? currentCategoryId)
    {
        var categories = await _db.MenuCategories
            .Where(c => c.IsActive || c.Id == currentCategoryId)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Id)
            .ToListAsync();
        ViewData["CategoryOptions"] = categories
            .Select(c => new SelectListItem(c.IsActive ? c.Name : $"{c.Name}（已停用）", c.Id.ToString()))
            .ToList();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleActive(int id)
    {
        var item = await _db.MenuItems.Include(m => m.Category).SingleOrDefaultAsync(m => m.Id == id);
        if (item is null)
        {
            return NotFound();
        }

        if (!item.IsActive && !item.Category.IsActive)
        {
            TempData["Error"] = $"「{item.Name}」的分類「{item.Category.Name}」已停用，請先啟用分類，或編輯品項改到其他分類後再上架。";
            return RedirectToAction(nameof(Index));
        }

        item.IsActive = !item.IsActive;
        await _db.SaveChangesAsync();
        TempData["Success"] = item.IsActive ? "已上架。" : "已下架。";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public IActionResult CreateAddOn()
    {
        return View(new CreateAddOnCommand(string.Empty, 0));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateAddOn(CreateAddOnCommand command)
    {
        if (!ModelState.IsValid)
        {
            return View(command);
        }

        _db.AddOns.Add(new AddOn { Name = command.Name, Price = command.Price, IsActive = true });
        await _db.SaveChangesAsync();
        TempData["Success"] = "已新增加料。";
        return RedirectToAction(nameof(Index), null, "addons");
    }

    [HttpGet]
    public async Task<IActionResult> EditAddOn(int id)
    {
        var addOn = await _db.AddOns.FindAsync(id);
        if (addOn is null)
        {
            return NotFound();
        }

        return View(new UpdateAddOnCommand(addOn.Id, addOn.Name, addOn.Price));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditAddOn(UpdateAddOnCommand command)
    {
        if (!ModelState.IsValid)
        {
            return View(command);
        }

        var addOn = await _db.AddOns.FindAsync(command.Id);
        if (addOn is null)
        {
            return NotFound();
        }

        addOn.Name = command.Name;
        addOn.Price = command.Price;
        await _db.SaveChangesAsync();
        TempData["Success"] = "已更新加料。";
        return RedirectToAction(nameof(Index), null, "addons");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleAddOnActive(int id)
    {
        var addOn = await _db.AddOns.FindAsync(id);
        if (addOn is null)
        {
            return NotFound();
        }

        addOn.IsActive = !addOn.IsActive;
        await _db.SaveChangesAsync();
        TempData["Success"] = addOn.IsActive ? "已上架。" : "已下架。";
        return RedirectToAction(nameof(Index), null, "addons");
    }

    [HttpGet]
    public IActionResult CreateCategory()
    {
        return View(new CreateMenuCategoryCommand(string.Empty));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateCategory(CreateMenuCategoryCommand command)
    {
        command = command with { Name = command.Name?.Trim() ?? string.Empty };
        await ValidateUniqueCategoryNameAsync(command.Name, excludeId: null);
        if (!ModelState.IsValid)
        {
            return View(command);
        }

        // 新分類排在最後；店長再以上移調整
        var maxSortOrder = await _db.MenuCategories.MaxAsync(c => (int?)c.SortOrder) ?? -1;
        _db.MenuCategories.Add(new MenuCategory { Name = command.Name, SortOrder = maxSortOrder + 1, IsActive = true });
        await _db.SaveChangesAsync();
        TempData["Success"] = "已新增分類。";
        return RedirectToAction(nameof(Index), null, "categories");
    }

    [HttpGet]
    public async Task<IActionResult> EditCategory(int id)
    {
        var category = await _db.MenuCategories.FindAsync(id);
        if (category is null)
        {
            return NotFound();
        }

        return View(new UpdateMenuCategoryCommand(category.Id, category.Name));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditCategory(UpdateMenuCategoryCommand command)
    {
        command = command with { Name = command.Name?.Trim() ?? string.Empty };
        await ValidateUniqueCategoryNameAsync(command.Name, excludeId: command.Id);
        if (!ModelState.IsValid)
        {
            return View(command);
        }

        var category = await _db.MenuCategories.FindAsync(command.Id);
        if (category is null)
        {
            return NotFound();
        }

        category.Name = command.Name;
        await _db.SaveChangesAsync();
        TempData["Success"] = "已更新分類。";
        return RedirectToAction(nameof(Index), null, "categories");
    }

    /// <summary>
    /// 分類只能停用不能刪除（v17）。還有上架品項時擋下，避免品項在點餐頁無聲消失；
    /// 已下架的品項可留在停用分類中，日後啟用分類即可恢復。
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleCategoryActive(int id)
    {
        var category = await _db.MenuCategories.FindAsync(id);
        if (category is null)
        {
            return NotFound();
        }

        if (category.IsActive)
        {
            var activeItemCount = await _db.MenuItems.CountAsync(m => m.CategoryId == id && m.IsActive);
            if (activeItemCount > 0)
            {
                TempData["Error"] = $"分類「{category.Name}」還有 {activeItemCount} 個上架品項，請先將品項移到其他分類或下架，再停用分類。";
                return RedirectToAction(nameof(Index), null, "categories");
            }
        }

        category.IsActive = !category.IsActive;
        await _db.SaveChangesAsync();
        TempData["Success"] = category.IsActive ? "已啟用分類。" : "已停用分類。";
        return RedirectToAction(nameof(Index), null, "categories");
    }

    /// <summary>
    /// 分類拖曳排序（v40，原本為上移／下移按鈕）：送出「啟用中」分類的新順序；順序只影響點餐頁（只顯示啟用分類），
    /// 停用分類維持原位，重新啟用後回到原本位置。規則見 <see cref="ApplyDraggedOrder"/>。
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReorderCategories(int[] ids)
    {
        var categories = await _db.MenuCategories
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Id)
            .ToListAsync();
        if (!ApplyDraggedOrder(categories, ids, c => c.Id, c => c.IsActive, (c, order) => c.SortOrder = order))
        {
            return Conflict();
        }

        await _db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>
    /// 拖曳排序的共用規則：<paramref name="ids"/> 必須剛好是目前啟用中的那些，不多不少、不重複；
    /// 頁面開太久、別台裝置改過上下架時會對不上，回傳 false 讓前端還原並請使用者重新整理，避免依過期畫面亂排。
    /// 停用者留在原本的位置，啟用者依新順序填回啟用者原本占的位置，再整批重新編號 0..n
    /// （既有資料排序值重複也能正確排序）；呼叫端一次 SaveChanges 寫入，不會只改到一半。
    /// </summary>
    private static bool ApplyDraggedOrder<T>(List<T> ordered, int[] ids, Func<T, int> idOf, Func<T, bool> isActive, Action<T, int> setOrder)
    {
        var active = ordered.Where(isActive).ToList();
        if (ids.Length != active.Count || !ids.ToHashSet().SetEquals(active.Select(idOf)))
        {
            return false;
        }

        var byId = active.ToDictionary(idOf);
        var next = 0;
        var result = ordered.Select(x => isActive(x) ? byId[ids[next++]] : x).ToList();
        for (var i = 0; i < result.Count; i++)
        {
            setOrder(result[i], i);
        }
        return true;
    }

    /// <summary>分類名稱即點餐頁的分頁標籤，重複會分不出來，故不可重複（含已停用分類）。</summary>
    private async Task ValidateUniqueCategoryNameAsync(string name, int? excludeId)
    {
        if (string.IsNullOrEmpty(name))
        {
            return;
        }

        var isDuplicate = await _db.MenuCategories.AnyAsync(c => c.Name == name && (excludeId == null || c.Id != excludeId));
        if (isDuplicate)
        {
            ModelState.AddModelError(nameof(CreateMenuCategoryCommand.Name), "已有相同名稱的分類（含已停用），請改用其他名稱");
        }
    }

    // ── 備註快選選項（v21）：店長自行管理，點餐頁依品項分類顯示（共用＋該分類專屬） ──

    [HttpGet]
    public async Task<IActionResult> CreateQuickNote(int? categoryId)
    {
        await SetQuickNoteCategoryOptionsAsync(currentCategoryId: null);
        return View(new CreateQuickNoteCommand(string.Empty, categoryId));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateQuickNote(CreateQuickNoteCommand command)
    {
        command = command with { Text = command.Text?.Trim() ?? string.Empty };
        await ValidateQuickNoteAsync(command.Text, command.CategoryId, excludeId: null, currentCategoryId: null);
        if (!ModelState.IsValid)
        {
            await SetQuickNoteCategoryOptionsAsync(currentCategoryId: null);
            return View(command);
        }

        // 新選項排在最後；店長再以上移調整
        var maxSortOrder = await _db.QuickNotes.MaxAsync(n => (int?)n.SortOrder) ?? -1;
        _db.QuickNotes.Add(new QuickNote { Text = command.Text, CategoryId = command.CategoryId, SortOrder = maxSortOrder + 1 });
        await _db.SaveChangesAsync();
        TempData["Success"] = "已新增備註選項。";
        return RedirectToAction(nameof(Index), null, "notes");
    }

    [HttpGet]
    public async Task<IActionResult> EditQuickNote(int id)
    {
        var note = await _db.QuickNotes.FindAsync(id);
        if (note is null)
        {
            return NotFound();
        }

        await SetQuickNoteCategoryOptionsAsync(note.CategoryId);
        return View(new UpdateQuickNoteCommand(note.Id, note.Text, note.CategoryId));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditQuickNote(UpdateQuickNoteCommand command)
    {
        var note = await _db.QuickNotes.FindAsync(command.Id);
        if (note is null)
        {
            return NotFound();
        }

        command = command with { Text = command.Text?.Trim() ?? string.Empty };
        await ValidateQuickNoteAsync(command.Text, command.CategoryId, excludeId: note.Id, currentCategoryId: note.CategoryId);
        if (!ModelState.IsValid)
        {
            await SetQuickNoteCategoryOptionsAsync(note.CategoryId);
            return View(command);
        }

        note.Text = command.Text;
        note.CategoryId = command.CategoryId;
        await _db.SaveChangesAsync();
        TempData["Success"] = "已更新備註選項。";
        return RedirectToAction(nameof(Index), null, "notes");
    }

    /// <summary>
    /// 備註選項可直接刪除（v21）：訂單品項的備註存的是文字本身，不參照選項，刪除不影響歷史訂單。
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteQuickNote(int id)
    {
        var note = await _db.QuickNotes.FindAsync(id);
        if (note is null)
        {
            return NotFound();
        }

        _db.QuickNotes.Remove(note);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"已刪除備註選項「{note.Text}」。";
        return RedirectToAction(nameof(Index), null, "notes");
    }

    /// <summary>
    /// 與同一適用範圍（同分類，或同為共用）的上一個／下一個選項交換位置（direction：-1 上移、1 下移）。
    /// 交換後依新順序全部重新編號，即使排序值重複也能正確移動。
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MoveQuickNote(int id, int direction)
    {
        var notes = await _db.QuickNotes
            .OrderBy(n => n.SortOrder).ThenBy(n => n.Id)
            .ToListAsync();
        var index = notes.FindIndex(n => n.Id == id);
        if (index < 0)
        {
            return NotFound();
        }

        var step = Math.Sign(direction);
        var target = index + step;
        while (step != 0 && target >= 0 && target < notes.Count && notes[target].CategoryId != notes[index].CategoryId)
        {
            target += step;
        }

        if (step != 0 && target >= 0 && target < notes.Count)
        {
            (notes[index], notes[target]) = (notes[target], notes[index]);
            for (var i = 0; i < notes.Count; i++)
            {
                notes[i].SortOrder = i;
            }
            await _db.SaveChangesAsync();
        }

        return RedirectToAction(nameof(Index), null, "notes");
    }

    /// <summary>
    /// 備註選項的檢查（v21）：
    /// 1. 分類須為啟用中（編輯時保留原本已停用的分類可通過，同品項的做法）。
    /// 2. 同一分類在點餐頁看到的選項不可重複：專屬與專屬、專屬與共用都算重複，否則同一個按鈕會出現兩次。
    /// 3. 每個分類在點餐頁最多 MaxPerCategory 個（共用＋專屬）；新增或改成共用時，每個啟用中的分類都要符合。
    /// </summary>
    private async Task ValidateQuickNoteAsync(string text, int? categoryId, int? excludeId, int? currentCategoryId)
    {
        if (categoryId is not null && categoryId != currentCategoryId
            && !await _db.MenuCategories.AnyAsync(c => c.Id == categoryId && c.IsActive))
        {
            ModelState.AddModelError(nameof(CreateQuickNoteCommand.CategoryId), "分類不存在或已停用，請重新選擇");
            return;
        }

        var others = await _db.QuickNotes
            .Where(n => excludeId == null || n.Id != excludeId)
            .Select(n => new { n.Text, n.CategoryId })
            .ToListAsync();

        if (!string.IsNullOrEmpty(text)
            && others.Any(n => n.Text == text && (n.CategoryId == null || categoryId == null || n.CategoryId == categoryId)))
        {
            ModelState.AddModelError(nameof(CreateQuickNoteCommand.Text),
                categoryId == null
                    ? "已有相同文字的備註選項（共用或某個分類專屬），請改用其他文字"
                    : "此分類已有相同文字的備註選項（含共用選項），請改用其他文字");
            return;
        }

        var sharedCount = others.Count(n => n.CategoryId == null);
        if (categoryId is not null)
        {
            var total = sharedCount + others.Count(n => n.CategoryId == categoryId) + 1;
            if (total > QuickNoteLimits.MaxPerCategory)
            {
                ModelState.AddModelError(nameof(CreateQuickNoteCommand.CategoryId),
                    $"此分類在點餐頁最多 {QuickNoteLimits.MaxPerCategory} 個備註選項（含共用），請先刪除不常用的選項");
            }
            return;
        }

        var activeCategories = await ActiveCategories().Select(c => new { c.Id, c.Name }).ToListAsync();
        var full = activeCategories.FirstOrDefault(c => sharedCount + others.Count(n => n.CategoryId == c.Id) + 1 > QuickNoteLimits.MaxPerCategory);
        if (full is not null || sharedCount + 1 > QuickNoteLimits.MaxPerCategory)
        {
            ModelState.AddModelError(nameof(CreateQuickNoteCommand.CategoryId),
                full is null
                    ? $"共用選項最多 {QuickNoteLimits.MaxPerCategory} 個，請先刪除不常用的選項"
                    : $"分類「{full.Name}」在點餐頁最多 {QuickNoteLimits.MaxPerCategory} 個備註選項（含共用），請先刪除該分類不常用的選項，或改設為某個分類專屬");
        }
    }

    /// <summary>適用分類下拉：「所有分類共用」＋啟用中的分類，編輯時另含選項目前的分類（即使已停用）。</summary>
    private async Task SetQuickNoteCategoryOptionsAsync(int? currentCategoryId)
    {
        var categories = await _db.MenuCategories
            .Where(c => c.IsActive || c.Id == currentCategoryId)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Id)
            .ToListAsync();
        ViewData["QuickNoteCategoryOptions"] = categories
            .Select(c => new SelectListItem(c.IsActive ? c.Name : $"{c.Name}（已停用）", c.Id.ToString()))
            .Prepend(new SelectListItem("所有分類共用", string.Empty))
            .ToList();
    }
}
