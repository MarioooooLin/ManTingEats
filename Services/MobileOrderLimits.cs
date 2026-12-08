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

    /// <summary>店員未確認就自動逾時：內用客人在座位上等得起，外帶客人可能已在路上，所以較長。</summary>
    public static readonly TimeSpan DineInTimeout = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan TakeoutTimeout = TimeSpan.FromMinutes(20);

    /// <summary>佇列卡片金額超過此值標紅，提醒店員留意（v44.1）。</summary>
    public const decimal HighAmountThreshold = 2000m;

    /// <summary>
    /// 出單備註（OrderItem.Note）上限 100 字，建單時還可能加「；打包」（3 字），送出時就要預留，
    /// 否則店員確認時才發現備註塞不下。
    /// </summary>
    public const int MaxKitchenNoteLength = 100;
    public const int ReservedPackagingNoteLength = 3;
}
