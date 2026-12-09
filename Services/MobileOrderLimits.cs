namespace ManTingEats.Services;

/// <summary>顧客手機點餐的上限與逾時（v44.1，spec §3、§6）。</summary>
public static class MobileOrderLimits
{
    /// <summary>單品最多份數、每單最多項數、顧客備註字數。</summary>
    public const int MaxQuantity = 30;
    public const int MaxItems = 20;
    public const int MaxCustomerNoteLength = 20;

    /// <summary>待確認（未逾時）的張數上限：同一支手機、全店。擋惡意洗單，也避免店員被淹沒。</summary>
    public const int MaxPendingPerDevice = 3;
    public const int MaxPendingTotal = 15;

    /// <summary>
    /// 同一 IP（MobileIp.Normalize 的鍵）在視窗內最多送出幾張，不分狀態（送完再取消不能繞過）。
    /// 行動網路常讓多支手機共用對外 IP，所以不能設太嚴（spec §6）。
    /// </summary>
    public const int MaxSubmitsPerIp = 5;
    public static readonly TimeSpan IpSubmitWindow = TimeSpan.FromMinutes(10);

    /// <summary>
    /// IPv6 另外以 /56 前綴計算同一視窗內的送出張數（v44.4 安全審查）：/64 上限可被「換一個 /64」繞過；
    /// 手機業者通常每支手機配一個 /64，同一 /56 多半是同一用戶或同一小區，所以上限放寬為 /64 的兩倍以降低誤擋。
    /// 要繞過就得換到不同的 /56，一般用戶端拿不到。超過時沿用同一則「送出太頻繁」訊息；封鎖仍以 /64 為單位，不變。
    /// </summary>
    public const int MaxSubmitsPerIpv6Prefix56 = 10;

    /// <summary>店員未確認就自動逾時：內用客人在座位上等得起，外帶客人可能已在路上，所以較長。</summary>
    public static readonly TimeSpan DineInTimeout = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan TakeoutTimeout = TimeSpan.FromMinutes(20);

    /// <summary>佇列卡片金額超過此值標紅，提醒店員留意（v44.1）。</summary>
    public const decimal HighAmountThreshold = 2000m;

    /// <summary>
    /// 佇列卡片「同 IP 10 分鐘內多張」的張數門檻（v44.3，spec §4）：比送出上限（5 張）低，還沒被擋之前就先提醒店員留意；
    /// 視窗沿用 IpSubmitWindow，與送出頻率限制同一種算法。
    /// </summary>
    public const int IpBurstFlagCount = 3;

    /// <summary>點單上的 IP 只保留 7 天（spec §7）；到期超過這段時間的封鎖紀錄也一併刪除（資料最小化）。</summary>
    public static readonly TimeSpan IpRetention = TimeSpan.FromDays(7);

    /// <summary>
    /// 出單備註（OrderItem.Note）上限 100 字，建單時還可能加「；打包」（3 字），送出時就要預留，
    /// 否則店員確認時才發現備註塞不下。
    /// </summary>
    public const int MaxKitchenNoteLength = 100;
    public const int ReservedPackagingNoteLength = 3;
}
