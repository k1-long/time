namespace TimeFlow.Core.Tracking;

public readonly record struct TrackingInstant(DateTimeOffset UtcNow, long MonotonicMilliseconds);

public interface ITrackingClock
{
    TrackingInstant GetCurrent();
}

public enum UsageState { Active, Idle }
public enum GapReason { Paused, Unobserved, InputUnavailable, Locked, Suspended }
public enum SessionAvailability { Available, Locked, Suspended }

// 每次返回新增区间；不保留所有历史，不会随着运行时间增长而积累内存。
// 同一采样间隔内软件归属采用上一帧，真实切换检测精度仍受采样周期限制。
public sealed record UsageSlice(
    string ApplicationIdentity, string ApplicationName, string WindowTitle,
    DateTimeOffset StartUtc, long DurationMilliseconds, UsageState State, long ClockEpoch = 0)
{
    public DateTimeOffset EndUtc => StartUtc.AddMilliseconds(DurationMilliseconds);
}

public sealed record TrackingGap(
    DateTimeOffset StartUtc, long DurationMilliseconds, GapReason Reason, long ClockEpoch = 0);

public sealed record TrackingUpdate(
    IReadOnlyList<UsageSlice> Slices, IReadOnlyList<TrackingGap> Gaps,
    string? CurrentApplicationIdentity, long CurrentSessionActiveMilliseconds,
    bool ClockAdjusted)
{
    public long ActiveMilliseconds => Slices.Where(x => x.State == UsageState.Active).Sum(x => x.DurationMilliseconds);
    public long IdleMilliseconds => Slices.Where(x => x.State == UsageState.Idle).Sum(x => x.DurationMilliseconds);
    public long ForegroundMilliseconds => ActiveMilliseconds + IdleMilliseconds;
}
