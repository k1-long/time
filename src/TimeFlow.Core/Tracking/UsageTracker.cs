namespace TimeFlow.Core.Tracking;

/// <summary>
/// 单线程计时状态机。由调用方提供时钟及采样，不调用 Windows API、数据库或 UI。
/// 区间均为半开区间；无输入满五分钟后才计空闲，不追溯阈值前的时间。
/// </summary>
public sealed class UsageTracker
{
    private readonly ITrackingClock clock;
    private readonly long maximumSampleGapMilliseconds;
    private ForegroundSample? previousSample;
    private TrackingInstant? previousInstant;
    private TrackingInstant? blockedAt;
    private TrackingInstant? lastClockReading;
    private long sessionActiveMilliseconds;
    private long clockEpoch;

    public bool IsPaused { get; private set; }
    public bool IsLocked { get; private set; }
    public bool IsSuspended { get; private set; }
    public SessionAvailability SessionState => IsSuspended ? SessionAvailability.Suspended
        : IsLocked ? SessionAvailability.Locked : SessionAvailability.Available;
    public bool IsRunning => !IsPaused && SessionState == SessionAvailability.Available;

    public UsageTracker(ITrackingClock clock, long maximumSampleGapMilliseconds = 5000)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumSampleGapMilliseconds);
        this.clock = clock;
        this.maximumSampleGapMilliseconds = maximumSampleGapMilliseconds;
    }

    public TrackingUpdate Observe(ForegroundSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        if (!IsRunning) throw new InvalidOperationException("Monitoring is paused or the session is unavailable.");
        if (string.IsNullOrWhiteSpace(sample.Identity)) throw new ArgumentException("An explicit application identity is required.", nameof(sample));
        if (sample.IdleDuration < TimeSpan.Zero) throw new ArgumentException("Input age cannot be negative.", nameof(sample));

        TrackingInstant now = ReadClock();
        var result = Settle(now, sample.IdleDuration);
        // 墙钟回拨后同一 UTC 标签可能再次出现；不同映射编号禁止后续存储误合并。
        if (result.ClockAdjusted) clockEpoch++;
        // 在边界结算上一软件，切换之后新软件本次计时从零开始。
        if (previousSample?.Identity != sample.Identity)
            sessionActiveMilliseconds = 0;
        previousSample = sample;
        previousInstant = now;
        return result with { CurrentApplicationIdentity = sample.Identity, CurrentSessionActiveMilliseconds = sessionActiveMilliseconds };
    }

    public TrackingUpdate Pause() => Transition(true, IsLocked, IsSuspended);

    public TrackingUpdate Resume() => Transition(false, IsLocked, IsSuspended);

    public TrackingUpdate SetLocked(bool locked) => Transition(IsPaused, locked, IsSuspended);

    public TrackingUpdate SetSuspended(bool suspended) => Transition(IsPaused, IsLocked, suspended);

    private TrackingUpdate Transition(bool paused, bool locked, bool suspended)
    {
        if (IsPaused == paused && IsLocked == locked && IsSuspended == suspended) return Empty();
        TrackingInstant now = ReadClock();
        TrackingUpdate result = Empty();
        if (IsRunning)
            result = Settle(now, null);
        else if (blockedAt is { } start)
        {
            long elapsed = now.MonotonicMilliseconds - start.MonotonicMilliseconds;
            // 会话不可用优先标记为锁屏/休眠；手动暂停意图独立保存，解锁不取消暂停。
            GapReason reason = SessionState switch
            {
                SessionAvailability.Locked => GapReason.Locked,
                SessionAvailability.Suspended => GapReason.Suspended,
                _ => GapReason.Paused
            };
            var gaps = elapsed > 0
                ? new[] { new TrackingGap(start.UtcNow, elapsed, reason, clockEpoch) }
                : Array.Empty<TrackingGap>();
            result = new(Array.Empty<UsageSlice>(), gaps, null, 0, ClockChanged(start, now));
        }
        if (result.ClockAdjusted) clockEpoch++;
        IsPaused = paused;
        IsLocked = locked;
        IsSuspended = suspended;
        blockedAt = IsRunning ? null : now;
        previousSample = null;
        previousInstant = null;
        sessionActiveMilliseconds = 0;
        return result with { CurrentApplicationIdentity = null, CurrentSessionActiveMilliseconds = 0 };
    }

    private TrackingInstant ReadClock()
    {
        TrackingInstant now = clock.GetCurrent();
        TrackingInstant? prior = lastClockReading;
        // 墙上时钟可回拨，单调时钟不应回退；拒绝无效输入，不污染已有状态。
        if (prior is { } last && now.MonotonicMilliseconds < last.MonotonicMilliseconds)
            throw new InvalidOperationException("The monotonic clock moved backwards.");
        // 领域区间使用整数毫秒，避免午夜切分因亚毫秒舍入损失时长。
        now = now with { UtcNow = DateTimeOffset.FromUnixTimeMilliseconds(now.UtcNow.ToUnixTimeMilliseconds()) };
        if (prior is { } mapping)
        {
            var projectedUtc = mapping.UtcNow.AddMilliseconds(now.MonotonicMilliseconds - mapping.MonotonicMilliseconds);
            // 墙钟与开机计数不是原子读取，小幅抖动不能让相邻段重叠。
            // 同一映射严格按单调时钟投影；超过既定两秒阈值时才开启新映射。
            if (Math.Abs((now.UtcNow - projectedUtc).TotalMilliseconds) <= 2000)
                now = now with { UtcNow = projectedUtc };
        }
        lastClockReading = now;
        return now;
    }

    private TrackingUpdate Settle(TrackingInstant now, TimeSpan? latestInputAge)
    {
        if (previousSample is not { } sample || previousInstant is not { } start)
            return Empty();

        long elapsed = now.MonotonicMilliseconds - start.MonotonicMilliseconds;
        bool clockAdjusted = ClockChanged(start, now);
        if (elapsed == 0) return Empty() with { ClockAdjusted = clockAdjusted };

        if (elapsed > maximumSampleGapMilliseconds || sample.IdleDuration is null)
        {
            sessionActiveMilliseconds = 0;
            var reason = elapsed > maximumSampleGapMilliseconds ? GapReason.Unobserved : GapReason.InputUnavailable;
            return new(Array.Empty<UsageSlice>(), new[] { new TrackingGap(start.UtcNow, elapsed, reason, clockEpoch) },
                sample.Identity, 0, clockAdjusted);
        }

        long previousInputAge = (long)sample.IdleDuration.Value.TotalMilliseconds;
        var slices = new List<UsageSlice>();
        // 当前帧可推断“最近一次输入”发生在本间隔的哪个位置，允许把恢复输入前的空闲切开。
        // 不声称知道两个采样之间所有输入事件；这一归因误差至多受采样间隔约束。
        long? inputAt = latestInputAge is { } age ? elapsed - (long)age.TotalMilliseconds : null;
        long oldInputEnd = inputAt is > 0 && inputAt <= elapsed ? inputAt.Value : elapsed;
        long activeEnd = Math.Clamp((long)InputIdle.Threshold.TotalMilliseconds - previousInputAge, 0, oldInputEnd);
        AddSlice(0, activeEnd, UsageState.Active);
        AddSlice(activeEnd, oldInputEnd, UsageState.Idle);
        if (oldInputEnd < elapsed)
        {
            // 通常间隔最多五秒，但参数允许调整；仍按五分钟阈值切分，不能一概计活跃。
            long newActiveEnd = Math.Min(elapsed, oldInputEnd + (long)InputIdle.Threshold.TotalMilliseconds);
            AddSlice(oldInputEnd, newActiveEnd, UsageState.Active);
            AddSlice(newActiveEnd, elapsed, UsageState.Idle);
        }
        return new(slices.ToArray(), Array.Empty<TrackingGap>(), sample.Identity, sessionActiveMilliseconds, clockAdjusted);

        void AddSlice(long from, long to, UsageState state)
        {
            if (to <= from) return;
            long duration = to - from;
            slices.Add(new(sample.Identity, sample.DisplayName, sample.WindowTitle,
                start.UtcNow.AddMilliseconds(from), duration, state, clockEpoch));
            if (state == UsageState.Active) sessionActiveMilliseconds += duration;
        }
    }

    private TrackingUpdate Empty() => new(Array.Empty<UsageSlice>(), Array.Empty<TrackingGap>(),
        previousSample?.Identity, sessionActiveMilliseconds, false);

    private static bool ClockChanged(TrackingInstant start, TrackingInstant end) =>
        Math.Abs((end.UtcNow - start.UtcNow).TotalMilliseconds
            - (end.MonotonicMilliseconds - start.MonotonicMilliseconds)) > 2000;
}
