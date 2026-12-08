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
            var addOnIds = c.AddOns.Select(a => a.AddOnId).Distinct().ToList();
            var activeAddOns = await db.AddOns.Where(a => addOnIds.Contains(a.Id) && a.IsActive).ToListAsync();
            if (activeAddOns.Count != addOnIds.Count)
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
}
