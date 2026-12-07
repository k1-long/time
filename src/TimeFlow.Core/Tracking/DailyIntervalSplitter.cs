namespace TimeFlow.Core.Tracking;

public sealed record DailyUsageSlice(DateOnly Date, UsageSlice Slice);
public sealed record DailyTrackingGap(DateOnly Date, TrackingGap Gap);

public static class DailyIntervalSplitter
{
    public static IEnumerable<DailyUsageSlice> Split(UsageSlice slice, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(slice);
        foreach (var part in SplitRange(slice.StartUtc, slice.DurationMilliseconds, timeZone))
            yield return new(part.Date, slice with { StartUtc = part.Start, DurationMilliseconds = part.Duration });
    }

    public static IEnumerable<DailyTrackingGap> Split(TrackingGap gap, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(gap);
        foreach (var part in SplitRange(gap.StartUtc, gap.DurationMilliseconds, timeZone))
            yield return new(part.Date, gap with { StartUtc = part.Start, DurationMilliseconds = part.Duration });
    }

    private static IEnumerable<(DateOnly Date, DateTimeOffset Start, long Duration)> SplitRange(
        DateTimeOffset start, long duration, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        ArgumentOutOfRangeException.ThrowIfNegative(duration);
        var cursor = DateTimeOffset.FromUnixTimeMilliseconds(start.ToUnixTimeMilliseconds());
        var end = cursor.AddMilliseconds(duration);
        while (cursor < end)
        {
            var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(cursor, timeZone).DateTime);
            DateTimeOffset boundary = end;
            if (DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(end.AddTicks(-1), timeZone).DateTime) != date)
            {
                DateTime midnight = date.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
                // 部分时区在午夜进入夏令时，午夜本身不存在；使用当天首个有效本地时间。
                if (timeZone.IsInvalidTime(midnight))
                {
                    DateTime invalid = midnight;
                    do { midnight = midnight.AddMinutes(1); } while (timeZone.IsInvalidTime(midnight));
                    // 找到精确有效边界，避免假设时区跃迁一定发生在整分钟。
                    long low = invalid.Ticks, high = midnight.Ticks;
                    while (high - low > 1)
                    {
                        long middle = low + (high - low) / 2;
                        if (timeZone.IsInvalidTime(new DateTime(middle, DateTimeKind.Unspecified))) low = middle;
                        else high = middle;
                    }
                    midnight = new DateTime(high, DateTimeKind.Unspecified);
                }
                // 午夜若出现两次，较大 UTC 偏移对应首次进入新日期。
                TimeSpan offset = timeZone.IsAmbiguousTime(midnight)
                    ? timeZone.GetAmbiguousTimeOffsets(midnight).Max()
                    : timeZone.GetUtcOffset(midnight);
                boundary = new DateTimeOffset(midnight, offset).ToUniversalTime();
                if (boundary > end) boundary = end;
                if (boundary <= cursor) throw new InvalidOperationException("Local date boundary did not advance.");
            }
            long milliseconds = (boundary - cursor).Ticks / TimeSpan.TicksPerMillisecond;
            yield return (date, cursor, milliseconds);
            cursor = boundary;
        }
    }
}
