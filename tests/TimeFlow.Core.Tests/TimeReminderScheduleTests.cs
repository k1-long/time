using TimeFlow.Core;
using Xunit;

public sealed class TimeReminderScheduleTests
{
    private readonly TimeReminderSchedule schedule = new();
    private static DateTimeOffset At(int hour, int minute, int second = 0) =>
        new(2026, 11, 23, hour, minute, second, TimeSpan.FromHours(8));

    [Fact]
    public void StartupDoesNotRingAndHalfHourAndHourRingOnce()
    {
        Assert.Null(schedule.Observe(At(14, 0), true, true, true));
        Assert.Null(schedule.Observe(At(14, 29, 59), true, true, true));
        Assert.Equal(At(14, 30).DateTime, schedule.Observe(At(14, 30, 1), true, true, true));
        Assert.Null(schedule.Observe(At(14, 30, 2), true, true, true));
        Assert.Null(schedule.Observe(At(14, 59, 59), true, true, true));
        Assert.Equal(At(15, 0).DateTime, schedule.Observe(At(15, 0), true, true, true));
    }

    [Fact]
    public void LockedAndMissedRemindersAreNotReplayed()
    {
        Assert.Null(schedule.Observe(At(14, 29, 59), true, true, true));
        Assert.Null(schedule.Observe(At(14, 30), false, true, true));
        Assert.Null(schedule.Observe(At(14, 30, 1), true, true, true));
        Assert.Null(schedule.Observe(At(15, 0, 2), true, true, true));
    }

    [Fact]
    public void ClockRollbackDoesNotRepeatAndTogglesAreIndependent()
    {
        schedule.Observe(At(14, 29, 59), true, true, true);
        Assert.NotNull(schedule.Observe(At(14, 30), true, true, true));
        Assert.Null(schedule.Observe(At(14, 29, 59), true, true, true));
        Assert.Null(schedule.Observe(At(14, 30), true, true, true));
        schedule.Observe(At(14, 59, 59), true, false, true);
        Assert.Null(schedule.Observe(At(15, 0), true, false, true));
    }
}
