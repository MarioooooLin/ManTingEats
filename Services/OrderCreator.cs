using ManTingEats.Data;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ManTingEats.Services;

/// <summary>
/// 建立正式訂單並配發營業日單號（v44.1 從 OrderController.Create 抽出）：店員開單與手機點單確認轉單共用同一套取號與撞號重試。
/// </summary>
public sealed class OrderCreator(AppDbContext db, ILogger<OrderCreator> log)
{
    private const int MaxAttempts = 3;

    /// <summary>
    /// 建立訂單並存檔，成功回傳訂單；撞號重試 3 次仍失敗回 null。
    /// <paramref name="beforeSave"/> 讓呼叫端在同一次存檔內加入品項、更新點單；有提供時每次嘗試包在一個交易內，
    /// 撞號時整筆回滾（含呼叫端在 beforeSave 直接對資料庫做的更新），下一輪重新呼叫 beforeSave。
    /// beforeSave 丟出的例外會回滾後原樣往外丟，由呼叫端處理。
    /// </summary>
    public async Task<Order?> CreateAsync(OrderChannel channel, string? tableNumber, int employeeId, DateTime? submittedAt,
        Func<Order, Task>? beforeSave = null)
    {
        // 取號與存檔之間，另一台裝置可能搶先拿走同一個單號；資料庫的 (營業日, 單號) 唯一限制會擋下，
        // 這裡重取單號重試，最多 3 次（v43.3）
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            // 店員開單（沒有 beforeSave）只有一筆 INSERT，SaveChanges 本身就是原子的，不另開交易，維持原本行為
            await using IDbContextTransaction? tx = beforeSave is null ? null : await db.Database.BeginTransactionAsync();
            var order = new Order
            {
                Channel = channel,
                TableNumber = channel == OrderChannel.DineIn ? tableNumber : null,
                Status = OrderStatus.Open,
                TotalAmount = 0,
                BusinessDate = TaipeiTime.BusinessToday,
                DailyNumber = await GetNextDailyNumberAsync(),
                CreatedByEmployeeId = employeeId,
                SubmittedAt = submittedAt
            };
            db.Orders.Add(order);
            try
            {
                if (beforeSave is not null)
                {
                    await beforeSave(order);
                }
                await db.SaveChangesAsync();
                if (tx is not null)
                {
                    await tx.CommitAsync();
                }
                return order;
            }
            catch (DbUpdateException ex) when (ex is not DbUpdateConcurrencyException)
            {
                if (tx is not null)
                {
                    await tx.RollbackAsync();
                }
                // 失敗的訂單要從 context 移除，否則下一輪存檔會再送出舊單號
                Detach(order);
                log.LogWarning(ex, "開單單號 #{DailyNumber} 已被其他裝置使用，第 {Attempt}/{Max} 次嘗試失敗",
                    order.DailyNumber, attempt, MaxAttempts);
            }
            catch
            {
                // 其他錯誤（含 beforeSave 刻意中止）不重試：交易隨 tx 釋放自動回滾，訂單從 context 移除後原樣往外丟
                Detach(order);
                throw;
            }
        }

        return null;
    }

    /// <summary>連同 beforeSave 加入的品項與加料一起移除；只移除訂單本身的話，品項仍會留在 context 被下一輪存檔送出。</summary>
    private void Detach(Order order)
    {
        foreach (var item in order.Items.ToList())
        {
            foreach (var addOn in item.AddOns.ToList())
            {
                db.Entry(addOn).State = EntityState.Detached;
            }
            db.Entry(item).State = EntityState.Detached;
        }
        db.Entry(order).State = EntityState.Detached;
    }

    /// <summary>以營業日（06:00 切換，v9）計算本營業日下一個流水號；跨午夜營業時單號不會歸零。</summary>
    private async Task<int> GetNextDailyNumberAsync()
    {
        var maxDailyNumber = await db.Orders
            .Where(o => o.BusinessDate == TaipeiTime.BusinessToday)
            .Select(o => (int?)o.DailyNumber)
            .MaxAsync();

        return (maxDailyNumber ?? 0) + 1;
    }
}
