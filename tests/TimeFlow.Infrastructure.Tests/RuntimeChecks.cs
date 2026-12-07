using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TimeFlow.Core;
using TimeFlow.Core.Tracking;
using TimeFlow.Infrastructure.Persistence;

internal static class RuntimeChecks
{
    internal sealed class Clock : ITrackingClock
    {
        public long Elapsed;
        public TrackingInstant GetCurrent() => new(new DateTimeOffset(2026, 11, 19, 10, 0, 0, TimeSpan.Zero).AddMilliseconds(Elapsed), Elapsed);
    }
    private sealed class Sampler : IForegroundSampler
    {
        public ForegroundSample Capture() => new(DateTimeOffset.UnixEpoch, "runtime-synthetic", "Synthetic", "synthetic-title", null, TimeSpan.Zero, null);
    }

    internal static async Task CrashChild(string path)
    {
        var clock = new Clock();
        var session = new TrackingSession(clock, new Sampler(), new TrackingStore(path), false);
        await session.Ready; await session.SampleNowAsync();
        clock.Elapsed = 1000; await session.SampleNowAsync(); await session.FlushAsync();
        clock.Elapsed = 2000; await session.SampleNowAsync();
        // 仅终止本检查程序专用子进程，刻意跳过 Stop；从不按名称终止用户进程。
        Process.GetCurrentProcess().Kill();
    }

    internal static async Task Run(string directory, Action<bool, string> check)
    {
        string path = Path.Combine(directory, "runtime.db");
        // 从正式 V1 数据库升级，确保设置迁移不会删除之前的事实数据。
        using (var old = new TimeFlowDbContext(path))
        {
            old.GetService<IMigrator>().Migrate("20261119000100_InitialTracking");
            old.Database.ExecuteSqlRaw("INSERT INTO Applications(Identity,DisplayName,Category) VALUES ('old-app','Synthetic',4);");
        }
        var store = new TrackingStore(path);
        store.Initialize();
        check(store.ReadAll().Applications.Single().Identity == "old-app", "settings migration preserves V1 data");
        store.WriteSaveTitles(false);
        check(!new TrackingStore(path).ReadSaveTitles(), "title setting survives reopening real SQLite");
        var clock = new Clock();
        var session = new TrackingSession(clock, new Sampler(), store, false);
        await session.Ready; await session.SampleNowAsync();
        clock.Elapsed = 4999; await session.SampleNowAsync();
        check(store.ReadTotals().ActiveMilliseconds == 0, "real runtime buffers less than five seconds");
        clock.Elapsed = 5000; await session.SampleNowAsync();
        check(store.ReadTotals().ActiveMilliseconds == 5000, "real runtime commits at five seconds");
        clock.Elapsed = 5500; await session.SampleNowAsync();
        await session.StopAsync();
        check(store.ReadTotals().ActiveMilliseconds == 5500 && store.ReadAll().Segments.Count == 1, "normal stop flushes final partial interval and merges records");
        check(store.ReadAll().Segments.All(x => x.WindowTitle is null), "runtime honors persisted title privacy policy");

        string crashPath = Path.Combine(directory, "crash.db");
        var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        info.ArgumentList.Add("--crash-child"); info.ArgumentList.Add(crashPath);
        using var child = Process.Start(info)!;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await child.WaitForExitAsync(deadline.Token);
        check(child.ExitCode != 0, "dedicated crash child terminated without graceful shutdown");
        var afterCrash = new TrackingStore(crashPath);
        afterCrash.Initialize();
        check(afterCrash.ReadTotals().ActiveMilliseconds == 1000, "crash retains committed checkpoint and excludes uncommitted interval");
        clock = new Clock { Elapsed = 86400000 };
        var restarted = new TrackingSession(clock, new Sampler(), afterCrash, false);
        await restarted.Ready; await restarted.SampleNowAsync();
        clock.Elapsed += 1000; await restarted.SampleNowAsync(); await restarted.StopAsync();
        check(afterCrash.ReadTotals().ActiveMilliseconds == 2000 && afterCrash.ReadAll().Segments.Count == 2,
            "restart uses new run and never fills downtime");
    }
}
