namespace TimeFlow.Core;

// 只处理刚跨过的本地时间节点，避免启动、休眠或手动调时间后集中补发。
public sealed class TimeReminderSchedule
{
    private DateTimeOffset? previous;
    private readonly HashSet<DateTime> delivered = new();

    public DateTime? Observe(DateTimeOffset now, bool available, bool hourly, bool halfHourly)
    {
        var last = previous;
        previous = available ? now : null;
        if (!available || last is null || now.Offset != last.Value.Offset ||
            now <= last.Value || now - last.Value > TimeSpan.FromSeconds(5))
            return null;

        var local = now.DateTime;
        var slot = local.Date.AddHours(local.Hour).AddMinutes(local.Minute < 30 ? 0 : 30);
        if (slot <= last.Value.DateTime || !(slot.Minute == 0 ? hourly : halfHourly))
            return null;
        return delivered.Add(slot) ? slot : null;
    }
}
