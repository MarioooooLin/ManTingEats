using System.Net;
using System.Net.Sockets;

namespace ManTingEats.Services;

/// <summary>
/// 顧客來源 IP 的計算鍵（v44.3，spec §6）：IP 頻率限制、封鎖 IP（雜湊後存封鎖名單）、佇列「同 IP 多張」標示都用同一把鍵，
/// 三處才會對同一個來源有一致的判斷。
/// </summary>
public static class MobileIp
{
    /// <summary>
    /// IPv4 用完整位址；IPv6 取 /64 前綴（例如 <c>2001:db8:1:2::/64</c>）：IPv6 手機會自動輪換後 64 位元（隱私擴充），
    /// 一個用戶端通常就分到整個 /64，以完整位址計算等於沒有限制。
    /// IPv4-mapped IPv6（<c>::ffff:1.2.3.4</c>，雙堆疊連線時 RemoteIpAddress 可能是這種形式）先轉回 IPv4，才不會和同一來源分成兩把鍵。
    /// 取不到來源位址（null）時回空字串，呼叫端視為「沒有 IP」：不做 IP 限制也不存，避免所有取不到 IP 的連線被當成同一來源互相擋住。
    /// 最長的鍵為 24 字（ffff:ffff:ffff:ffff::/64），放得進 MobileOrder.IpAddress（45）。
    /// </summary>
    public static string Normalize(IPAddress? ip)
    {
        if (ip is null) return "";
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily != AddressFamily.InterNetworkV6) return ip.ToString();

        var bytes = ip.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        // 不帶 ScopeId（%eth0 之類）：同一前綴不該因介面不同而分成不同鍵
        return new IPAddress(bytes) + "/64";
    }

    /// <summary>
    /// 從 Normalize 的 IPv6 鍵（<c>…/64</c>）算出 /56 前綴（例如 <c>2001:db8:1:ab00::/56</c>），供 IPv6 另一層頻率限制（v44.4）使用；
    /// IPv4、null、無法解析的值回 null。
    /// 不能直接切字串前綴：/56 是第 4 組 16 位元的前 8 位元，而 IPv6 文字表示會省略前導零與壓縮 ::
    /// （2001:db8:1:ff:: 與 2001:db8:1:100:: 字串開頭相同，卻屬不同 /56），所以先解析回位元組、清掉第 8 個位元組後再組回固定格式。
    /// </summary>
    public static string? Prefix56(string? key)
    {
        if (key is null || !key.EndsWith("/64", StringComparison.Ordinal)) return null;
        if (!IPAddress.TryParse(key[..^3], out var ip) || ip.AddressFamily != AddressFamily.InterNetworkV6) return null;

        var bytes = ip.GetAddressBytes();
        Array.Clear(bytes, 7, 9);
        return new IPAddress(bytes) + "/56";
    }
}
