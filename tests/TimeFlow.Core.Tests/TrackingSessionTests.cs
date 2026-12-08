using TimeFlow.Core.Tracking;
using Xunit;

namespace TimeFlow.Core.Tests;

public sealed class TrackingSessionTests
{
    [Fact]
    public async Task SavesAtFiveSecondsAndFlushesFinalPartialIntervalOnStop()
    {
        var clock = new Clock(); var sampler = new Sampler(); var store = new Store();
        var session = new TrackingSession(clock, sampler, store, false);
        await session.Ready;
        await session.SampleNowAsync();
        clock.Advance(4999); await session.SampleNowAsync();
        Assert.Equal(0, store.Total);
        clock.Advance(1); await session.SampleNowAsync();
        Assert.Equal(5000, store.Total);
        clock.Advance(500); await session.SampleNowAsync();
        Assert.Equal(5000, store.Total);
        await session.StopAsync();
        Assert.Equal(5500, store.Total);
        Assert.Equal(0, session.Snapshot.PendingIntervals);
    }

    [Fact]
    public async Task PausedAndLockedSessionsDoNotInvokeSampler()
    {
        var clock = new Clock(); var sampler = new Sampler(); var store = new Store();
        var session = new TrackingSession(clock, sampler, store, false);
        await session.Ready;
        await session.SampleNowAsync();
        clock.Advance(1000); await session.SetPausedAsync(true);
        int count = sampler.Count;
        clock.Advance(60000); await session.SampleNowAsync();
        Assert.Equal(count, sampler.Count);
        await session.SetLockedAsync(true);
        await session.SetPausedAsync(false);
        await session.SampleNowAsync();
        Assert.Equal(count, sampler.Count);
        await session.SetLockedAsync(false);
        await session.SampleNowAsync();
        Assert.Equal(count + 1, sampler.Count);
        await session.StopAsync();
        Assert.Equal(1000, store.Total);
    }

    [Fact]
    public async Task ApplicationBoundaryTriggersImmediateSaveAndResetsSession()
    {
        var clock = new Clock(); var sampler = new Sampler(); var store = new Store();
        var session = new TrackingSession(clock, sampler, store, false);
        await session.Ready; await session.SampleNowAsync();
        sampler.Identity = "b"; clock.Advance(1000); await session.SampleNowAsync();
        Assert.Equal(1000, store.Total);
        Assert.Equal(0, session.Snapshot.SessionActiveMilliseconds);
        await session.StopAsync();
    }

    [Fact]
    public async Task UncertainCommitRetriesIdenticalBatchWithoutDoubleCounting()
    {
        var clock = new Clock(); var store = new Store { ThrowAfterCommit = true };
        var session = new TrackingSession(clock, new Sampler(), store, false);
        await session.Ready; await session.SampleNowAsync();
        clock.Advance(5000);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.SampleNowAsync());
        Assert.True(session.Snapshot.Paused);
        Assert.NotNull(session.Snapshot.Error);
        Assert.True(session.Snapshot.PendingIntervals > 0);
        Assert.Equal(5000, store.Total);
        await session.RetryAsync();
        Assert.Null(session.Snapshot.Error);
        Assert.True(session.Snapshot.Paused);
        Assert.Equal(5000, store.Total);
        Assert.Equal(5000, session.Snapshot.SavedTotals.ActiveMilliseconds);
        await session.StopAsync();
    }

    [Fact]
    public async Task FailedWriteIsVisibleAndResumingRequiresRetry()
    {
        var clock = new Clock(); var store = new Store { FailWrites = true };
        var session = new TrackingSession(clock, new Sampler(), store, false);
        await session.Ready; await session.SampleNowAsync();
        clock.Advance(5000);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.SampleNowAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.SetPausedAsync(false));
        store.FailWrites = false;
        await session.RetryAsync();
        Assert.Equal(5000, store.Total);
        await session.SetPausedAsync(false);
        Assert.False(session.Snapshot.Paused);
        await session.StopAsync();
    }

    [Fact]
    public async Task TitlePolicyIsPersistedBeforeFutureSamplesAndRestoredOnRestart()
    {
        var clock = new Clock(); var store = new Store();
        var session = new TrackingSession(clock, new Sampler(), store, false);
        await session.Ready;
        await session.SetSaveTitlesAsync(false);
        await session.SampleNowAsync();
        clock.Advance(1000); await session.SampleNowAsync();
        await session.StopAsync();
        Assert.False(store.LastTitles);
        var restarted = new TrackingSession(clock, new Sampler(), store, false);
        await restarted.Ready;
        Assert.False(restarted.Snapshot.SaveTitles);
        Assert.Equal(1000, restarted.Snapshot.SavedTotals.ActiveMilliseconds);
        await restarted.StopAsync();
    }

    [Fact]
    public async Task DesktopUnavailableAtStartupPreventsFirstCapture()
    {
        var clock = new Clock(); var sampler = new Sampler(); bool available = false;
        var session = new TrackingSession(clock, sampler, new Store(), false, () => available);
        await session.Ready; await session.SampleNowAsync();
        Assert.True(session.Snapshot.Locked); Assert.Equal(0, sampler.Count);
        available = true; await session.SampleNowAsync();
        Assert.False(session.Snapshot.Locked); Assert.Equal(1, sampler.Count);
        await session.StopAsync();
    }

    [Fact]
    public async Task ExplicitLockSurvivesAvailableDesktopUntilUnlock()
    {
        var clock = new Clock();
        var sampler = new Sampler();
        var desktopAvailable = true;
        var session = new TrackingSession(clock, sampler, new Store(), false, () => desktopAvailable);
        await session.Ready;
        try
        {
            await session.SetLockedAsync(true);
            clock.Advance(1000);
            await session.SampleNowAsync();
            Assert.True(session.Snapshot.Locked);
            Assert.Equal(0, sampler.Count);

            desktopAvailable = false;
            await session.SetLockedAsync(false);
            Assert.True(session.Snapshot.Locked);
            await session.SampleNowAsync();
            Assert.Equal(0, sampler.Count);

            desktopAvailable = true;
            await session.SampleNowAsync();
            Assert.False(session.Snapshot.Locked);
            Assert.Equal(1, sampler.Count);
        }
        finally
        {
            await session.StopAsync();
        }
    }

    [Fact]
    public async Task NewRunLoadsHistoryButDoesNotContinuePreviousSession()
    {
        var clock = new Clock(); var store = new Store();
        var first = new TrackingSession(clock, new Sampler(), store, false);
        await first.Ready; await first.SampleNowAsync();
        clock.Advance(1000); await first.SampleNowAsync(); await first.StopAsync();
        clock.Advance(86400000);
        var second = new TrackingSession(clock, new Sampler(), store, false);
        await second.Ready; await second.SampleNowAsync();
        Assert.NotEqual(first.Snapshot.RunId, second.Snapshot.RunId);
        Assert.Equal(0, second.Snapshot.SessionActiveMilliseconds);
        Assert.Equal(1000, second.Snapshot.SavedTotals.ActiveMilliseconds);
        await second.StopAsync();
        Assert.Equal(1000, store.Total);
    }

    [Fact]
    public async Task ChangingTitlePolicySettlesOldIntervalWithoutResettingSession()
    {
        var clock = new Clock(); var store = new Store();
        var session = new TrackingSession(clock, new Sampler(), store, false);
        await session.Ready; await session.SampleNowAsync();
        clock.Advance(1000); await session.SetSaveTitlesAsync(false);
        clock.Advance(1000); await session.SetSaveTitlesAsync(true);
        clock.Advance(1000); await session.SampleNowAsync();
        Assert.Equal(3000, session.Snapshot.SessionActiveMilliseconds);
        await session.StopAsync();
        Assert.Equal(new[] { true, false, true }, store.Policies);
        Assert.Equal(3000, store.Total);
    }

    [Fact]
    public async Task StoppingWhilePausedClosesGapWithoutSamplingOrCountingUsage()
    {
        var clock = new Clock(); var sampler = new Sampler(); var store = new Store();
        var session = new TrackingSession(clock, sampler, store, false);
        await session.Ready; await session.SampleNowAsync();
        clock.Advance(1000); await session.SetPausedAsync(true);
        int samples = sampler.Count;
        clock.Advance(60000); await session.StopAsync();
        Assert.Equal(samples, sampler.Count);
        Assert.Equal(1000, store.Total);
        Assert.Equal(60000, store.GapTotal);
    }

    private sealed class Clock : ITrackingClock
    {
        private long milliseconds;
        public TrackingInstant GetCurrent() => new(DateTimeOffset.UnixEpoch.AddMilliseconds(milliseconds), milliseconds);
        public void Advance(long value) => milliseconds += value;
    }
    private sealed class Sampler : IForegroundSampler
    {
        public int Count;
        public string Identity = "a";
        public ForegroundSample Capture()
        {
            Count++;
            return new(DateTimeOffset.UnixEpoch, Identity, Identity, "synthetic-title", null, TimeSpan.Zero, null);
        }
    }
    private sealed class Store : ITrackingPersistence
    {
        private readonly HashSet<(Guid, long)> committed = new();
        public long Total, GapTotal;
        public List<bool> Policies = new();
        public bool ThrowAfterCommit, FailWrites, LastTitles = true;
        public void Initialize() { }
        public bool ReadSaveTitles() => LastTitles;
        public void WriteSaveTitles(bool value) => LastTitles = value;
        public PersistedTotals ReadTotals() => new(Total, 0);
        public bool Append(Guid runId, long sequence, TrackingUpdate update, bool saveTitles = true)
        {
            if (FailWrites) throw new IOException("synthetic failure");
            if (!committed.Add((runId, sequence))) return false;
            if (update.Slices.Count > 0) Policies.Add(saveTitles);
            LastTitles = saveTitles; Total += update.ActiveMilliseconds;
            GapTotal += update.Gaps.Sum(x => x.DurationMilliseconds);
            if (ThrowAfterCommit) { ThrowAfterCommit = false; throw new IOException("synthetic uncertain commit"); }
            return true;
        }
    }
}
