using ManTingEats.Models.Enums;

namespace ManTingEats.Models.Entities;

/// <summary>
/// 手機點餐封鎖名單（v44.1）。資料表先建好、v44.3 才使用，避免多一次 Migration。
/// 只存雜湊值，不存原始手機代碼或 IP。
/// </summary>
public sealed class MobileOrderBlock
{
    public int Id { get; set; }
    public MobileBlockKind Kind { get; set; }

    /// <summary>手機代碼或 IP 的 SHA-256 hex。</summary>
    public string ValueHash { get; set; } = "";
    public DateTime ExpiresAt { get; set; }

    public int CreatedByEmployeeId { get; set; }
    public Employee? CreatedByEmployee { get; set; }
    public DateTime CreatedAt { get; set; }
}
