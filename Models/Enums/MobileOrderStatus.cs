namespace ManTingEats.Models.Enums;

/// <summary>手機點單狀態（v44.1）。數值固定，資料庫存整數，不可重排。</summary>
public enum MobileOrderStatus
{
    Pending = 0,
    Confirmed = 1,
    CustomerCancelled = 2,
    StoreDeleted = 3,
    Expired = 4
}
