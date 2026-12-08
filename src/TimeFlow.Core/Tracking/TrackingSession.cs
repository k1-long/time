using System.Threading.Channels;

namespace TimeFlow.Core.Tracking;

public readonly record struct PersistedTotals(long ActiveMilliseconds, long IdleMilliseconds);
public interface ITrackingPersistence
{
    void Initialize();
    bool ReadSaveTitles();
    void WriteSaveTitles(bool value);
    PersistedTotals ReadTotals();
    bool Append(Guid runId, long sequence, TrackingUpdate update, bool saveTitles = true);
}

public sealed record MonitoringSnapshot(
    Guid RunId, bool Initialized, bool Paused, bool Locked, bool Suspended, bool SaveTitles,
    ForegroundSample? Current, long SessionActiveMilliseconds, long Samples, PersistedTotals SavedTotals,
    int PendingIntervals, DateTimeOffset? LastSavedAt, string? Error);

/// <summary>一个后台消费者串行执行采样、状态变化与 SQLite 操作；UI 只读取不可变快照。</summary>
public sealed class TrackingSession
{
    private enum Kind { Initialize, Tick, Pause, Lock, Suspend, Titles, Flush, Retry, Stop, Abort }
    private sealed record Command(Kind Kind, bool Value, TaskCompletionSource Completion);
    private sealed record Batch(long Sequence, TrackingUpdate Update, bool Titles);
    private readonly Channel<Command> commands = Channel.CreateBounded<Command>(
        new BoundedChannelOptions(64) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    private readonly ITrackingClock clock;
    private readonly IForegroundSampler sampler;
    private readonly ITrackingPersistence store;
    private readonly UsageTracker tracker;
    private readonly Func<bool>? sessionAvailable;
    private bool explicitlyLocked;

    // 桌面探测可以补足漏掉的锁定信号，但不能取消仍生效的系统锁定。
    private bool IsSessionLocked() => explicitlyLocked || sessionAvailable?.Invoke() == false;
    private readonly Guid runId = Guid.NewGuid();
    private readonly List<UsageSlice> pendingSlices = new();
    private readonly List<TrackingGap> pendingGaps = new();
    private readonly CancellationTokenSource cancellation = new();
    private readonly Task worker, timer;
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private MonitoringSnapshot snapshot;
    private Batch? inFlight;
    private ForegroundSample? current;
    private PersistedTotals saved;
    private long sequence = 1, lastFlush, sessionActive, samples;
    private bool initialized, saveTitles = true;
    private string? error;
    private DateTimeOffset? lastSaved;
    private int tickQueued;

    public TrackingSession(ITrackingClock clock, IForegroundSampler sampler, ITrackingPersistence store, bool automaticSampling = true, Func<bool>? sessionAvailable = null)
    {
        this.clock = clock; this.sampler = sampler; this.store = store;
        this.sessionAvailable = sessionAvailable;
        tracker = new(clock);
        snapshot = new(runId, false, false, false, false, true, null, 0, 0, default, 0, null, null);
        commands.Writer.TryWrite(new(Kind.Initialize, false, ready));
        worker = Task.Run(Consume);
        timer = automaticSampling ? Task.Run(ProduceTicks) : Task.CompletedTask;
    }

    public Task Ready => ready.Task;
    public MonitoringSnapshot Snapshot => Volatile.Read(ref snapshot);
    public Task SampleNowAsync() => Send(Kind.Tick);
    public Task SetPausedAsync(bool value) => Send(Kind.Pause, value);
    public Task SetLockedAsync(bool value) => Send(Kind.Lock, value);
    public Task SetSuspendedAsync(bool value) => Send(Kind.Suspend, value);
    public Task SetSaveTitlesAsync(bool value) => Send(Kind.Titles, value);
    public Task FlushAsync() => Send(Kind.Flush);
    public Task RetryAsync() => Send(Kind.Retry);

    public async Task StopAsync()
    {
        if (worker.IsCompleted) return;
        await Send(Kind.Stop).ConfigureAwait(false);
        await worker.ConfigureAwait(false);
        await timer.ConfigureAwait(false);
    }

    public async Task AbortAsync()
    {
        if (worker.IsCompleted) return;
        await Send(Kind.Abort).ConfigureAwait(false);
        await worker.ConfigureAwait(false);
        await timer.ConfigureAwait(false);
    }

    private async Task Send(Kind kind, bool value = false)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await commands.Writer.WriteAsync(new(kind, value, completion)).ConfigureAwait(false);
        await completion.Task.ConfigureAwait(false);
    }

    private async Task ProduceTicks()
    {
        using var periodic = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await periodic.WaitForNextTickAsync(cancellation.Token).ConfigureAwait(false))
            {
                // 数据库阻塞时最多排队一个定时采样；恢复后的长间隔由核心标记为缺口。
                if (Interlocked.CompareExchange(ref tickQueued, 1, 0) != 0) continue;
                var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                if (!commands.Writer.TryWrite(new(Kind.Tick, false, completion)))
                    Interlocked.Exchange(ref tickQueued, 0);
                else _ = completion.Task.ContinueWith(t => _ = t.Exception,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
    }

    private async Task Consume()
    {
        await foreach (var command in commands.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            bool stop = false;
            try
            {
                if (command.Kind == Kind.Tick) Interlocked.Exchange(ref tickQueued, 0);
                switch (command.Kind)
                {
                    case Kind.Initialize:
                        Initialize(); break;
                    case Kind.Tick:
                        if (initialized && error is null && sessionAvailable is not null)
                        {
                            bool locked = IsSessionLocked();
                            if (locked != tracker.IsLocked)
                            {
                                Add(tracker.SetLocked(locked)); current = null; Flush();
                            }
                        }
                        if (initialized && error is null && tracker.IsRunning)
                        {
                            var sample = sampler.Capture();
                            var previous = current;
                            Add(tracker.Observe(sample));
                            current = sample;
                            samples++;
                            bool boundary = previous is not null &&
                                (previous.Identity != sample.Identity || previous.WindowTitle != sample.WindowTitle ||
                                 InputIdle.IsIdle(previous.IdleDuration) != InputIdle.IsIdle(sample.IdleDuration));
                            if (boundary || clock.GetCurrent().MonotonicMilliseconds - lastFlush >= 5000) Flush();
                        }
                        break;
                    case Kind.Pause:
                        EnsureInitialized();
                        if (command.Value) Add(tracker.Pause()); else { EnsureHealthy(); Add(tracker.Resume()); }
                        current = null; Flush(); break;
                    case Kind.Lock:
                        explicitlyLocked = command.Value;
                        Add(tracker.SetLocked(IsSessionLocked())); current = null;
                        if (initialized && error is null) Flush();
                        break;
                    case Kind.Suspend:
                        Add(tracker.SetSuspended(command.Value)); current = null;
                        if (initialized && error is null) Flush();
                        break;
                    case Kind.Titles:
                        EnsureHealthy();
                        // 在旧策略下结算到设置变化的边界，避免重新开启保存时追溯记录关闭期间的标题。
                        if (tracker.IsRunning)
                        {
                            var boundarySample = sampler.Capture();
                            Add(tracker.Observe(boundarySample));
                            current = boundarySample; samples++;
                        }
                        Flush();
                        store.WriteSaveTitles(command.Value); saveTitles = command.Value; break;
                    case Kind.Flush:
                        EnsureInitialized(); Flush(); break;
                    case Kind.Retry:
                        if (!initialized) Initialize();
                        Flush(); saveTitles = store.ReadSaveTitles(); error = null; break;
                    case Kind.Stop:
                        if (initialized)
                        {
                            // 已暂停时也要关闭最后一段暂停/锁屏缺口；这里只结算状态，不调用采样器。
                            if (tracker.IsPaused) Add(tracker.Resume());
                            Add(tracker.Pause()); current = null; Flush();
                        }
                        stop = true; break;
                    case Kind.Abort:
                        stop = true; break;
                }
                Publish();
                command.Completion.TrySetResult();
            }
            catch (Exception exception)
            {
                // 保留原批次及序号，停止后续采样。重试必须先重放原批次，防止提交结果不明时重复计时。
                error = $"操作失败（{exception.GetType().Name}），监控已暂停。请检查数据目录与磁盘后重试保存。";
                var stopped = tracker.Pause();
                if (pendingSlices.Count + pendingGaps.Count + stopped.Slices.Count + stopped.Gaps.Count <= 4096) Add(stopped);
                sessionActive = 0;
                current = null;
                Publish();
                if (command.Kind == Kind.Initialize) command.Completion.TrySetResult();
                else command.Completion.TrySetException(new InvalidOperationException(error, exception));
            }
            if (!stop) continue;
            cancellation.Cancel();
            commands.Writer.TryComplete();
            while (commands.Reader.TryRead(out var abandoned))
                abandoned.Completion.TrySetException(new ObjectDisposedException(nameof(TrackingSession)));
            return;
        }
    }

    private void Initialize()
    {
        store.Initialize();
        saveTitles = store.ReadSaveTitles();
        saved = store.ReadTotals();
        initialized = true;
        lastFlush = clock.GetCurrent().MonotonicMilliseconds;
    }

    private void EnsureInitialized()
    {
        if (!initialized) throw new InvalidOperationException("Storage is not initialized.");
    }
    private void EnsureHealthy()
    {
        EnsureInitialized();
        if (error is not null) throw new InvalidOperationException("Retry the pending batch before resuming.");
    }
    private void Add(TrackingUpdate update)
    {
        if (pendingSlices.Count + pendingGaps.Count + update.Slices.Count + update.Gaps.Count > 4096)
            throw new InvalidOperationException("Pending interval limit exceeded.");
        pendingSlices.AddRange(update.Slices);
        pendingGaps.AddRange(update.Gaps);
        sessionActive = update.CurrentSessionActiveMilliseconds;
    }
    private void Flush()
    {
        EnsureInitialized();
        while (inFlight is not null || pendingSlices.Count + pendingGaps.Count > 0)
        {
            if (inFlight is null)
            {
                var update = new TrackingUpdate(pendingSlices.ToArray(), pendingGaps.ToArray(), null, 0, false);
                inFlight = new(sequence, update, saveTitles);
                pendingSlices.Clear(); pendingGaps.Clear();
            }
            store.Append(runId, inFlight.Sequence, inFlight.Update, inFlight.Titles);
            saved = new(saved.ActiveMilliseconds + inFlight.Update.ActiveMilliseconds,
                saved.IdleMilliseconds + inFlight.Update.IdleMilliseconds);
            sequence++;
            inFlight = null;
            lastSaved = clock.GetCurrent().UtcNow;
        }
        lastFlush = clock.GetCurrent().MonotonicMilliseconds;
    }
    private void Publish() => Volatile.Write(ref snapshot, new(runId, initialized, tracker.IsPaused,
        tracker.IsLocked, tracker.IsSuspended, saveTitles, current, sessionActive, samples, saved,
        pendingSlices.Count + pendingGaps.Count + (inFlight?.Update.Slices.Count ?? 0) + (inFlight?.Update.Gaps.Count ?? 0),
        lastSaved, error));
}
