using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ManTingEats.Data;
using ManTingEats.Models.Commands;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace ManTingEats.Services;

/// <summary>
/// 把顧客送出的內容驗證並組成待確認點單（v44.1）。顧客端的一切輸入都不可信：
/// 品名、單價、加料價一律由伺服器依目前菜單重算，並存成送出當下的快照；只回傳尚未存檔的實體，由呼叫端存檔（需要處理取件代碼衝突重試）。
/// </summary>
public sealed class MobileOrderBuilder(AppDbContext db)
{
    public const string TooManyForDeviceMessage = "已有 3 張點單等待確認，請稍候或洽櫃台";
    public const string StoreBusyMessage = "目前點單較多，請到櫃台點餐";
    public const string TooFrequentFromIpMessage = "送出太頻繁，請稍後再試或洽櫃台";
    public const string MenuChangedMessage = "菜單已更新，有品項已下架，請重新整理頁面後再點";
    public const string NoteTooLongMessage = "備註太長，請少選幾個";
    public const string AmountTooHighMessage = "金額超過上限，請洽櫃台";
    public const string AddOnQuantityMessage = "加料數量不正確，請重新選擇";
    public const string AddOnNotAllowedMessage = "這張單已結帳或無法加點，可以直接點一張新單";

    /// <summary>
    /// 加點目標單驗證（v44.2，spec §3）：必須是這支手機送出、店員已確認轉成的訂單，且仍是內用、未結帳。
    /// 符合時回傳原單單號，否則 null；不存在與不屬於這支手機一樣回 null，不透露別人的單是否存在。
    /// </summary>
    public async Task<int?> AddOnTargetNumberAsync(int orderId, string deviceHash) =>
        await db.Orders.AsNoTracking()
            .Where(o => o.Id == orderId && o.Status == OrderStatus.Open && o.Channel == OrderChannel.DineIn
                && db.MobileOrders.Any(m => m.ResultOrderId == o.Id && m.DeviceHash == deviceHash && m.Status == MobileOrderStatus.Confirmed))
            .Select(o => (int?)o.DailyNumber)
            .FirstOrDefaultAsync();

    /// <param name="ip">MobileIp.Normalize 的鍵（取不到 IP 時為 null）；原樣存進 IpAddress，頻率計算才能在資料庫直接比對。</param>
    public async Task<(MobileOrder? Order, string? Error)> BuildAsync(
        MobileSubmitCommand cmd, string deviceHash, string? ip, int keyVersion, DateTime utcNow)
    {
        var isAddOn = cmd.TargetOrderId is not null;
        // 加點一律內用（併入內用單）：不採用表單上的通路，避免被改成外帶而配到取件代碼
        var channel = isAddOn ? OrderChannel.DineIn : cmd.Channel;
        if (!Enum.IsDefined(channel)) return (null, "請選擇內用或外帶");
        if (cmd.Items is null || cmd.Items.Count == 0) return (null, "請先選擇品項");
        if (cmd.Items.Count > MobileOrderLimits.MaxItems) return (null, $"一張點單最多 {MobileOrderLimits.MaxItems} 項，請分開送出或洽櫃台");
        if (cmd.Items.Any(i => i is null || i.Quantity < 1 || i.Quantity > MobileOrderLimits.MaxQuantity))
            return (null, $"每項份數需介於 1 到 {MobileOrderLimits.MaxQuantity}");
        if (isAddOn && await AddOnTargetNumberAsync(cmd.TargetOrderId!.Value, deviceHash) is null)
            return (null, AddOnNotAllowedMessage);

        // 待確認上限只算「未逾時」的：逾時單即使尚未被清理，也不該卡住顧客
        var pending = db.MobileOrders.Where(o => o.Status == MobileOrderStatus.Pending && o.ExpiresAt > utcNow);
        if (await pending.CountAsync(o => o.DeviceHash == deviceHash) >= MobileOrderLimits.MaxPendingPerDevice)
            return (null, TooManyForDeviceMessage);
        // IP 頻率以資料庫計算，重新啟動不歸零；ip 已是 MobileIp.Normalize 的鍵（IPv6 同 /64 同一鍵），直接比字串。
        // 不分狀態：換手機 cookie 洗單、送完再取消都要算進去。取不到 IP（null）時無從判斷，不限制
        if (ip is not null)
        {
            var windowStart = utcNow - MobileOrderLimits.IpSubmitWindow;
            if (await db.MobileOrders.CountAsync(o => o.IpAddress == ip && o.SubmittedAt > windowStart) >= MobileOrderLimits.MaxSubmitsPerIp)
                return (null, TooFrequentFromIpMessage);

            // IPv6 另以 /56 計算（v44.4），擋「每張換一個 /64」繞過。IpAddress 只存 /64 鍵，/56 無法用字串前綴在資料庫比對
            // （見 MobileIp.Prefix56），所以取回視窗內所有 IPv6 鍵在記憶體比對：一家店 10 分鐘內的手機點單頂多數十張，只取一個短字串欄位，量很小。
            // 不新增欄位，免得為此加 Migration；7 天清除 IP 時也不必多清一個欄位
            if (MobileIp.Prefix56(ip) is { } prefix56)
            {
                var v6Keys = await db.MobileOrders.AsNoTracking()
                    .Where(o => o.IpAddress != null && o.IpAddress.EndsWith("/64") && o.SubmittedAt > windowStart)
                    .Select(o => o.IpAddress!)
                    .ToListAsync();
                if (v6Keys.Count(k => MobileIp.Prefix56(k) == prefix56) >= MobileOrderLimits.MaxSubmitsPerIpv6Prefix56)
                    return (null, TooFrequentFromIpMessage);
            }
        }
        if (await pending.CountAsync() >= MobileOrderLimits.MaxPendingTotal)
            return (null, StoreBusyMessage);

        var itemIds = cmd.Items.Select(i => i.MenuItemId).Distinct().ToList();
        // 分類停用時，底下品項也視同下架
        var menuItems = await db.MenuItems.AsNoTracking()
            .Where(m => itemIds.Contains(m.Id) && m.IsActive && m.Category.IsActive)
            .ToDictionaryAsync(m => m.Id);
        if (menuItems.Count != itemIds.Count) return (null, MenuChangedMessage);
        // 限內用（v47）：前端選外帶時已先提示，這裡仍要擋（舊頁面或改過的表單）。加點上面已強制內用，不會進到這裡
        if (channel == OrderChannel.Takeout
            && DineInOnlyRule.TakeoutViolationNames(cmd.Items.Select(i => menuItems[i.MenuItemId])) is { } dineInOnlyNames)
            return (null, DineInOnlyRule.MobileSubmitMessage(dineInOnlyNames));

        var addOnIds = cmd.Items.SelectMany(i => i.AddOns ?? []).Select(a => a.AddOnId).Distinct().ToList();
        var addOns = await db.AddOns.AsNoTracking()
            .Where(a => addOnIds.Contains(a.Id) && a.IsActive)
            .ToDictionaryAsync(a => a.Id);

        var noteIds = cmd.Items.SelectMany(i => i.QuickNoteIds ?? []).Distinct().ToList();
        var quickNotes = await db.QuickNotes.AsNoTracking()
            .Where(q => noteIds.Contains(q.Id))
            .ToDictionaryAsync(q => q.Id);

        var order = new MobileOrder
        {
            Channel = channel,
            Status = MobileOrderStatus.Pending,
            SubmittedAt = utcNow,
            ExpiresAt = utcNow + (channel == OrderChannel.Takeout ? MobileOrderLimits.TakeoutTimeout : MobileOrderLimits.DineInTimeout),
            BusinessDate = TaipeiTime.BusinessDateOfUtc(utcNow),
            DeviceHash = deviceHash,
            IpAddress = ip,
            KeyVersion = keyVersion,
            TargetOrderId = cmd.TargetOrderId,
            // 打包只在加點時可選（spec §3）；一般送出即使表單帶了也忽略
            IsPackaging = isAddOn && cmd.IsPackaging,
        };

        foreach (var line in cmd.Items)
        {
            var menu = menuItems[line.MenuItemId];

            int? spice = null;
            if (menu.SupportsSpiceLevel)
            {
                spice = line.SpiceLevel ?? OrderLimits.DefaultSpiceLevel;
                if (spice < OrderLimits.MinSpiceLevel || spice > OrderLimits.MaxSpiceLevel)
                    return (null, "辣度不正確，請重新選擇");
            }
            else if (line.SpiceLevel is not null)
            {
                return (null, MenuChangedMessage);
            }

            var item = new MobileOrderItem
            {
                MenuItemId = menu.Id,
                MenuItemName = menu.Name,
                UnitPrice = menu.Price,
                Quantity = line.Quantity,
                SpiceLevel = spice,
            };

            // 同一加料重複送出時合併數量，避免出單上同一加料出現兩行
            // 匿名輸入：先逐筆檢查範圍（與 AddOnSelectionCommand 一致），再用 long 加總，避免大數值相加溢位變成 500
            var rawAddOns = line.AddOns ?? [];
            if (rawAddOns.Any(a => a is null || a.Quantity < 1 || a.Quantity > OrderLimits.MaxQuantity))
                return (null, AddOnQuantityMessage);
            var selections = rawAddOns.GroupBy(a => a.AddOnId)
                .Select(g => (Id: g.Key, Quantity: g.Sum(a => (long)a.Quantity))).ToList();
            if (selections.Count > 0 && !menu.SupportsAddOns) return (null, MenuChangedMessage);
            foreach (var (id, qty) in selections)
            {
                if (qty > OrderLimits.MaxQuantity) return (null, AddOnQuantityMessage);
                if (!addOns.TryGetValue(id, out var addOn)) return (null, MenuChangedMessage);
                item.AddOns.Add(new MobileOrderItemAddOn { AddOnId = addOn.Id, AddOnName = addOn.Name, UnitPrice = addOn.Price, Quantity = (int)qty });
            }

            // 快選必須是店長設定、且適用該品項分類（或共用）的備註
            var chosen = new List<QuickNote>();
            foreach (var id in (line.QuickNoteIds ?? []).Distinct())
            {
                if (!quickNotes.TryGetValue(id, out var note) || (note.CategoryId is not null && note.CategoryId != menu.CategoryId))
                    return (null, "備註選項已更新，請重新整理頁面後再點");
                chosen.Add(note);
            }
            chosen = chosen.OrderBy(n => n.SortOrder).ThenBy(n => n.Id).ToList();
            item.QuickNotes = chosen.Count == 0 ? null : string.Join("、", chosen.Select(n => n.Text));

            var customerNote = TextInput.Clean(line.CustomerNote is null ? null : CleanCustomerNote(line.CustomerNote));
            if (customerNote is { Length: > MobileOrderLimits.MaxCustomerNoteLength })
                return (null, $"備註最多 {MobileOrderLimits.MaxCustomerNoteLength} 字");
            item.CustomerNote = customerNote;

            // 店員確認後這兩段會組成出單備註（OrderItem.Note ≤ 100）；加點打包時還會加「；打包」，先預留，免得確認時才塞不下
            var kitchenNote = (item.QuickNotes ?? "") + (customerNote is null ? "" : "；顧客備註：" + customerNote);
            if (kitchenNote.Length + MobileOrderLimits.ReservedPackagingNoteLength > MobileOrderLimits.MaxKitchenNoteLength)
                return (null, NoteTooLongMessage);

            order.Items.Add(item);
        }

        order.TotalAmount = order.Items.Sum(i => (i.UnitPrice + i.AddOns.Sum(a => a.UnitPrice * a.Quantity)) * i.Quantity);
        if (order.TotalAmount > OrderLimits.MaxOrderTotal) return (null, AmountTooHighMessage);

        if (channel == OrderChannel.Takeout)
        {
            // 唯一索引涵蓋所有狀態，所以已用清單不分狀態
            var used = (await db.MobileOrders.AsNoTracking()
                .Where(o => o.BusinessDate == order.BusinessDate && o.PickupCode != null)
                .Select(o => o.PickupCode!).ToListAsync()).ToHashSet();
            using var rng = RandomNumberGenerator.Create();
            order.PickupCode = PickupCode.Next(used, rng);
            if (order.PickupCode is null) return (null, StoreBusyMessage);
        }

        return (order, null);
    }

    /// <summary>
    /// 顧客備註的字元過濾。換行等控制字元（Cc）與 Unicode 換行（U+2028 行分隔 Zl、U+2029 段分隔 Zp）會讓出單排版錯亂，換成空白；
    /// Unicode 格式字元（Cf：由右至左覆寫 U+202E、隔離 U+2066–2069、零寬 U+200B–200F、BOM U+FEFF、Tag 字元 U+E0000–E007F 等）看不見，
    /// 卻能讓 iPad 上的備註顯示被反轉或偽裝，直接移除。
    /// 以 Rune（完整碼位）判斷而非逐 char（v44.4）：補充平面字元以 surrogate pair 編碼，逐 char 只會分類成 Surrogate，Tag 字元因此漏網；
    /// emoji 同樣是 surrogate pair，以 Rune 判斷才會完整保留。不成對的 surrogate 由 EnumerateRunes 換成 U+FFFD。
    /// 字數上限仍以 UTF-16 長度計（與資料庫欄位長度一致），emoji 算 2 字，與修改前相同。
    /// 只套用在顧客端，店員輸入沿用 TextInput.Clean 不變。
    /// </summary>
    private static string CleanCustomerNote(string note)
    {
        var sb = new StringBuilder(note.Length);
        foreach (var rune in note.EnumerateRunes())
        {
            switch (Rune.GetUnicodeCategory(rune))
            {
                case UnicodeCategory.Format:
                    break;
                case UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator:
                    sb.Append(' ');
                    break;
                default:
                    sb.Append(rune.ToString());
                    break;
            }
        }
        return sb.ToString();
    }
}
