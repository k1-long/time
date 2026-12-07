using TimeFlow.Core.Tracking;
using TimeFlow.Infrastructure.Persistence;

internal static class PanelReaderChecks
{
    internal static void Run(string root, Action<bool, string> check)
    {
        string path = Path.Combine(root, "panel-reader.db");
        var store = new TrackingStore(path); store.Initialize();
        var start = new DateTimeOffset(2026, 11, 18, 16, 0, 0, TimeSpan.Zero);
        UsageSlice Slice(DateTimeOffset time, long duration, UsageState state) => new("panel-app", "Panel app", "synthetic", time, duration, state);
        store.Append(Guid.NewGuid(), 1, new(new[]
        {
            Slice(start.AddSeconds(-1), 2000, UsageState.Active),
            Slice(start.AddSeconds(1), 3000, UsageState.Idle),
            Slice(start.AddDays(1).AddSeconds(-1), 2000, UsageState.Active)
        }, new[] { new TrackingGap(start.AddSeconds(4), 5000, GapReason.Locked) }, null, 0, false));
        var zone = TimeZoneInfo.CreateCustomTimeZone("Panel-UTC8", TimeSpan.FromHours(8), "Panel UTC8", "Panel UTC8");
        var reader = new PanelReader(path);
        var day = reader.Read(new DateOnly(2026, 11, 19), zone);
        check(day.ActiveMs == 2000 && day.IdleMs == 3000, "panel day clips both midnight edges and excludes locked gaps");
        check(day.Intervals.Sum(x => x.DurationMs) == day.ActiveMs + day.IdleMs && day.Intervals.All(x => x.StartUtcMs >= day.StartUtcMs && x.StartUtcMs + x.DurationMs <= day.EndUtcMs), "panel totals and timeline use identical bounded intervals");
        var next = reader.Read(new DateOnly(2026, 11, 20), zone);
        check(next.ActiveMs == 1000 && next.IdleMs == 0, "panel next day keeps remaining cross-midnight second");
        var empty = reader.Read(new DateOnly(2026, 11, 21), zone);
        check(empty.ActiveMs == 0 && empty.IdleMs == 0 && empty.Intervals.Count == 0, "panel empty day has no invented usage");
        var eastern = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        var spring = reader.Read(new DateOnly(2026, 3, 8), eastern);
        var fall = reader.Read(new DateOnly(2026, 11, 1), eastern);
        check(spring.EndUtcMs - spring.StartUtcMs == 23 * 3600000L && fall.EndUtcMs - fall.StartUtcMs == 25 * 3600000L, "panel timeline honors 23 and 25 hour DST days");
        check(store.ReadAll().Segments.Sum(x => x.DurationMs) == 7000, "panel read does not alter persisted records");
    }
}
