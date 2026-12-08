using Xunit;
using ManTingEats.Models.Entities;
using ManTingEats.Models.Enums;
using ManTingEats.Services;
using Microsoft.EntityFrameworkCore;

namespace ManTingEats.Tests;

public class DayInfoStoreTests
{
    private static readonly DateTime Day = new(2026, 12, 8);
    private const int Emp = OrderControllerTestHost.EmployeeId;

    [Fact]
    public void SeededTags_AreSixDefaultsInOrder()
    {
        using var host = new OrderControllerTestHost();
        using var db = host.CreateDbContext();
        var tags = db.EventTags.OrderBy(t => t.SortOrder).ToList();
        Assert.Equal(new[] { "🎪附近活動或廟會", "🎤演唱會或球賽", "📚考試週", "💰發薪日", "🎉自家促銷", "👥團體或包場" },
            tags.Select(t => t.Name).ToArray());
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, tags.Select(t => t.Id).ToArray());
        Assert.All(tags, t => Assert.True(t.IsActive));
    }

    [Fact]
    public async Task Apply_CreatesThenUpdatesSameDay()
    {
        using var host = new OrderControllerTestHost();
        using (var db = host.CreateDbContext())
        {
            await DayInfoStore.ApplyAsync(db, Day, Weather.Sunny, Feel.Hot, new[] { 1 }, Emp);
            await db.SaveChangesAsync();
        }
        using (var db = host.CreateDbContext())
        {
            await DayInfoStore.ApplyAsync(db, Day, Weather.Rain, Feel.Cold, new[] { 1 }, Emp);
            await db.SaveChangesAsync();
        }
        using var check = host.CreateDbContext();
        var info = Assert.Single(check.DayInfos);
        Assert.Equal(Weather.Rain, info.Weather);
        Assert.Equal(Feel.Cold, info.Feel);
        Assert.Equal(Emp, info.UpdatedByEmployeeId);
    }

    [Fact]
    public async Task Apply_ReplacesTagSet()
    {
        using var host = new OrderControllerTestHost();
        using (var db = host.CreateDbContext())
        {
            await DayInfoStore.ApplyAsync(db, Day, null, null, new[] { 1, 2 }, Emp);
            await db.SaveChangesAsync();
        }
        using (var db = host.CreateDbContext())
        {
            await DayInfoStore.ApplyAsync(db, Day, null, null, new[] { 2, 3 }, Emp);
            await db.SaveChangesAsync();
        }
        using var check = host.CreateDbContext();
        Assert.Equal(new[] { 2, 3 }, check.DayInfoEventTags.Select(t => t.EventTagId).OrderBy(i => i).ToArray());
    }

    [Fact]
    public async Task Apply_IgnoresUnknownAndNewlyInactiveTags()
    {
        using var host = new OrderControllerTestHost();
        using (var db = host.CreateDbContext())
        {
            (await db.EventTags.FindAsync(2))!.IsActive = false;
            await db.SaveChangesAsync();
        }
        using (var db = host.CreateDbContext())
        {
            await DayInfoStore.ApplyAsync(db, Day, null, null, new[] { 999, 2, 1 }, Emp);
            await db.SaveChangesAsync();
        }
        using var check = host.CreateDbContext();
        Assert.Equal(new[] { 1 }, check.DayInfoEventTags.Select(t => t.EventTagId).ToArray());
    }

    [Fact]
    public async Task Apply_KeepsInactiveTagAlreadyOnDay()
    {
        using var host = new OrderControllerTestHost();
        using (var db = host.CreateDbContext())
        {
            await DayInfoStore.ApplyAsync(db, Day, null, null, new[] { 2 }, Emp);
            await db.SaveChangesAsync();
        }
        using (var db = host.CreateDbContext())
        {
            (await db.EventTags.FindAsync(2))!.IsActive = false;
            await db.SaveChangesAsync();
        }
        using (var db = host.CreateDbContext())
        {
            await DayInfoStore.ApplyAsync(db, Day, Weather.Sunny, null, new[] { 2 }, Emp);
            await db.SaveChangesAsync();
        }
        using var check = host.CreateDbContext();
        Assert.Equal(new[] { 2 }, check.DayInfoEventTags.Select(t => t.EventTagId).ToArray());
    }

    [Fact]
    public async Task AddTags_UnionsAndKeepsWeather()
    {
        using var host = new OrderControllerTestHost();
        using (var db = host.CreateDbContext())
        {
            await DayInfoStore.ApplyAsync(db, Day, Weather.Typhoon, Feel.Cold, new[] { 1 }, Emp);
            await db.SaveChangesAsync();
        }
        using (var db = host.CreateDbContext())
        {
            await DayInfoStore.AddTagsAsync(db, Day, new[] { 1, 3 }, Emp);
            await db.SaveChangesAsync();
        }
        using var check = host.CreateDbContext();
        var info = await check.DayInfos.Include(d => d.EventTags).SingleAsync();
        Assert.Equal(Weather.Typhoon, info.Weather);
        Assert.Equal(Feel.Cold, info.Feel);
        Assert.Equal(new[] { 1, 3 }, info.EventTags.Select(t => t.EventTagId).OrderBy(i => i).ToArray());
    }

    [Fact]
    public void Summary_JoinsInOrder()
    {
        var info = new DayInfo
        {
            Weather = Weather.Rain,
            Feel = Feel.Cold,
            EventTags = { new DayInfoEventTag { EventTag = new EventTag { Name = "🎪附近活動或廟會", SortOrder = 1 } } }
        };
        var text = DayLabels.Summary(info, new[] { new Holiday("西洋情人節", HolidayKind.Festival) });
        Assert.Equal("🌧️雨 · 🥶冷 · 西洋情人節 · 🎪附近活動或廟會", text);
    }

    [Fact]
    public void Summary_Empty_ReturnsEmptyString()
    {
        Assert.Equal("", DayLabels.Summary(null, Array.Empty<Holiday>()));
        Assert.Equal("", DayLabels.Summary(new DayInfo(), Array.Empty<Holiday>()));
    }
}
