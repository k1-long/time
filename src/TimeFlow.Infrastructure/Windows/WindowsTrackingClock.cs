using TimeFlow.Core.Tracking;

namespace TimeFlow.Infrastructure.Windows;

public sealed class WindowsTrackingClock : ITrackingClock
{
    // Windows 开机毫秒计数包含休眠经过时间，不受用户调整墙上时钟影响。
    public TrackingInstant GetCurrent() => new(DateTimeOffset.UtcNow, Environment.TickCount64);
}
