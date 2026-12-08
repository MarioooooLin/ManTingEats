using System.Security.Cryptography;

namespace ManTingEats.Services;

/// <summary>外帶取件代碼（v44.1）：1 個字母＋1 個數字，排除易混淆的 I、O、L 與 0、1，同營業日不重複。</summary>
public static class PickupCode
{
    public const string Letters = "ABCDEFGHJKMNPQRSTUVWXYZ";
    public const string Digits = "23456789";

    /// <summary>從尚未使用的組合中隨機取一個；全部用完回 null。先列出剩餘組合再抽，避免亂數重試在接近用完時空轉。</summary>
    public static string? Next(IReadOnlySet<string> usedToday, RandomNumberGenerator rng)
    {
        var free = new List<string>(Letters.Length * Digits.Length);
        foreach (var l in Letters)
            foreach (var d in Digits)
            {
                var code = string.Concat(l, d);
                if (!usedToday.Contains(code)) free.Add(code);
            }
        return free.Count == 0 ? null : free[Pick(free.Count, rng)];
    }

    /// <summary>用傳入的 rng 取 [0, n) 均勻亂數（捨棄尾端不足一輪的值，避免取餘數偏差）。</summary>
    private static int Pick(int n, RandomNumberGenerator rng)
    {
        var buf = new byte[4];
        var limit = uint.MaxValue - uint.MaxValue % (uint)n;
        uint v;
        do { rng.GetBytes(buf); v = BitConverter.ToUInt32(buf); } while (v >= limit);
        return (int)(v % (uint)n);
    }
}
