using ManTingEats.Models.Enums;

namespace ManTingEats.Models.Entities;

public sealed class Order
{
    public int Id { get; set; }
    public OrderChannel Channel { get; set; }

    /// <summary>當日流水號（以 Asia/Taipei 時區為每日邊界），僅供人員溝通顯示用，非資料庫主鍵。</summary>
    public int DailyNumber { get; set; }

    /// <summary>
    /// 開單所屬的營業日（v43.3，06:00 切換，只有日期）。與 DailyNumber 組成唯一索引：
    /// 兩台同時開單算出同一個單號時由資料庫擋下重取，而不是靠開單時間範圍查最大號（查詢與寫入之間會有空檔）。
    /// </summary>
    public DateTime BusinessDate { get; set; }

    /// <summary>內用必填，外帶留空；用於加點時辨識訂單對象，非正式座位管理。</summary>
    public string? TableNumber { get; set; }

    public OrderStatus Status { get; set; } = OrderStatus.Open;

    /// <summary>品項＋加料的原價合計；折扣另記於 DiscountAmount，實收請用 AmountDue。</summary>
    public decimal TotalAmount { get; set; }

    /// <summary>結帳時給的折扣金額（v8），未折扣為 0。</summary>
    public decimal DiscountAmount { get; set; }
    public DiscountReason? DiscountReason { get; set; }
    public string? DiscountNote { get; set; }
    public int? DiscountedByEmployeeId { get; set; }
    public Employee? DiscountedByEmployee { get; set; }

    /// <summary>實收金額 = 原價 − 折扣；營收報表以此計算。唯讀屬性不對應資料庫欄位。</summary>
    public decimal AmountDue => TotalAmount - DiscountAmount;

    public int CreatedByEmployeeId { get; set; }
    public Employee? CreatedByEmployee { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>顧客手機送出點單的時間（v44.1，UTC）；櫃台直接開的單為 null。尖峰統計以此優先、無則用 CreatedAt。</summary>
    public DateTime? SubmittedAt { get; set; }

    public DateTime? CompletedAt { get; set; }

    public string? VoidReason { get; set; }
    public int? VoidedByEmployeeId { get; set; }
    public Employee? VoidedByEmployee { get; set; }

    /// <summary>
    /// 並行控制版本號（v43.3）：訂單或其品項、加料每次存檔 +1（統一在 AppDbContext.SaveChanges 處理）。
    /// 兩台裝置讀到同一版本時，先存的成功、後存的被擋下，避免結帳與加點等動作互相覆蓋。
    /// 用整數而非 MySQL 自動版本，是因為 SQLite 測試無法模擬資料庫自動產生的版本。
    /// </summary>
    public int Version { get; set; }

    public ICollection<OrderItem> Items { get; set; } = new List<OrderItem>();
}
