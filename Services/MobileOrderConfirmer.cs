using ManTingEats.Data;
using ManTingEats.Models.Commands;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace ManTingEats.Services;

/// <summary>確認轉單結果；失敗時 Error 為可直接顯示給店員的訊息，點單維持原狀。</summary>
public sealed record ConfirmResult(bool Success, int? OrderId, string? Error, bool TargetClosed = false);

/// <summary>
/// 店員按「確認並出單」把手機點單轉成正式訂單（v44.1，spec §5）；加點則併入原訂單（v44.2）。
/// 品項以目前菜單重建，與店員點餐共用 <see cref="OrderItemFactory"/>；建單與撞號重試共用 <see cref="OrderCreator"/>。
/// </summary>
public sealed class MobileOrderConfirmer(AppDbContext db, OrderItemFactory f, OrderCreator c, ILogger<MobileOrderConfirmer> logger)
{
    public const string AlreadyHandledMessage = "這張點單已被處理";
    public const string ExpiredMessage = "這張點單已逾時";
    public const string RetryMessage = "確認失敗，請再按一次";
    /// <summary>加點的原單已結帳、作廢或不是內用（v44.2）；回傳時 <see cref="ConfirmResult.TargetClosed"/> 為 true。</summary>
    public const string TargetClosedMessage = "原單已結帳或無法加點";
    /// <summary>改開新單只給「原單已不能併入」的加點；原單仍可加點時要併入，不能用改開新單繞過（v44.2）。</summary>
    public const string ConfirmAsNewNotAllowedMessage = "這張點單不能改開新單，請按「確認並出單」";
    /// <summary>與 OrderController 的並行衝突訊息一致（v43.3）。</summary>
    public const string ConcurrencyConflictMessage = "訂單剛被其他裝置修改，請重新整理後再操作。";

    /// <summary>併單遇到版本衝突時最多嘗試次數：比照 OrderController.SaveWithOneRetryAsync，重讀重做一次。</summary>
    private const int MaxMergeAttempts = 2;

    private static string UnavailableMessage(string name) => $"『{name}』已下架或加料已停用，請刪除此單並請客人到櫃台點餐";

    public Task<ConfirmResult> ConfirmAsync(int mobileOrderId, int employeeId, DateTime utcNow) =>
        ConfirmCoreAsync(mobileOrderId, employeeId, utcNow, asNew: false);

    /// <summary>
    /// 改開新單（v44.2，spec §5 第 4 點）：加點的原單在確認前已結帳或作廢時，把這批品項轉成新的一張內用單（新單號），客人不必重點。
    /// 走與一般新單相同的建單流程；ResultOrderId 記新單，TargetOrderId 保留原單。
    /// </summary>
    public Task<ConfirmResult> ConfirmAsNewAsync(int mobileOrderId, int employeeId, DateTime utcNow) =>
        ConfirmCoreAsync(mobileOrderId, employeeId, utcNow, asNew: true);

    private async Task<ConfirmResult> ConfirmCoreAsync(int mobileOrderId, int employeeId, DateTime utcNow, bool asNew)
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

        // 已結帳、作廢都是訂單的終態（不會再變回未結帳），所以先查一次即可，不必放進建單交易
        if (asNew && (mobile.TargetOrderId is not { } closedTargetId
            || await db.Orders.AnyAsync(o => o.Id == closedTargetId && o.Status == OrderStatus.Open && o.Channel == OrderChannel.DineIn)))
            return Fail(ConfirmAsNewNotAllowedMessage);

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
                ComposeNote(line, mobile.IsPackaging),
                line.SpiceLevel,
                line.AddOns.Select(a => new AddOnSelectionCommand(a.AddOnId, a.Quantity)).ToList()));
            // 品項改成不能加料時，Factory 會默默略過加料；顧客點的加料做不到，同樣請客人到櫃台
            if (item is null || item.AddOns.Count != line.AddOns.Count) return Fail(UnavailableMessage(line.MenuItemName));
            built.Add(item);
        }

        // 限內用（v47）：顧客送出外帶後店長才把品項改成限內用，依當下菜單重驗，比照下架請客人到櫃台。
        // 放在下架檢查之後：兩者同時成立時以下架訊息為準（內用也點不到，改內用也沒用）。
        // 改開新單一律內用、加點併入內用單，都不檢查
        if (!asNew && mobile.TargetOrderId is null && mobile.Channel == OrderChannel.Takeout)
        {
            var menus = await db.MenuItems.AsNoTracking().Where(m => menuIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id);
            if (DineInOnlyRule.TakeoutViolationNames(mobile.Items.Select(i => menus[i.MenuItemId])) is { } dineInOnlyNames)
                return Fail(DineInOnlyRule.MobileConfirmMessage(dineInOnlyNames));
        }

        if (!asNew && mobile.TargetOrderId is { } targetOrderId) return await MergeAsync(mobile, targetOrderId, built, employeeId, utcNow);

        // 價格以確認當下的菜單為準（spec §5 第 8 點），總額上限也照目前價格檢查
        var total = built.Sum(i => i.Subtotal);
        if (total > OrderLimits.MaxOrderTotal)
            return Fail($"訂單總額不可超過 ${OrderLimits.MaxOrderTotal:N0}，請刪除此單並請客人到櫃台點餐");

        try
        {
            // 改開新單一律內用（加點送出時已強制內用，這裡明寫以免依賴資料）；打包備註已在 ComposeNote 帶上
            var created = await c.CreateAsync(asNew ? OrderChannel.DineIn : mobile.Channel, tableNumber: null, employeeId, mobile.SubmittedAt, async order =>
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
            return await LostRaceAsync(mobileOrderId, mobile.ExpiresAt, utcNow);
        }
    }

    /// <summary>
    /// 加點：把這批品項併入原訂單、沿用原單號（v44.2，spec §5 第 4 點）。
    /// 條件式更新（Pending→Confirmed）與併單在同一個交易，任一步失敗整筆回滾，不會一半併入。
    /// 店員可能同時在 iPad 修改原單：以 Order.Version 並行控制，衝突時比照 OrderController.SaveWithOneRetryAsync
    /// 清掉追蹤中的實體、重讀原單重做一次；第二次仍衝突才請店員重新整理。
    /// </summary>
    private async Task<ConfirmResult> MergeAsync(MobileOrder mobile, int targetOrderId, List<OrderItem> built, int employeeId, DateTime utcNow)
    {
        var mobileOrderId = mobile.Id;
        var expiresAt = mobile.ExpiresAt;
        for (var attempt = 1; ; attempt++)
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var order = await db.Orders
                .Include(o => o.Items).ThenInclude(i => i.AddOns)
                .SingleOrDefaultAsync(o => o.Id == targetOrderId);
            // 送出時驗證過，但確認前原單可能剛好被結帳或作廢（時間差）：不併入，留給「改開新單」處理
            if (order is null || order.Status != OrderStatus.Open || order.Channel != OrderChannel.DineIn)
                return new ConfirmResult(false, null, TargetClosedMessage, TargetClosed: true);

            // 與店員加點同一規則：上限以「原單尚未出單」加「這次」的品項列數計
            var pendingCount = order.Items.Count(i => !i.IsPrinted);
            if (pendingCount + built.Count > OrderLimits.MaxPendingItems)
                return Fail($"待出單最多 {OrderLimits.MaxPendingItems} 種品項（原單尚有 {pendingCount} 種未出單），請先在 iPad 出單後再確認");

            var total = order.Items.Sum(i => i.Subtotal) + built.Sum(i => i.Subtotal);
            if (total > OrderLimits.MaxOrderTotal)
                return Fail($"訂單總額不可超過 ${OrderLimits.MaxOrderTotal:N0}，請刪除此單並請客人到櫃台點餐");

            var affected = await db.MobileOrders
                .Where(o => o.Id == mobileOrderId && o.Status == MobileOrderStatus.Pending && o.ExpiresAt > utcNow)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(o => o.Status, MobileOrderStatus.Confirmed)
                    .SetProperty(o => o.ConfirmedByEmployeeId, employeeId)
                    .SetProperty(o => o.ConfirmedAt, utcNow)
                    .SetProperty(o => o.ResultOrderId, targetOrderId));
            if (affected == 0)
            {
                await tx.RollbackAsync();
                return await LostRaceAsync(mobileOrderId, expiresAt, utcNow);
            }

            // 重試時已清掉追蹤，品項每輪都給新的實體
            foreach (var item in built) order.Items.Add(Clone(item));
            order.TotalAmount = total;
            try
            {
                await db.SaveChangesAsync();
                await tx.CommitAsync();
                return new ConfirmResult(true, targetOrderId, null);
            }
            catch (DbUpdateConcurrencyException)
            {
                // 並行衝突是預期中的情況（店員同時在 iPad 改原單），比照 OrderController.LogConcurrencyConflict 記 Information 供事後查詢
                logger.LogInformation("訂單 {OrderId} 併入手機點單 {MobileOrderId} 時已被其他裝置修改，本次未存檔（第 {Attempt}/{MaxAttempts} 次）",
                    targetOrderId, mobileOrderId, attempt, MaxMergeAttempts);
                // 回滾連同上面的條件式更新一起撤銷，點單維持待確認
                await tx.RollbackAsync();
                if (attempt >= MaxMergeAttempts) return Fail(ConcurrencyConflictMessage);
                db.ChangeTracker.Clear();
            }
        }
    }

    /// <summary>條件式更新沒搶到：若是剛好被逾時清理（或到期）擋下，要說「已逾時」；其餘才是被別人確認／刪除。</summary>
    private async Task<ConfirmResult> LostRaceAsync(int mobileOrderId, DateTime expiresAt, DateTime utcNow)
    {
        var status = await db.MobileOrders.AsNoTracking().Where(o => o.Id == mobileOrderId).Select(o => (MobileOrderStatus?)o.Status).SingleOrDefaultAsync();
        return Fail(status == MobileOrderStatus.Expired || (status == MobileOrderStatus.Pending && expiresAt <= utcNow)
            ? ExpiredMessage
            : AlreadyHandledMessage);
    }

    /// <summary>
    /// 出單備註：快選以「、」連接（送出時已組好），有顧客備註時接「顧客備註：xxx」，各段以「；」分隔（Global Constraints）。
    /// 打包加點（v44.2）在最後加「打包」，廚房才知道這批要裝袋；送出時已為它預留 3 字，不會超過 OrderItem.Note 上限。
    /// </summary>
    private static string? ComposeNote(MobileOrderItem line, bool isPackaging)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(line.QuickNotes)) parts.Add(line.QuickNotes);
        if (!string.IsNullOrEmpty(line.CustomerNote)) parts.Add("顧客備註：" + line.CustomerNote);
        if (isPackaging) parts.Add("打包");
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
