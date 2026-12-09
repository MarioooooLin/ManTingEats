using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ManTingEats.Models.Entities;

namespace ManTingEats.Services;

/// <summary>品項給廚房看的內容（v46）：份數、辣度、備註、加料。不含價格，金額變化另由 Subtotal 計算。</summary>
public sealed record ItemContent(int Quantity, int? SpiceLevel, string? Note, IReadOnlyList<ItemAddOnContent> AddOns);

/// <summary>加料以 AddOnId 辨識，名稱取下單當下的快照，數量為每份的量。</summary>
public sealed record ItemAddOnContent(int AddOnId, string Name, int Quantity);

/// <summary>改單上的一列「原 → 新」；Changed 決定出單時是否加粗。</summary>
public sealed record FieldDiff(string Label, string Before, string After, bool Changed);

/// <summary>
/// 品項內容的快照、比較與差異（v46 修改品項）。已出單品項被修改時，要記下廚房手上的版本（PrintedSnapshot），
/// 改單才印得出「原 → 新」，改回原樣時也能判斷要取消改單；獨立成純函式以便單元測試。
/// </summary>
public static class OrderItemSnapshot
{
    // 中文原字存放，資料庫直接查看時看得懂，也比 \uXXXX 短
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>
    /// 取出品項目前的內容。加料依 AddOnId 排序、空備註收成 null，
    /// 讓同樣的內容不論資料庫載入順序都序列化成同一字串（Fingerprint 依賴這點）。
    /// </summary>
    public static ItemContent Capture(OrderItem item) =>
        new(
            item.Quantity,
            item.SpiceLevel,
            string.IsNullOrEmpty(item.Note) ? null : item.Note,
            item.AddOns
                .OrderBy(a => a.AddOnId)
                .Select(a => new ItemAddOnContent(a.AddOnId, a.AddOnName, a.Quantity))
                .ToList());

    public static string Serialize(ItemContent content) => JsonSerializer.Serialize(content, JsonOptions);

    /// <summary>無法解析時回 null 不丟例外：快照只用於顯示與比較，壞資料不應讓整張訂單頁或出單失敗。</summary>
    public static ItemContent? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var content = JsonSerializer.Deserialize<ItemContent>(json, JsonOptions);
            return content is null ? null : content with { AddOns = content.AddOns ?? [] };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>加料順序不影響內容；備註 null 與空字串都代表沒寫備註。</summary>
    public static bool SameContent(ItemContent a, ItemContent b) =>
        a.Quantity == b.Quantity
        && a.SpiceLevel == b.SpiceLevel
        && string.Equals(a.Note ?? string.Empty, b.Note ?? string.Empty, StringComparison.Ordinal)
        && a.AddOns.OrderBy(x => x.AddOnId).SequenceEqual(b.AddOns.OrderBy(x => x.AddOnId));

    /// <summary>固定四列（份數、辣度、加料、備註），沒變的也列出，讓廚房對照整道內容。</summary>
    public static IReadOnlyList<FieldDiff> Diff(ItemContent before, ItemContent after) =>
    [
        Row("份數", before.Quantity.ToString(), after.Quantity.ToString()),
        Row("辣度", FormatSpice(before.SpiceLevel), FormatSpice(after.SpiceLevel)),
        Row("加料", FormatAddOns(before.AddOns), FormatAddOns(after.AddOns)),
        Row("備註", FormatNote(before.Note), FormatNote(after.Note))
    ];

    /// <summary>
    /// 品項目前內容的指紋：修改畫面開啟時帶出，儲存時比對，
    /// 讓兩台 iPad 同時改同一道時後存的能被擋下，不會蓋掉前者。
    /// </summary>
    public static string Fingerprint(OrderItem item)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Serialize(Capture(item))));
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    private static FieldDiff Row(string label, string before, string after) =>
        new(label, before, after, !string.Equals(before, after, StringComparison.Ordinal));

    private static string FormatSpice(int? level) => level?.ToString() ?? "—";

    private static string FormatAddOns(IReadOnlyList<ItemAddOnContent> addOns) =>
        addOns.Count == 0
            ? "不加"
            : string.Join("、", addOns.OrderBy(a => a.AddOnId).Select(a => $"{a.Name} x{a.Quantity}"));

    private static string FormatNote(string? note) => string.IsNullOrEmpty(note) ? "（無）" : note;
}
