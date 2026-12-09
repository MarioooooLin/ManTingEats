using ManTingEats.Models.Commands;
using ManTingEats.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace ManTingEats.Data;

public sealed class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<MenuItem> MenuItems => Set<MenuItem>();
    public DbSet<MenuCategory> MenuCategories => Set<MenuCategory>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<AddOn> AddOns => Set<AddOn>();
    public DbSet<OrderItemAddOn> OrderItemAddOns => Set<OrderItemAddOn>();
    public DbSet<DailyClosing> DailyClosings => Set<DailyClosing>();
    public DbSet<DailyClosingDeliveryItem> DailyClosingDeliveryItems => Set<DailyClosingDeliveryItem>();
    public DbSet<QuickNote> QuickNotes => Set<QuickNote>();
    public DbSet<StaffMeal> StaffMeals => Set<StaffMeal>();
    public DbSet<StaffMealItem> StaffMealItems => Set<StaffMealItem>();
    public DbSet<DayInfo> DayInfos => Set<DayInfo>();
    public DbSet<EventTag> EventTags => Set<EventTag>();
    public DbSet<DayInfoEventTag> DayInfoEventTags => Set<DayInfoEventTag>();
    public DbSet<MobileOrder> MobileOrders => Set<MobileOrder>();
    public DbSet<MobileOrderItem> MobileOrderItems => Set<MobileOrderItem>();
    public DbSet<MobileOrderItemAddOn> MobileOrderItemAddOns => Set<MobileOrderItemAddOn>();
    public DbSet<MobileOrderBlock> MobileOrderBlocks => Set<MobileOrderBlock>();
    public DbSet<AppSetting> AppSettings => Set<AppSetting>();

    // 覆寫帶 acceptAllChangesOnSuccess 的版本：無參數的 SaveChanges／SaveChangesAsync 也會轉呼叫這兩個，一處涵蓋所有存檔路徑
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        BumpOrderVersions();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        BumpOrderVersions();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// 訂單版本號 +1（v43.3）：統一在這裡處理，各動作不必記得自己加，也不會漏掉只改品項或加料的情況。
    /// 品項、加料有新增／修改／刪除時，所屬訂單也算被修改；同一次存檔每張訂單只 +1。
    /// 新增或刪除中的訂單本身不處理（新單從 0 開始，刪掉的不需要版本）。
    /// </summary>
    private void BumpOrderVersions()
    {
        ChangeTracker.DetectChanges();
        var orders = new HashSet<Order>();
        // 先複製成清單：下方 Find 可能載入新實體，邊列舉邊追蹤會出錯
        foreach (var entry in ChangeTracker.Entries().ToList())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }
            var order = entry.Entity switch
            {
                Order o when entry.State == EntityState.Modified => o,
                OrderItem item => OrderOf(item),
                // 加料只記品項編號，要經由品項找到訂單；品項沒被追蹤時 Find 會從資料庫載入
                OrderItemAddOn addOn => addOn.OrderItem is { } parent ? OrderOf(parent)
                    : OrderItems.Find(addOn.OrderItemId) is { } loaded ? OrderOf(loaded) : null,
                _ => null
            };
            if (order is not null)
            {
                orders.Add(order);
            }
        }

        foreach (var order in orders)
        {
            if (Entry(order).State is EntityState.Added or EntityState.Deleted)
            {
                continue;
            }
            order.Version++;
        }
    }

    /// <summary>品項所屬訂單：導覽屬性有值就直接用（新單的編號還是暫時值），否則用 Find——先找追蹤中的，沒有才查資料庫。</summary>
    private Order? OrderOf(OrderItem item) => item.Order ?? Orders.Find(item.OrderId);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Employee>(entity =>
        {
            entity.HasIndex(e => e.Username).IsUnique();
            entity.Property(e => e.Username).HasMaxLength(50);
            entity.Property(e => e.SecurityStamp).HasMaxLength(64);
        });

        modelBuilder.Entity<MenuItem>(entity =>
        {
            entity.Property(e => e.Name).HasMaxLength(100);
            entity.Property(e => e.Price).HasPrecision(10, 2);
            // 品項編號（v35）不可重複；未設定（NULL）可以有很多個
            entity.HasIndex(e => e.Code).IsUnique();

            // 分類只能停用不能刪除（v17），Restrict 防止誤刪分類連帶刪除品項
            entity.HasOne(e => e.Category)
                .WithMany(c => c.MenuItems)
                .HasForeignKey(e => e.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<MenuCategory>(entity =>
        {
            // 分類名稱即點餐頁分頁標籤，重複會分不出來（含已停用的分類）
            entity.HasIndex(e => e.Name).IsUnique();
            entity.Property(e => e.Name).HasMaxLength(20);
        });

        modelBuilder.Entity<QuickNote>(entity =>
        {
            entity.Property(e => e.Text).HasMaxLength(QuickNoteLimits.MaxTextLength);
            // 分類只能停用不能刪除（v17），不會有孤兒選項；仍設 Restrict 以免誤刪分類時連帶刪掉選項
            entity.HasOne(e => e.Category)
                .WithMany()
                .HasForeignKey(e => e.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Order>(entity =>
        {
            entity.Property(e => e.TableNumber).HasMaxLength(20);
            entity.Property(e => e.TotalAmount).HasPrecision(10, 2);
            entity.Property(e => e.VoidReason).HasMaxLength(200);
            entity.Property(e => e.DiscountAmount).HasPrecision(10, 2);
            entity.Property(e => e.DiscountNote).HasMaxLength(100);
            // 營業日只有日期；同營業日單號不可重複，兩台同時開單撞號時由資料庫擋下（v43.3）
            entity.Property(e => e.BusinessDate).HasColumnType("date");
            entity.HasIndex(e => new { e.BusinessDate, e.DailyNumber }).IsUnique();
            // 存檔時比對版本號，讀取後被別台裝置改過就丟 DbUpdateConcurrencyException（v43.3）
            entity.Property(e => e.Version).IsConcurrencyToken();

            entity.HasOne(e => e.DiscountedByEmployee)
                .WithMany()
                .HasForeignKey(e => e.DiscountedByEmployeeId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.CreatedByEmployee)
                .WithMany(e => e.CreatedOrders)
                .HasForeignKey(e => e.CreatedByEmployeeId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.VoidedByEmployee)
                .WithMany()
                .HasForeignKey(e => e.VoidedByEmployeeId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OrderItem>(entity =>
        {
            entity.Property(e => e.UnitPrice).HasPrecision(10, 2);
            entity.Property(e => e.Note).HasMaxLength(100);
            // 原內容 JSON 長度隨加料數變動，用 text 不設長度，避免加料多時被截斷（v46）
            entity.Property(e => e.PrintedSnapshot).HasColumnType("text");

            entity.HasOne(e => e.Order)
                .WithMany(o => o.Items)
                .HasForeignKey(e => e.OrderId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.MenuItem)
                .WithMany(m => m.OrderItems)
                .HasForeignKey(e => e.MenuItemId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AddOn>(entity =>
        {
            entity.Property(e => e.Name).HasMaxLength(50);
            entity.Property(e => e.Price).HasPrecision(10, 2);
        });

        modelBuilder.Entity<OrderItemAddOn>(entity =>
        {
            entity.Property(e => e.AddOnName).HasMaxLength(50);
            entity.Property(e => e.UnitPrice).HasPrecision(10, 2);

            entity.HasOne(e => e.OrderItem)
                .WithMany(o => o.AddOns)
                .HasForeignKey(e => e.OrderItemId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.AddOn)
                .WithMany(a => a.OrderItemAddOns)
                .HasForeignKey(e => e.AddOnId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Reservation>(entity =>
        {
            entity.Property(e => e.CustomerName).HasMaxLength(100);
            entity.Property(e => e.PhoneNumber).HasMaxLength(20);
        });

        modelBuilder.Entity<StaffMeal>(entity =>
        {
            // 員工餐（v41）：員工帳號只停用不刪，故 Restrict；成本（v42）只記在員工餐本身，不再連到支出
            entity.Property(e => e.Cost).HasPrecision(10, 2);
            entity.HasOne(e => e.CostFilledByEmployee)
                .WithMany()
                .HasForeignKey(e => e.CostFilledByEmployeeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.CreatedByEmployee)
                .WithMany()
                .HasForeignKey(e => e.CreatedByEmployeeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => e.BusinessDate);
        });
        modelBuilder.Entity<StaffMealItem>(entity =>
        {
            entity.Property(e => e.MenuItemName).HasMaxLength(100);
            entity.HasOne(e => e.StaffMeal)
                .WithMany(m => m.Items)
                .HasForeignKey(e => e.StaffMealId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.MenuItem)
                .WithMany()
                .HasForeignKey(e => e.MenuItemId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<DayInfo>(entity =>
        {
            // 營業日資訊（v45）：每個營業日一筆；員工只停用不刪，故 Restrict
            entity.Property(e => e.BusinessDate).HasColumnType("date");
            entity.HasIndex(e => e.BusinessDate).IsUnique();
            entity.HasOne(e => e.UpdatedByEmployee)
                .WithMany()
                .HasForeignKey(e => e.UpdatedByEmployeeId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<EventTag>(entity =>
        {
            entity.Property(e => e.Name).HasMaxLength(20);
            entity.HasIndex(e => e.Name).IsUnique();
            // 預設標籤（v45）：Id 固定，日後新增的標籤由資料庫自動編號
            entity.HasData(
                new EventTag { Id = 1, Name = "🎪附近活動或廟會", SortOrder = 1 },
                new EventTag { Id = 2, Name = "🎤演唱會或球賽", SortOrder = 2 },
                new EventTag { Id = 3, Name = "📚考試週", SortOrder = 3 },
                new EventTag { Id = 4, Name = "💰發薪日", SortOrder = 4 },
                new EventTag { Id = 5, Name = "🎉自家促銷", SortOrder = 5 },
                new EventTag { Id = 6, Name = "👥團體或包場", SortOrder = 6 });
        });

        modelBuilder.Entity<DayInfoEventTag>(entity =>
        {
            entity.HasKey(e => new { e.DayInfoId, e.EventTagId });
            entity.HasOne(e => e.DayInfo)
                .WithMany(d => d.EventTags)
                .HasForeignKey(e => e.DayInfoId)
                .OnDelete(DeleteBehavior.Cascade);
            // 標籤只能停用不能刪除，Restrict 防誤刪
            entity.HasOne(e => e.EventTag)
                .WithMany()
                .HasForeignKey(e => e.EventTagId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<MobileOrder>(entity =>
        {
            entity.Property(e => e.PickupCode).HasMaxLength(2);
            entity.Property(e => e.DeviceHash).HasMaxLength(64);
            entity.Property(e => e.IpAddress).HasMaxLength(45);
            entity.Property(e => e.BusinessDate).HasColumnType("date");
            entity.Property(e => e.TotalAmount).HasPrecision(10, 2);
            // 佇列依狀態與送出時間查；頻率限制依手機與營業日查
            entity.HasIndex(e => new { e.Status, e.SubmittedAt });
            entity.HasIndex(e => new { e.DeviceHash, e.BusinessDate });
            // 同營業日取件代碼不可重複；未配發（null）者不受限：MySQL 與 SQLite 的唯一索引皆允許多筆 NULL，不需 filtered index
            entity.HasIndex(e => new { e.BusinessDate, e.PickupCode }).IsUnique();
            // 訂單與員工都只作廢／停用不刪除，一律 Restrict 防誤刪連帶清掉點單紀錄
            entity.HasOne(e => e.TargetOrder).WithMany()
                .HasForeignKey(e => e.TargetOrderId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.ResultOrder).WithMany()
                .HasForeignKey(e => e.ResultOrderId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.ConfirmedByEmployee).WithMany()
                .HasForeignKey(e => e.ConfirmedByEmployeeId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.DeletedByEmployee).WithMany()
                .HasForeignKey(e => e.DeletedByEmployeeId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<MobileOrderItem>(entity =>
        {
            entity.Property(e => e.MenuItemName).HasMaxLength(100);
            entity.Property(e => e.UnitPrice).HasPrecision(10, 2);
            entity.Property(e => e.QuickNotes).HasMaxLength(100);
            entity.Property(e => e.CustomerNote).HasMaxLength(20);
            entity.HasOne(e => e.MobileOrder)
                .WithMany(o => o.Items)
                .HasForeignKey(e => e.MobileOrderId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.MenuItem).WithMany()
                .HasForeignKey(e => e.MenuItemId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<MobileOrderItemAddOn>(entity =>
        {
            entity.Property(e => e.AddOnName).HasMaxLength(100);
            entity.Property(e => e.UnitPrice).HasPrecision(10, 2);
            entity.HasOne(e => e.MobileOrderItem)
                .WithMany(i => i.AddOns)
                .HasForeignKey(e => e.MobileOrderItemId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.AddOn).WithMany()
                .HasForeignKey(e => e.AddOnId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<MobileOrderBlock>(entity =>
        {
            entity.Property(e => e.ValueHash).HasMaxLength(64);
            entity.HasIndex(e => new { e.Kind, e.ValueHash });
            entity.HasOne(e => e.CreatedByEmployee).WithMany()
                .HasForeignKey(e => e.CreatedByEmployeeId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AppSetting>(entity =>
        {
            entity.HasKey(e => e.Key);
            entity.Property(e => e.Key).HasMaxLength(50);
            entity.Property(e => e.Value).HasMaxLength(200);
        });

        modelBuilder.Entity<Expense>(entity =>
        {
            entity.Property(e => e.Amount).HasPrecision(10, 2);
            entity.Property(e => e.Note).HasMaxLength(200);
        });

        modelBuilder.Entity<DailyClosing>(entity =>
        {
            // 依營業日查詢最後一次日結；同一營業日可有多筆（重新日結），故不設唯一
            entity.HasIndex(e => e.BusinessDate);
            entity.Property(e => e.OpeningCash).HasPrecision(10, 2);
            entity.Property(e => e.Revenue).HasPrecision(10, 2);
            entity.Property(e => e.ExpenseTotal).HasPrecision(10, 2);
            entity.Property(e => e.DiscountTotal).HasPrecision(10, 2);
            entity.Property(e => e.CountedCash).HasPrecision(10, 2);
            entity.Property(e => e.UberEatsSales).HasPrecision(10, 2);
            entity.Property(e => e.UberEatsPayout).HasPrecision(10, 2);
            entity.Property(e => e.FoodpandaSales).HasPrecision(10, 2);
            entity.Property(e => e.FoodpandaPayout).HasPrecision(10, 2);
            entity.Property(e => e.Note).HasMaxLength(200);

            entity.HasOne(e => e.ClosedByEmployee)
                .WithMany()
                .HasForeignKey(e => e.ClosedByEmployeeId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DailyClosingDeliveryItem>(entity =>
        {
            // 外送品項份數（v35）屬於某次日結的快照，隨日結一起存在；品項只能下架不能刪，故品項端 Restrict
            entity.HasOne(e => e.DailyClosing)
                .WithMany(c => c.DeliveryItems)
                .HasForeignKey(e => e.DailyClosingId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.MenuItem)
                .WithMany()
                .HasForeignKey(e => e.MenuItemId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.DailyClosingId, e.MenuItemId }).IsUnique();
        });
    }
}
