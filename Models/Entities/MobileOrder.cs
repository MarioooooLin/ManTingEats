using ManTingEats.Models.Enums;

namespace ManTingEats.Models.Entities;

/// <summary>
/// 顧客手機送出的待確認點單（v44.1）。店員在 iPad 確認後才轉成正式 Order；
/// 與 Order 分表，避免未確認的單污染單號、日結與報表。
/// </summary>
public sealed class MobileOrder
{
    public int Id { get; set; }

    public OrderChannel Channel { get; set; }

    /// <summary>取件代碼（1 字母＋1 數字，共 2 字）；同營業日唯一，尚未配發時為 null。</summary>
    public string? PickupCode { get; set; }

    public MobileOrderStatus Status { get; set; } = MobileOrderStatus.Pending;

    /// <summary>顧客送出時間（UTC）。</summary>
    public DateTime SubmittedAt { get; set; }

    /// <summary>逾時時間（UTC）：內用 10 分鐘、外帶 20 分鐘。</summary>
    public DateTime ExpiresAt { get; set; }

    /// <summary>營業日（只有日期，06:00 切換）。</summary>
    public DateTime BusinessDate { get; set; }

    /// <summary>手機代碼的 SHA-256（64 字 hex）；只存雜湊，資料庫外流也無法冒充顧客。</summary>
    public string DeviceHash { get; set; } = "";

    /// <summary>來源 IP，只用於頻率限制與封鎖，送出 7 天後清空為 null。</summary>
    public string? IpAddress { get; set; }

    /// <summary>送出當下的金鑰版本；店長換金鑰後可辨識舊單。</summary>
    public int KeyVersion { get; set; }

    /// <summary>加點的目標訂單（併入既有訂單）；改開新單時仍保留原單。</summary>
    public int? TargetOrderId { get; set; }
    public Order? TargetOrder { get; set; }

    /// <summary>加點時勾「這次要打包帶走」；確認轉單時這批品項自動帶備註「打包」。</summary>
    public bool IsPackaging { get; set; }

    /// <summary>確認後實際建立或併入的訂單。</summary>
    public int? ResultOrderId { get; set; }
    public Order? ResultOrder { get; set; }

    public int? ConfirmedByEmployeeId { get; set; }
    public Employee? ConfirmedByEmployee { get; set; }
    public DateTime? ConfirmedAt { get; set; }

    public int? DeletedByEmployeeId { get; set; }
    public Employee? DeletedByEmployee { get; set; }

    /// <summary>原價合計，由伺服器依當下菜單計算。</summary>
    public decimal TotalAmount { get; set; }

    public List<MobileOrderItem> Items { get; set; } = new();
}
