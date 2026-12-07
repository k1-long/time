using TimeFlow.Core.Tracking;
using Xunit;

namespace TimeFlow.Core.Tests;

public sealed class DailyIntervalSplitterTests
{
    private static readonly TimeZoneInfo China = TimeZoneInfo.CreateCustomTimeZone(
        "test-UTC+08", TimeSpan.FromHours(8), "test-UTC+08", "test-UTC+08");

    private static UsageSlice Slice(DateTimeOffset start, long duration, UsageState state = UsageState.Active) =>
        new("synthetic-app", "Synthetic", "synthetic-title", start, duration, state, 7);

    [Fact]
    public void SplitsAtLocalMidnightRatherThanUtcMidnight()
    {
        var original = Slice(new(2026, 11, 19, 15, 59, 59, TimeSpan.Zero), 2000);
        var parts = DailyIntervalSplitter.Split(original, China).ToArray();
        Assert.Equal(new[] { new DateOnly(2026, 11, 19), new DateOnly(2026, 11, 20) }, parts.Select(x => x.Date));
        Assert.Equal(new long[] { 1000, 1000 }, parts.Select(x => x.Slice.DurationMilliseconds));
        Assert.Equal(original.DurationMilliseconds, parts.Sum(x => x.Slice.DurationMilliseconds));
        Assert.Equal(parts[0].Slice.EndUtc, parts[1].Slice.StartUtc);
        Assert.All(parts, x => Assert.Equal(7, x.Slice.ClockEpoch));
    }

    [Fact]
    public void MidnightEndDoesNotCreateZeroLengthNextDay()
    {
        var parts = DailyIntervalSplitter.Split(Slice(new(2026, 11, 19, 15, 59, 59, TimeSpan.Zero), 1000), China).ToArray();
        Assert.Equal(new DateOnly(2026, 11, 19), Assert.Single(parts).Date);
        Assert.Equal(1000, parts[0].Slice.DurationMilliseconds);
    }

    [Fact]
    public void LongIdleIntervalPreservesStateAndAllDays()
    {
        long duration = 49 * 60 * 60 * 1000L;
        var parts = DailyIntervalSplitter.Split(Slice(new(2026, 11, 19, 16, 0, 0, TimeSpan.Zero), duration, UsageState.Idle), China).ToArray();
        Assert.Equal(new long[] { 86400000, 86400000, 3600000 }, parts.Select(x => x.Slice.DurationMilliseconds));
        Assert.All(parts, x => Assert.Equal(UsageState.Idle, x.Slice.State));
        Assert.Equal(duration, parts.Sum(x => x.Slice.DurationMilliseconds));
    }

    [Fact]
    public void SuspendedGapCanBeSplitWithoutBecomingApplicationUsage()
    {
        var gap = new TrackingGap(new(2026, 11, 19, 15, 0, 0, TimeSpan.Zero), 7200000, GapReason.Suspended, 3);
        var parts = DailyIntervalSplitter.Split(gap, China).ToArray();
        Assert.Equal(2, parts.Length);
        Assert.All(parts, x => Assert.Equal(GapReason.Suspended, x.Gap.Reason));
        Assert.All(parts, x => Assert.Equal(3, x.Gap.ClockEpoch));
        Assert.Equal(7200000, parts.Sum(x => x.Gap.DurationMilliseconds));
    }

    [Fact]
    public void RequeryingDifferentZoneDoesNotMutateSource()
    {
        var original = Slice(new(2026, 11, 19, 15, 59, 59, TimeSpan.Zero), 2000);
        Assert.Equal(2, DailyIntervalSplitter.Split(original, China).Count());
        Assert.Single(DailyIntervalSplitter.Split(original, TimeZoneInfo.Utc));
        Assert.Equal(2000, original.DurationMilliseconds);
    }

    [Fact]
    public void MillisecondResolutionDoesNotLoseFractionalSecondAtMidnight()
    {
        var start = new DateTimeOffset(2026, 11, 19, 15, 59, 59, TimeSpan.Zero).AddMilliseconds(999).AddTicks(1234);
        var parts = DailyIntervalSplitter.Split(Slice(start, 2), China).ToArray();
        Assert.Equal(new long[] { 1, 1 }, parts.Select(x => x.Slice.DurationMilliseconds));
        Assert.Equal(2, parts.Sum(x => x.Slice.DurationMilliseconds));
    }

    [Fact]
    public void ZeroDurationHasNoDailyRows()
    {
        Assert.Empty(DailyIntervalSplitter.Split(Slice(DateTimeOffset.UnixEpoch, 0), China));
    }

    [Fact]
    public void NegativeDurationIsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DailyIntervalSplitter.Split(Slice(DateTimeOffset.UnixEpoch, -1), China).ToArray());
    }

    [Fact]
    public void SkippedMidnightStartsAtFirstValidInstant()
    {
        var zone = MidnightDstZone();
        var parts = DailyIntervalSplitter.Split(Slice(new(2026, 2, 28, 23, 0, 0, TimeSpan.Zero), 7200000), zone).ToArray();
        Assert.Equal(new[] { new DateOnly(2026, 2, 28), new DateOnly(2026, 3, 1) }, parts.Select(x => x.Date));
        Assert.Equal(new long[] { 3600000, 3600000 }, parts.Select(x => x.Slice.DurationMilliseconds));
    }

    [Fact]
    public void RepeatedMidnightUsesFirstOccurrenceForNewDate()
    {
        var parts = DailyIntervalSplitter.Split(Slice(new(2026, 9, 30, 22, 0, 0, TimeSpan.Zero), 10800000), MidnightDstZone()).ToArray();
        Assert.Equal(new[] { new DateOnly(2026, 9, 30), new DateOnly(2026, 10, 1) }, parts.Select(x => x.Date));
        Assert.Equal(new long[] { 3600000, 7200000 }, parts.Select(x => x.Slice.DurationMilliseconds));
    }

    [Theory]
    [InlineData(3, 1, 0, 23)]
    [InlineData(9, 30, 23, 25)]
    public void DayLengthIsNotAssumedToAlwaysBeTwentyFourHours(int month, int day, int hour, long expectedHours)
    {
        var parts = DailyIntervalSplitter.Split(Slice(new(2026, month, day, hour, 0, 0, TimeSpan.Zero), (expectedHours + 1) * 3600000), MidnightDstZone()).ToArray();
        Assert.Equal(new[] { expectedHours * 3600000, 3600000 }, parts.Select(x => x.Slice.DurationMilliseconds));
    }

    private static TimeZoneInfo MidnightDstZone()
    {
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 0, 0, 0), 3, 1);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 1, 0, 0), 10, 1);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2020, 1, 1), new DateTime(2030, 12, 31), TimeSpan.FromHours(1), start, end);
        return TimeZoneInfo.CreateCustomTimeZone("test-midnight-DST", TimeSpan.Zero, "test", "standard", "daylight", new[] { rule });
    }
}
