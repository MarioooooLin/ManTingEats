using ManTingEats.Data;
using ManTingEats.Models.Commands;
using ManTingEats.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace ManTingEats.Services;

/// <summary>
/// 依點餐內容建立一筆訂單品項（v44.1 從 OrderController 抽出）：店員加點與手機點單確認轉單共用同一套驗證與計價，
/// 價格一律取目前菜單，避免兩條路徑的規則日後各自走樣。
/// </summary>
public sealed class OrderItemFactory(AppDbContext db)
{
    /// <summary>依點餐內容建立一筆品項（含加料），只建物件不存檔；品項下架或加料停用時回傳錯誤訊息。</summary>
    public async Task<(OrderItem? Item, string? Error)> BuildAsync(AddOrderItemCommand c)
    {
        var menuItem = await db.MenuItems.SingleOrDefaultAsync(m => m.Id == c.MenuItemId && m.IsActive);
        if (menuItem is null)
        {
            return (null, "品項不存在或已下架，請重新選擇。");
        }

        // 客製化品項也可點多份（v10）：辣度、加料、備註套用到每一份，加料數量為每份的量
        var newItem = new OrderItem
        {
            MenuItemId = menuItem.Id,
            UnitPrice = menuItem.Price,
            Quantity = c.Quantity,
            Note = TextInput.Clean(c.Note),
            SpiceLevel = menuItem.SupportsSpiceLevel ? (c.SpiceLevel ?? OrderLimits.DefaultSpiceLevel) : null
        };

        if (menuItem.SupportsAddOns && c.AddOns is { Count: > 0 })
        {
            var activeAddOns = await LoadActiveAddOnsAsync(c.AddOns.Select(a => a.AddOnId).Distinct().ToList());
            if (activeAddOns is null)
            {
                return (null, $"{menuItem.Name} 的部分加料已下架，請重新選擇。");
            }

            foreach (var selection in c.AddOns)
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

    /// <summary>
    /// 修改已送出的品項（v46）：直接改 item（含加料增刪），只改物件不存檔；不處理改單快照與出單狀態，由呼叫端決定。
    /// 不合規則時回傳錯誤訊息且 item 不變。品項單價與原有加料的價格維持下單時的快照，只有新加的加料用目前價格。
    /// </summary>
    public async Task<string?> ApplyEditAsync(OrderItem item, EditOrderItemCommand c)
    {
        // 不加 IsActive 條件：下架品項仍要能減份數、改備註、拿掉加料，是否可加量在下方另外判斷
        var menuItem = await db.MenuItems.SingleOrDefaultAsync(m => m.Id == item.MenuItemId);
        if (menuItem is null)
        {
            return "品項不存在，請重新整理後再操作。";
        }

        // 表單驗證之外再擋一次：服務也可能被其他路徑呼叫，份數 0 會變成沒有內容的一道
        if (c.Quantity is < 1 or > OrderLimits.MaxQuantity)
        {
            return "數量需介於 1 到 99";
        }

        if (!menuItem.IsActive && c.Quantity > item.Quantity)
        {
            return $"{menuItem.Name} 已下架，份數只能減少。";
        }

        var selections = c.AddOns ?? [];
        if (selections.Any(a => a.Quantity is < 1 or > OrderLimits.MaxQuantity))
        {
            return "加料數量需介於 1 到 99";
        }

        // 同一加料重複送來時合併數量，避免同一道出現兩列相同加料
        var requested = selections
            .GroupBy(a => a.AddOnId)
            .ToDictionary(g => g.Key, g => Math.Min(g.Sum(a => a.Quantity), OrderLimits.MaxQuantity));
        var existing = item.AddOns.GroupBy(a => a.AddOnId).ToDictionary(g => g.Key, g => g.ToList());
        var newIds = requested.Keys.Where(id => !existing.ContainsKey(id)).ToList();
        var increasedIds = requested
            .Where(r => existing.TryGetValue(r.Key, out var rows) && r.Value > rows.Sum(a => a.Quantity))
            .Select(r => r.Key)
            .ToList();

        List<AddOn> newAddOns = [];
        if (newIds.Count > 0 || increasedIds.Count > 0)
        {
            // 新加或加量都要品項與加料目前仍可供應；只保留、減量、拿掉則不受下架或停用影響
            if (!menuItem.IsActive)
            {
                return $"{menuItem.Name} 已下架，加料只能減量或拿掉。";
            }
            if (!menuItem.SupportsAddOns)
            {
                return $"{menuItem.Name} 目前不開放加料，原有加料只能減量或拿掉。";
            }
            var activeAddOns = await LoadActiveAddOnsAsync(newIds.Concat(increasedIds).ToList());
            if (activeAddOns is null)
            {
                return $"{menuItem.Name} 的部分加料已停用，原有的只能減量或拿掉，請重新選擇。";
            }
            newAddOns = activeAddOns.Where(a => newIds.Contains(a.Id)).ToList();
        }

        item.Quantity = c.Quantity;
        item.Note = TextInput.Clean(c.Note);
        // 原本不可調辣度的品項（null）忽略送來的辣度，避免改出菜單不允許的辣度
        if (item.SpiceLevel is not null && c.SpiceLevel is not null)
        {
            item.SpiceLevel = c.SpiceLevel;
        }

        foreach (var (addOnId, rows) in existing)
        {
            // 原有加料維持下單時的名稱與價格，只改數量；同一加料有多列時（舊資料）併入第一列，
            // 名稱與價格以第一列的快照為準，其餘列（可能價格不同）一併刪除，小計依第一列價格重算
            var kept = requested.TryGetValue(addOnId, out var quantity) ? rows[0] : null;
            foreach (var row in rows.Where(r => r != kept))
            {
                item.AddOns.Remove(row);
                db.OrderItemAddOns.Remove(row);
            }
            if (kept is not null)
            {
                kept.Quantity = quantity;
            }
        }

        foreach (var addOn in newAddOns)
        {
            item.AddOns.Add(new OrderItemAddOn
            {
                AddOnId = addOn.Id,
                AddOnName = addOn.Name,
                UnitPrice = addOn.Price,
                Quantity = requested[addOn.Id]
            });
        }

        return null;
    }

    /// <summary>讀取指定的加料（不可重複）；任一筆不存在或已停用時回傳 null。加點與修改共用，兩條路徑的停用判斷才不會走樣。</summary>
    private async Task<List<AddOn>?> LoadActiveAddOnsAsync(IReadOnlyCollection<int> addOnIds)
    {
        var activeAddOns = await db.AddOns.Where(a => addOnIds.Contains(a.Id) && a.IsActive).ToListAsync();
        return activeAddOns.Count == addOnIds.Count ? activeAddOns : null;
    }
}
