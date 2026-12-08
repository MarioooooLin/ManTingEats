using ManTingEats.Data;
using ManTingEats.Models.Commands;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace ManTingEats.Services;

/// <summary>確認轉單結果；失敗時 Error 為可直接顯示給店員的訊息，點單維持原狀。</summary>
public sealed record ConfirmResult(bool Success, int? OrderId, string? Error);

/// <summary>
/// 店員按「確認並出單」把手機點單轉成正式訂單（v44.1，spec §5）。
/// 品項以目前菜單重建，與店員點餐共用 <see cref="OrderItemFactory"/>；建單與撞號重試共用 <see cref="OrderCreator"/>。
/// </summary>
public sealed class MobileOrderConfirmer(AppDbContext db, OrderItemFactory f, OrderCreator c)
{
    public const string AlreadyHandledMessage = "這張點單已被處理";
    public const string ExpiredMessage = "這張點單已逾時";
    public const string RetryMessage = "確認失敗，請再按一次";
    public const string MergeNotSupportedMessage = "加點功能尚未開放";

    private static string UnavailableMessage(string name) => $"『{name}』已下架或加料已停用，請刪除此單並請客人到櫃台點餐";

    public async Task<ConfirmResult> ConfirmAsync(int mobileOrderId, int employeeId, DateTime utcNow)
    {
        var mobile = await db.MobileOrders
            .Include(o => o.Items).ThenInclude(i => i.AddOns)
            .SingleOrDefaultAsync(o => o.Id == mobileOrderId);
        // 這裡只是先擋明顯的情況、給出較精確的訊息；真正保證「只成功一次」的是 beforeSave 內的條件式更新
        if (mobile is null) return Fail(AlreadyHandledMessage);
        // 佇列每 10 秒就會把逾時單改成 Expired，店員多半是遇到這種情形；要說「已逾時」，不要誤導成別人處理了
        if (mobile.Status == MobileOrderStatus.Expired) return Fail(ExpiredMessage);
        if (mobile.Status != MobileOrderStatus.Pending) return Fail(AlreadyHandledMessage);
        if (mobile.ExpiresAt <= utcNow) return Fail(ExpiredMessage);
        // 加點併入原訂單是 v44.2；v44.1 不會產生帶目標訂單的點單，萬一出現也不要誤開成新單
        if (mobile.TargetOrderId is not null) return Fail(MergeNotSupportedMessage);

        if (mobile.Items.Count > OrderLimits.MaxPendingItems)
            return Fail($"待出單最多 {OrderLimits.MaxPendingItems} 種品項，請刪除此單並請客人到櫃台點餐");

        // OrderItemFactory 沿用店員點餐規則，只看品項本身是否上架；手機端另外要求分類也啟用（與送出時的檢查一致），
        // 在這裡補查，不改動店員點餐的行為
        var menuIds = mobile.Items.Select(i => i.MenuItemId).Distinct().ToList();
        var activeCategoryItemIds = await db.MenuItems
            .Where(m => menuIds.Contains(m.Id) && m.Category.IsActive)
            .Select(m => m.Id)
            .ToListAsync();

        var built = new List<OrderItem>();
        foreach (var line in mobile.Items)
        {
            if (!activeCategoryItemIds.Contains(line.MenuItemId)) return Fail(UnavailableMessage(line.MenuItemName));

            var (item, _) = await f.BuildAsync(new AddOrderItemCommand(
                line.MenuItemId,
                line.Quantity,
                ComposeNote(line),
                line.SpiceLevel,
                line.AddOns.Select(a => new AddOnSelectionCommand(a.AddOnId, a.Quantity)).ToList()));
            // 品項改成不能加料時，Factory 會默默略過加料；顧客點的加料做不到，同樣請客人到櫃台
            if (item is null || item.AddOns.Count != line.AddOns.Count) return Fail(UnavailableMessage(line.MenuItemName));
            built.Add(item);
        }

        // 價格以確認當下的菜單為準（spec §5 第 8 點），總額上限也照目前價格檢查
        var total = built.Sum(i => i.Subtotal);
        if (total > OrderLimits.MaxOrderTotal)
            return Fail($"訂單總額不可超過 ${OrderLimits.MaxOrderTotal:N0}，請刪除此單並請客人到櫃台點餐");

        try
        {
            var created = await c.CreateAsync(mobile.Channel, tableNumber: null, employeeId, mobile.SubmittedAt, async order =>
            {
                // 撞號重試時每輪都是新的訂單物件，品項也要給新的實體；重用上一輪已被移出 context 的實體容易殘留追蹤狀態
                foreach (var item in built) order.Items.Add(Clone(item));
                order.TotalAmount = total;

                // 兩台 iPad 同時按：只有把 Pending 改成 Confirmed 的那一台能繼續。
                // OrderCreator 有 beforeSave 時每輪嘗試都在交易內，撞號回滾會連這個更新一起撤銷，點單不會被留在已確認卻沒有訂單
                var affected = await db.MobileOrders
                    .Where(o => o.Id == mobileOrderId && o.Status == MobileOrderStatus.Pending && o.ExpiresAt > utcNow)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(o => o.Status, MobileOrderStatus.Confirmed)
                        .SetProperty(o => o.ConfirmedByEmployeeId, employeeId)
                        .SetProperty(o => o.ConfirmedAt, utcNow));
                if (affected == 0) throw new AlreadyHandledException();

                // 新訂單的 Id 要存檔後才知道，用導覽屬性讓同一次 SaveChanges 回填 ResultOrderId；
                // 追蹤中的 Status 仍是 Pending 且未標記修改，不會蓋掉上面的條件式更新
                mobile.ResultOrder = order;
            });
            return created is null ? Fail(RetryMessage) : new ConfirmResult(true, created.Id, null);
        }
        catch (AlreadyHandledException)
        {
            // 條件式更新沒搶到：若是剛好被逾時清理（或到期）擋下，要說「已逾時」；其餘才是被別人確認／刪除
            var status = await db.MobileOrders.AsNoTracking().Where(o => o.Id == mobileOrderId).Select(o => (MobileOrderStatus?)o.Status).SingleOrDefaultAsync();
            return Fail(status == MobileOrderStatus.Expired || (status == MobileOrderStatus.Pending && mobile.ExpiresAt <= utcNow)
                ? ExpiredMessage
                : AlreadyHandledMessage);
        }
    }

    /// <summary>
    /// 出單備註：快選以「、」連接（送出時已組好），有顧客備註時接「顧客備註：xxx」，各段以「；」分隔（Global Constraints）。
    /// 「打包」段為 v44.2 加點才有。
    /// </summary>
    private static string? ComposeNote(MobileOrderItem line)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(line.QuickNotes)) parts.Add(line.QuickNotes);
        if (!string.IsNullOrEmpty(line.CustomerNote)) parts.Add("顧客備註：" + line.CustomerNote);
        return parts.Count == 0 ? null : string.Join("；", parts);
    }

    private static OrderItem Clone(OrderItem source)
    {
        var item = new OrderItem
        {
            MenuItemId = source.MenuItemId,
            UnitPrice = source.UnitPrice,
            Quantity = source.Quantity,
            Note = source.Note,
            SpiceLevel = source.SpiceLevel
        };
        foreach (var a in source.AddOns)
        {
            item.AddOns.Add(new OrderItemAddOn { AddOnId = a.AddOnId, AddOnName = a.AddOnName, UnitPrice = a.UnitPrice, Quantity = a.Quantity });
        }
        return item;
    }

    private static ConfirmResult Fail(string error) => new(false, null, error);

    /// <summary>beforeSave 內條件式更新失敗時用來中止建單；OrderCreator 會回滾交易後原樣丟出。</summary>
    private sealed class AlreadyHandledException : Exception;
}
