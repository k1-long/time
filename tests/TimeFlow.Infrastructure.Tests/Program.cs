using System.Text.Json;
using TimeFlow.Core;
using TimeFlow.Infrastructure.Persistence;
using TimeFlow.Infrastructure.Windows;

if (args.Length == 2 && args[0] == "--crash-child")
{
    await RuntimeChecks.CrashChild(args[1]);
    return;
}

int passed = 0;
void Check(bool condition, string description)
{
    if (!condition) throw new Exception("FAIL: " + description);
    Console.WriteLine("PASS: " + description);
    passed++;
}
Check(InputIdle.IsIdle(TimeSpan.FromSeconds(299)) == false, "299 seconds active");
Check(InputIdle.IsIdle(TimeSpan.FromSeconds(300)) == true, "300 seconds idle");
Check(InputIdle.IsIdle(TimeSpan.FromSeconds(301)) == true, "301 seconds idle");
Check(InputIdle.IsIdle(null) is null, "missing input stays unknown");
Check(InputIdle.FromTicks(25, uint.MaxValue - 24) == TimeSpan.FromMilliseconds(50), "32-bit counter rollover");
Check(InputIdle.FromTicks(100, 200) is null, "future counter stays unknown");
string directory = Path.Combine(Path.GetTempPath(), "TimeFlow-M1-" + Guid.NewGuid().ToString("N"));
try
{
    var result = SqliteProbe.Run(directory);
    Check(result.WalEnabled, "real SQLite WAL enabled");
    Check(result.BackupValid, "online backup integrity_check");
    Check(result.BackupRows == 1, "backup snapshot excludes later write");
    var sample = new WindowsForegroundSampler().Capture();
    Check(sample.Identity.Length > 0, "Win32 sampler returns identity or explicit unknown");
    // 不将真实软件名、路径和标题写入测试日志。
    Console.WriteLine(JsonSerializer.Serialize(new { sample.ObservedAt, HasForeground = sample.ProcessId is not null,
        HasInput = sample.IdleDuration is not null, HasWarning = sample.Warning is not null }));
    PersistenceChecks.Run(directory, Check);
    PanelReaderChecks.Run(directory, Check);
    TodoChecks.Run(directory, Check);
    BackupRestoreChecks.Run(directory, Check);
    await MusicChecks.Run(directory, Check);
    await RuntimeChecks.Run(directory, Check);
    Console.WriteLine($"Passed {passed} checks.");
}
finally
{
    // 目录来自本进程固定前缀 + Guid，只清理自己的合成测试数据。
    string expectedRoot = Path.GetFullPath(Path.GetTempPath());
    if (Path.GetFullPath(directory).StartsWith(expectedRoot, StringComparison.OrdinalIgnoreCase)
        && Path.GetFileName(directory).StartsWith("TimeFlow-M1-", StringComparison.Ordinal))
        Directory.Delete(directory, recursive: true);
}


