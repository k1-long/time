using TimeFlow.Core.Tracking;
using Microsoft.EntityFrameworkCore;

namespace TimeFlow.Infrastructure.Persistence;

public sealed record PanelInterval(long StartUtcMs, long DurationMs, UsageState State, string ApplicationName, string ApplicationIdentity = "");
public sealed record PanelDay(long StartUtcMs, long EndUtcMs, long ActiveMs, long IdleMs,
    IReadOnlyList<PanelInterval> Intervals);

// 只读投影：每次独立连接，调用方在后台执行，不加载永久历史，也不额外提交采样。
public sealed class PanelReader(string databasePath)
{
    public PanelDay Read(DateOnly date, TimeZoneInfo zone)
    {
        var start = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue), zone));
        var end = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(date.AddDays(1).ToDateTime(TimeOnly.MinValue), zone));
        long rangeStart = start.ToUnixTimeMilliseconds(), rangeEnd = end.ToUnixTimeMilliseconds();
        using var db = new TimeFlowDbContext(databasePath);
        var rows = (from usage in db.UsageSegments.AsNoTracking()
                    join app in db.Applications.AsNoTracking() on usage.ApplicationIdentity equals app.Identity
                    where usage.StartUtcMs < rangeEnd && usage.StartUtcMs + usage.DurationMs > rangeStart
                    orderby usage.StartUtcMs, usage.Id
                    select new { usage.StartUtcMs, usage.DurationMs, usage.State, app.DisplayName, usage.ApplicationIdentity }).ToArray();
        // 边界裁切保持今日总量与时间轴一致；锁屏和未运行区间留空，不冒充空闲。
        var intervals = rows.Select(x => new PanelInterval(Math.Max(rangeStart, x.StartUtcMs),
            Math.Min(rangeEnd, x.StartUtcMs + x.DurationMs) - Math.Max(rangeStart, x.StartUtcMs),
            (UsageState)x.State, x.DisplayName, x.ApplicationIdentity)).ToArray();
        return new(rangeStart, rangeEnd, intervals.Where(x => x.State == UsageState.Active).Sum(x => x.DurationMs),
            intervals.Where(x => x.State == UsageState.Idle).Sum(x => x.DurationMs), intervals);
    }
}

