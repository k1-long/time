namespace TimeFlow.Core;

// M1 只提供瞬时观测，不保存行为历史，也不实现累计计时。
public sealed record ForegroundSample(
    DateTimeOffset ObservedAt, string Identity, string DisplayName,
    string WindowTitle, int? ProcessId, TimeSpan? IdleDuration, string? Warning);

public interface IForegroundSampler
{
    ForegroundSample Capture();
}

public static class InputIdle
{
    public static readonly TimeSpan Threshold = TimeSpan.FromMinutes(5);

    // LASTINPUTINFO 是 32 位开机毫秒计数；无符号减法允许一次正常回绕。
    // 异常/未来计数不能误判成几十天无输入，交给调用者显示未知。
    public static TimeSpan? FromTicks(uint now, uint last)
    {
        uint elapsed = unchecked(now - last);
        return elapsed > int.MaxValue ? null : TimeSpan.FromMilliseconds(elapsed);
    }

    public static bool? IsIdle(TimeSpan? duration) =>
        duration is null ? null : duration >= Threshold;
}

