using ManTingEats.Data;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace ManTingEats.Services;

/// <summary>
/// 營業日資訊的讀寫（v45）。寫入方法都不呼叫 SaveChanges，
/// 由呼叫端與其他變更（例如登記活動）放在同一次存檔，確保一起成功或一起失敗。
/// </summary>
public static class DayInfoStore
{
    public static async Task<Dictionary<DateTime, DayInfo>> LoadAsync(AppDbContext db, DateTime start, DateTime endInclusive)
    {
        var list = await db.DayInfos
            .Include(d => d.EventTags).ThenInclude(t => t.EventTag)
            .Where(d => d.BusinessDate >= start.Date && d.BusinessDate <= endInclusive.Date)
            .ToListAsync();
        return list.ToDictionary(d => d.BusinessDate.Date);
    }

    /// <summary>新增或更新該日資料，標籤整組換成 tagIds。只接受啟用中或該日已記錄的標籤，其餘忽略。</summary>
    public static async Task<DayInfo> ApplyAsync(AppDbContext db, DateTime date, Weather? weather, Feel? feel,
        IReadOnlyCollection<int> tagIds, int employeeId)
    {
        var info = await GetOrCreateAsync(db, date);
        info.Weather = weather;
        info.Feel = feel;

        // 已停用的標籤若當天本來就有，仍可保留；否則編輯舊資料時停用的標籤會被默默拿掉
        var existing = info.EventTags.Select(t => t.EventTagId).ToHashSet();
        var allowed = await AllowedIdsAsync(db, tagIds.ToHashSet(), existing);

        foreach (var link in info.EventTags.Where(t => !allowed.Contains(t.EventTagId)).ToList())
        {
            info.EventTags.Remove(link);
        }
        foreach (var id in allowed.Where(id => !existing.Contains(id)))
        {
            info.EventTags.Add(new DayInfoEventTag { EventTagId = id });
        }
        Touch(info, employeeId);
        return info;
    }

    /// <summary>登記活動用：只加不減、只接受啟用中的標籤、不動天氣與體感。</summary>
    public static async Task AddTagsAsync(AppDbContext db, DateTime date, IReadOnlyCollection<int> tagIds, int employeeId)
    {
        var info = await GetOrCreateAsync(db, date);
        var existing = info.EventTags.Select(t => t.EventTagId).ToHashSet();
        var allowed = await AllowedIdsAsync(db, tagIds.ToHashSet(), new HashSet<int>());
        foreach (var id in allowed.Where(id => !existing.Contains(id)))
        {
            info.EventTags.Add(new DayInfoEventTag { EventTagId = id });
        }
        Touch(info, employeeId);
    }

    private static async Task<DayInfo> GetOrCreateAsync(AppDbContext db, DateTime date)
    {
        var day = date.Date;
        var info = await db.DayInfos.Include(d => d.EventTags).FirstOrDefaultAsync(d => d.BusinessDate == day);
        if (info is null)
        {
            info = new DayInfo { BusinessDate = day };
            db.DayInfos.Add(info);
        }
        return info;
    }

    /// <summary>要求的 Id 中：啟用中的標籤，或在 alreadyOnDay 內者。不存在的 Id 自然被排除。</summary>
    private static async Task<HashSet<int>> AllowedIdsAsync(AppDbContext db, HashSet<int> wanted, HashSet<int> alreadyOnDay)
    {
        var ids = await db.EventTags
            .Where(t => wanted.Contains(t.Id) && (t.IsActive || alreadyOnDay.Contains(t.Id)))
            .Select(t => t.Id)
            .ToListAsync();
        return ids.ToHashSet();
    }

    private static void Touch(DayInfo info, int employeeId)
    {
        info.UpdatedByEmployeeId = employeeId;
        info.UpdatedAt = DateTime.UtcNow;
    }
}
