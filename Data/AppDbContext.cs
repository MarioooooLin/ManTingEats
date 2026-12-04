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
