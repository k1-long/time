using TimeFlow.Core.Tracking;
using Xunit;

namespace TimeFlow.Core.Tests;

public sealed partial class UsageTrackerTests
{
    private static ForegroundSample Sample(string app = "a", double? idleSeconds = 0, string title = "title") =>
        new(DateTimeOffset.UnixEpoch, app, app.ToUpperInvariant(), title, null,
            idleSeconds is { } age ? TimeSpan.FromSeconds(age) : null, null);

    [Fact]
    public void FirstObservationDoesNotInventEarlierHistory()
    {
        var tracker = new UsageTracker(new FakeClock());
        var result = tracker.Observe(Sample(idleSeconds: 900));
        Assert.Empty(result.Slices);
        Assert.Empty(result.Gaps);
        Assert.Equal(0, result.CurrentSessionActiveMilliseconds);
    }

    [Theory]
    [InlineData(298, 1000, 1000, 0)]
    [InlineData(299, 1000, 1000, 0)]
    [InlineData(299.5, 1000, 500, 500)]
    [InlineData(300, 1000, 0, 1000)]
    [InlineData(301, 1000, 0, 1000)]
    public void IdleBoundarySplitsWithoutRetroactiveReclassification(double age, long elapsed, long active, long idle)
    {
        var clock = new FakeClock();
        var tracker = new UsageTracker(clock);
        tracker.Observe(Sample(idleSeconds: age));
        clock.Advance(elapsed);
        var result = tracker.Observe(Sample(idleSeconds: age + elapsed / 1000d));
        Assert.Equal(active, result.ActiveMilliseconds);
        Assert.Equal(idle, result.IdleMilliseconds);
        Assert.Equal(elapsed, result.ForegroundMilliseconds);
        Assert.All(result.Slices, x => Assert.True(x.DurationMilliseconds > 0));
        if (result.Slices.Count == 2) Assert.Equal(result.Slices[0].EndUtc, result.Slices[1].StartUtc);
    }

    [Fact]
    public void ReturningInputSplitsIdleAndResumesSameApplicationSession()
    {
        var clock = new FakeClock();
        var tracker = new UsageTracker(clock);
        tracker.Observe(Sample(idleSeconds: 299));
        clock.Advance(2000);
        var boundary = tracker.Observe(Sample(idleSeconds: 301));
        Assert.Equal(1000, boundary.CurrentSessionActiveMilliseconds);
        clock.Advance(1000);
        var result = tracker.Observe(Sample(idleSeconds: 0.25));
        Assert.Equal(750, result.IdleMilliseconds);
        Assert.Equal(250, result.ActiveMilliseconds);
        Assert.Equal(1250, result.CurrentSessionActiveMilliseconds);
    }

    [Fact]
    public void NewInputInsideThresholdIntervalPreservesAllThreeParts()
    {
        var clock = new FakeClock();
        var tracker = new UsageTracker(clock);
        tracker.Observe(Sample(idleSeconds: 299.5));
        clock.Advance(1000);
        var result = tracker.Observe(Sample(idleSeconds: 0.2));
        Assert.Equal(new[] { UsageState.Active, UsageState.Idle, UsageState.Active }, result.Slices.Select(x => x.State));
        Assert.Equal(new long[] { 500, 300, 200 }, result.Slices.Select(x => x.DurationMilliseconds));
        Assert.Equal(700, result.ActiveMilliseconds);
    }

    [Fact]
    public void SwitchingApplicationsSettlesOldThenResetsNewSession()
    {
        var clock = new FakeClock();
        var tracker = new UsageTracker(clock);
        tracker.Observe(Sample());
        clock.Advance(1000);
        var switched = tracker.Observe(Sample("b"));
        Assert.Equal("a", Assert.Single(switched.Slices).ApplicationIdentity);
        Assert.Equal("b", switched.CurrentApplicationIdentity);
        Assert.Equal(0, switched.CurrentSessionActiveMilliseconds);
        clock.Advance(1000);
        Assert.Equal(1000, tracker.Observe(Sample("b")).CurrentSessionActiveMilliseconds);
        clock.Advance(1000);
        Assert.Equal(0, tracker.Observe(Sample("a")).CurrentSessionActiveMilliseconds);
    }

    [Fact]
    public void SameApplicationTitleChangeDoesNotResetSession()
    {
        var clock = new FakeClock();
        var tracker = new UsageTracker(clock);
        tracker.Observe(Sample(title: "first"));
        clock.Advance(1000);
        var first = tracker.Observe(Sample(title: "second"));
        clock.Advance(1000);
        var second = tracker.Observe(Sample(title: "second"));
        Assert.Equal("first", Assert.Single(first.Slices).WindowTitle);
        Assert.Equal("second", Assert.Single(second.Slices).WindowTitle);
        Assert.Equal(2000, second.CurrentSessionActiveMilliseconds);
    }

    [Fact]
    public void PauseClosesOldIntervalAndResumeDoesNotCountPausedTime()
    {
        var clock = new FakeClock();
        var tracker = new UsageTracker(clock);
        tracker.Observe(Sample());
        clock.Advance(1000);
        Assert.Equal(1000, tracker.Pause().ActiveMilliseconds);
        Assert.False(tracker.IsRunning);
        Assert.Throws<InvalidOperationException>(() => tracker.Observe(Sample()));
        clock.Advance(60000);
        var resumed = tracker.Resume();
        Assert.True(tracker.IsRunning);
        Assert.Equal(60000, Assert.Single(resumed.Gaps).DurationMilliseconds);
        Assert.Equal(GapReason.Paused, resumed.Gaps[0].Reason);
        Assert.Empty(tracker.Observe(Sample()).Slices);
        clock.Advance(1000);
        Assert.Equal(1000, tracker.Observe(Sample()).CurrentSessionActiveMilliseconds);
    }

    [Fact]
    public void DuplicatePauseAndResumeDoNotDuplicateIntervals()
    {
        var clock = new FakeClock();
        var tracker = new UsageTracker(clock);
        tracker.Observe(Sample());
        clock.Advance(1000);
        tracker.Pause();
        clock.Advance(1000);
        Assert.Empty(tracker.Pause().Gaps);
        clock.Advance(1000);
        Assert.Equal(2000, Assert.Single(tracker.Resume().Gaps).DurationMilliseconds);
        Assert.Empty(tracker.Resume().Gaps);
    }

    [Fact]
    public void LongSamplingGapIsExplicitAndBreaksContinuousSession()
    {
        var clock = new FakeClock();
        var tracker = new UsageTracker(clock);
        tracker.Observe(Sample());
        clock.Advance(1000);
        tracker.Observe(Sample());
        clock.Advance(5001);
        var result = tracker.Observe(Sample());
        Assert.Empty(result.Slices);
        Assert.Equal(GapReason.Unobserved, Assert.Single(result.Gaps).Reason);
        Assert.Equal(5001, result.Gaps[0].DurationMilliseconds);
        Assert.Equal(0, result.CurrentSessionActiveMilliseconds);
    }

    [Fact]
    public void FiveSecondIntervalIsStillObserved()
    {
        var clock = new FakeClock();
        var tracker = new UsageTracker(clock);
        tracker.Observe(Sample());
        clock.Advance(5000);
        Assert.Equal(5000, tracker.Observe(Sample()).ActiveMilliseconds);
    }

    [Fact]
    public void UnknownApplicationNeverInheritsPreviousIdentity()
    {
        var clock = new FakeClock();
        var tracker = new UsageTracker(clock);
        tracker.Observe(Sample("a"));
        clock.Advance(1000);
        tracker.Observe(Sample("unknown"));
        clock.Advance(1000);
        var result = tracker.Observe(Sample("unknown"));
        Assert.Equal("unknown", Assert.Single(result.Slices).ApplicationIdentity);
        Assert.Equal(1000, result.ForegroundMilliseconds);
    }

    [Fact]
    public void MissingInputAgeProducesGapInsteadOfInventingActiveTime()
    {
        var clock = new FakeClock();
        var tracker = new UsageTracker(clock);
        tracker.Observe(Sample(idleSeconds: null));
        clock.Advance(1000);
        var result = tracker.Observe(Sample());
        Assert.Empty(result.Slices);
        Assert.Equal(GapReason.InputUnavailable, Assert.Single(result.Gaps).Reason);
        Assert.Equal(0, result.CurrentSessionActiveMilliseconds);
    }

    [Theory]
    [InlineData(-3600000)]
    [InlineData(3600000)]
    public void WallClockChangeCannotChangeMeasuredDuration(long wallAdjustment)
    {
        var clock = new FakeClock();
        var tracker = new UsageTracker(clock);
        tracker.Observe(Sample());
        clock.Advance(1000);
        clock.Wall = clock.Wall.AddMilliseconds(wallAdjustment);
        var result = tracker.Observe(Sample());
        Assert.True(result.ClockAdjusted);
        Assert.Equal(1000, result.ActiveMilliseconds);
        Assert.Equal(1000, result.CurrentSessionActiveMilliseconds);
        Assert.Equal(1000, (Assert.Single(result.Slices).EndUtc - result.Slices[0].StartUtc).TotalMilliseconds);
    }

    [Fact]
    public void InvalidMonotonicClockIsRejectedWithoutCorruptingPriorSample()
    {
        var clock = new FakeClock();
        var tracker = new UsageTracker(clock);
        tracker.Observe(Sample());
        clock.Elapsed = -1;
        Assert.Throws<InvalidOperationException>(() => tracker.Observe(Sample("b")));
        clock.Elapsed = 1000;
        var result = tracker.Observe(Sample());
        Assert.Equal("a", Assert.Single(result.Slices).ApplicationIdentity);
        Assert.Equal(1000, result.ActiveMilliseconds);
    }

    [Fact]
    public void ZeroLengthObservationDoesNotEmitZeroLengthSlices()
    {
        var tracker = new UsageTracker(new FakeClock());
        tracker.Observe(Sample());
        Assert.Empty(tracker.Observe(Sample()).Slices);
    }

    [Fact]
    public void LargeConfiguredGapStillRespectsNewInputIdleThreshold()
    {
        var clock = new FakeClock();
        var tracker = new UsageTracker(clock, 700000);
        tracker.Observe(Sample(idleSeconds: 1000));
        clock.Advance(601000);
        var result = tracker.Observe(Sample(idleSeconds: 600));
        Assert.Equal(300000, result.ActiveMilliseconds);
        Assert.Equal(301000, result.IdleMilliseconds);
        Assert.Equal(601000, result.ForegroundMilliseconds);
    }

    private sealed class FakeClock : ITrackingClock
    {
        public DateTimeOffset Wall { get; set; } = new(2026, 11, 19, 8, 0, 0, TimeSpan.Zero);
        public long Elapsed { get; set; }
        public TrackingInstant GetCurrent() => new(Wall, Elapsed);
        public void Advance(long milliseconds)
        {
            Elapsed += milliseconds;
            Wall = Wall.AddMilliseconds(milliseconds);
        }
    }
}
