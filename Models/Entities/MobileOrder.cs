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

    // 以下為顧客狀態頁的顯示規則（v44.2，spec §3 狀態表），需先載入 ResultOrder；唯讀屬性 EF 不對應欄位。
    // 改開新單時 ResultOrder 是新單，所以單號與是否已結帳都以新單為準

    /// <summary>轉成（或併入）的訂單已結帳。</summary>
    public bool IsPaid => ResultOrder?.Status == OrderStatus.Completed;

    /// <summary>轉成（或併入）的訂單已被店家作廢（Ruling 7）：顯示「已由店家取消」，不可說成已結帳。</summary>
    public bool IsVoided => ResultOrder?.Status == OrderStatus.Voided;

    /// <summary>
    /// 顯示「再點一單」：外帶確認後，或內用單已結帳／已被店家作廢後（不能再加點，只能開新的一張）。
    /// 作廢不在規格狀態表內，但不給按鈕客人會卡在只有單號的畫面（Ruling 7）。
    /// </summary>
    public bool CanReorder => Status == MobileOrderStatus.Confirmed && (Channel == OrderChannel.Takeout || IsPaid || IsVoided);

    /// <summary>
    /// 狀態頁要不要繼續輪詢：待確認時等單號；內用已確認、訂單還開著時等結帳（Ruling 3）。
    /// 其餘（外帶已確認、已結帳、作廢、刪除、逾時、取消）是終態，停止輪詢。
    /// </summary>
    public bool KeepsPolling => Status == MobileOrderStatus.Pending
        || (Status == MobileOrderStatus.Confirmed && ResultOrder is { Channel: OrderChannel.DineIn, Status: OrderStatus.Open });
}
