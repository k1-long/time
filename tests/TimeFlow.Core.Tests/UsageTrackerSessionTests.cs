using TimeFlow.Core.Tracking;
using Xunit;

namespace TimeFlow.Core.Tests;

public sealed partial class UsageTrackerTests
{
    [Fact]
    public void SubMillisecondClockReadSkewCannotOverlapAdjacentSlices()
    {
        var clock = new FakeClock();
        var tracker = new UsageTracker(clock);
        tracker.Observe(Sample());
        clock.Advance(1000);
        var first = tracker.Observe(Sample());
        clock.Advance(1000);
        clock.Wall = clock.Wall.AddMilliseconds(-1);
        var second = tracker.Observe(Sample());
        Assert.Equal(Assert.Single(first.Slices).EndUtc, Assert.Single(second.Slices).StartUtc);
        clock.Advance(1000);
        clock.Wall = clock.Wall.AddMilliseconds(2);
        var third = tracker.Observe(Sample());
        Assert.Equal(Assert.Single(second.Slices).EndUtc, Assert.Single(third.Slices).StartUtc);
        Assert.False(third.ClockAdjusted);
        Assert.Equal(3000, first.ActiveMilliseconds + second.ActiveMilliseconds + third.ActiveMilliseconds);
    }

    [Fact]
    public void LockClosesUsageAndUnlockBeginsNewContinuousSession()
    {
        var clock = new FakeClock();
        var tracker = new UsageTracker(clock);
        tracker.Observe(Sample());
        clock.Advance(1000);
        Assert.Equal(1000, tracker.SetLocked(true).ActiveMilliseconds);
        Assert.False(tracker.IsRunning);
        Assert.Throws<InvalidOperationException>(() => tracker.Observe(Sample()));
        clock.Advance(60000);
        var unlocked = tracker.SetLocked(false);
        Assert.Empty(unlocked.Slices);
        Assert.Equal(GapReason.Locked, Assert.Single(unlocked.Gaps).Reason);
        Assert.Equal(60000, unlocked.Gaps[0].DurationMilliseconds);
        Assert.Empty(tracker.Observe(Sample()).Slices);
        clock.Advance(1000);
        Assert.Equal(1000, tracker.Observe(Sample()).CurrentSessionActiveMilliseconds);
    }

    [Fact]
    public void SuspendDoesNotAccumulateOvernightForegroundTime()
    {
        var clock = new FakeClock();
        var tracker = new UsageTracker(clock);
        tracker.Observe(Sample());
        clock.Advance(1000);
        tracker.SetSuspended(true);
        clock.Advance(8 * 60 * 60 * 1000);
        var resumed = tracker.SetSuspended(false);
        Assert.Empty(resumed.Slices);
        Assert.Equal(GapReason.Suspended, Assert.Single(resumed.Gaps).Reason);
        Assert.Equal(28800000, resumed.Gaps[0].DurationMilliseconds);
        Assert.True(tracker.IsRunning);
        Assert.Equal(0, tracker.Observe(Sample()).CurrentSessionActiveMilliseconds);
    }

    [Fact]
    public void UnlockDoesNotCancelManualPause()
    {
        var clock = new FakeClock();
        var tracker = new UsageTracker(clock);
        tracker.Observe(Sample());
        tracker.Pause();
        clock.Advance(1000);
        var locked = tracker.SetLocked(true);
        clock.Advance(1000);
        var unlocked = tracker.SetLocked(false);
        Assert.True(tracker.IsPaused);
        Assert.False(tracker.IsRunning);
        Assert.Equal(GapReason.Paused, Assert.Single(locked.Gaps).Reason);
        Assert.Equal(GapReason.Locked, Assert.Single(unlocked.Gaps).Reason);
        clock.Advance(1000);
        var resumed = tracker.Resume();
        Assert.Equal(GapReason.Paused, Assert.Single(resumed.Gaps).Reason);
        Assert.Equal(3000, locked.Gaps.Concat(unlocked.Gaps).Concat(resumed.Gaps).Sum(x => x.DurationMilliseconds));
        Assert.True(tracker.IsRunning);
    }

    [Fact]
    public void ResumingManualPauseDuringLockStillBlocksSampling()
    {
        var clock = new FakeClock();
        var tracker = new UsageTracker(clock);
        tracker.SetLocked(true);
        tracker.Pause();
        clock.Advance(1000);
        tracker.Resume();
        Assert.False(tracker.IsPaused);
        Assert.True(tracker.IsLocked);
        Assert.False(tracker.IsRunning);
        Assert.Throws<InvalidOperationException>(() => tracker.Observe(Sample()));
        tracker.SetLocked(false);
        Assert.True(tracker.IsRunning);
    }

    [Fact]
    public void WakingComputerDoesNotUnlockSession()
    {
        var tracker = new UsageTracker(new FakeClock());
        tracker.SetLocked(true);
        tracker.SetSuspended(true);
        Assert.Equal(SessionAvailability.Suspended, tracker.SessionState);
        tracker.SetSuspended(false);
        Assert.Equal(SessionAvailability.Locked, tracker.SessionState);
        Assert.False(tracker.IsRunning);
        tracker.SetLocked(false);
        Assert.True(tracker.IsRunning);
    }

    [Fact]
    public void PauseDuringLockRemainsInEffectAfterUnlock()
    {
        var tracker = new UsageTracker(new FakeClock());
        tracker.SetLocked(true);
        tracker.Pause();
        tracker.SetLocked(false);
        Assert.True(tracker.IsPaused);
        Assert.False(tracker.IsRunning);
    }

    [Fact]
    public void DuplicateLockEventsDoNotDuplicateGap()
    {
        var clock = new FakeClock();
        var tracker = new UsageTracker(clock);
        tracker.SetLocked(true);
        clock.Advance(1000);
        Assert.Empty(tracker.SetLocked(true).Gaps);
        clock.Advance(1000);
        Assert.Equal(2000, Assert.Single(tracker.SetLocked(false).Gaps).DurationMilliseconds);
        Assert.Empty(tracker.SetLocked(false).Gaps);
    }

    [Fact]
    public void BackwardMonotonicTimeDuringLockIsRejected()
    {
        var clock = new FakeClock();
        var tracker = new UsageTracker(clock);
        tracker.SetLocked(true);
        clock.Elapsed = -1;
        Assert.Throws<InvalidOperationException>(() => tracker.SetLocked(false));
        Assert.True(tracker.IsLocked);
        clock.Elapsed = 1000;
        Assert.Equal(1000, Assert.Single(tracker.SetLocked(false).Gaps).DurationMilliseconds);
    }

    [Theory]
    [InlineData(-3600000)]
    [InlineData(3600000)]
    public void ClockAdjustmentStartsSeparateMappingForNextInterval(long adjustment)
    {
        var clock = new FakeClock();
        var tracker = new UsageTracker(clock);
        tracker.Observe(Sample());
        clock.Advance(1000);
        clock.Wall = clock.Wall.AddMilliseconds(adjustment);
        var before = tracker.Observe(Sample());
        clock.Advance(1000);
        var after = tracker.Observe(Sample());
        Assert.True(before.ClockAdjusted);
        Assert.False(after.ClockAdjusted);
        Assert.Equal(0, Assert.Single(before.Slices).ClockEpoch);
        Assert.Equal(1, Assert.Single(after.Slices).ClockEpoch);
        Assert.Equal(2000, before.ActiveMilliseconds + after.ActiveMilliseconds);
    }
}
