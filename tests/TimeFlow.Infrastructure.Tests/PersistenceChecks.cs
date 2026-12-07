using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TimeFlow.Core.Tracking;
using TimeFlow.Infrastructure.Persistence;

internal static class PersistenceChecks
{
    internal static void Run(string parentDirectory, Action<bool, string> check)
    {
        string path = Path.Combine(parentDirectory, "tracking.db");
        var store = new TrackingStore(path);
        store.Initialize();
        store.Initialize();
        using (var db = new TimeFlowDbContext(path))
        {
            check(db.Database.GetAppliedMigrations().SequenceEqual(new[] { "20261119000100_InitialTracking", "20261119000200_AddSettings", "20261121000100_AddTodos", "20261123000100_AddMusicPlayback" }), "formal EF migrations are applied once");
            check(!db.Database.HasPendingModelChanges(), "migration snapshot matches runtime model");
        }
        var start = new DateTimeOffset(2026, 11, 19, 8, 0, 0, TimeSpan.Zero);
        Guid run = Guid.NewGuid();
        UsageSlice Slice(long offset, long duration = 1000, UsageState state = UsageState.Active, long epoch = 0, string app = "synthetic") =>
            new(app, app, "private-title", start.AddMilliseconds(offset), duration, state, epoch);
        TrackingUpdate Update(params UsageSlice[] slices) => new(slices, Array.Empty<TrackingGap>(), null, 0, false);
        check(store.Append(run, 1, Update(Slice(0))), "initial checkpoint commits");
        check(!store.Append(run, 1, Update(Slice(0))), "identical retry does not count twice");
        store.Append(run, 2, Update(Slice(1000), Slice(2000)));
        var saved = store.ReadAll();
        check(saved.Segments.Count == 1 && saved.Segments[0].DurationMs == 3000, "adjacent samples merge across checkpoints");
        check(saved.Applications.Single().Category == ApplicationCategory.Other, "new applications default to Other");
        check(saved.Checkpoints.Single().LastSequence == 2, "committed sequence is durable");

        bool rejected = false;
        try { store.Append(run, 2, Update(Slice(3000))); } catch (InvalidOperationException) { rejected = true; }
        check(rejected, "conflicting retry is rejected");
        rejected = false;
        try { store.Append(run, 4, Update(Slice(3000))); } catch (InvalidOperationException) { rejected = true; }
        check(rejected, "skipped checkpoint is rejected");

        var reopened = new TrackingStore(path);
        reopened.Initialize();
        check(reopened.ReadAll().Segments.Single().DurationMs == 3000, "reopening does not invent downtime usage");
        check(!reopened.Append(run, 2, Update(Slice(1000), Slice(2000))), "reopening retains durable retry deduplication");
        reopened.Append(run, 3, Update(Slice(3000, state: UsageState.Idle)));
        check(reopened.ReadAll().Segments.Count == 2, "idle boundary remains separate");
        var gap = new TrackingGap(start.AddMilliseconds(4000), 1000, GapReason.Locked);
        reopened.Append(run, 4, new(Array.Empty<UsageSlice>(), new[] { gap }, null, 0, false));
        reopened.Append(run, 5, new(Array.Empty<UsageSlice>(), new[] { gap with { StartUtc = start.AddMilliseconds(5000) } }, null, 0, false));
        check(reopened.ReadAll().Gaps.Single().DurationMs == 2000, "adjacent same-reason gaps merge separately");
        reopened.Append(run, 6, Update(Slice(6000)), saveTitles: false);
        check(reopened.ReadAll().Segments.Last().WindowTitle is null, "disabled title saving writes NULL");
        check(reopened.ReadAll().Segments.First().WindowTitle == "private-title", "privacy switch does not silently erase history");
        reopened.Append(run, 7, Update(Slice(0, epoch: 1)), saveTitles: false);
        check(reopened.ReadAll().Segments.Last().ClockEpoch == 1, "clock rollback uses a distinct mapping");

        Guid restartedRun = Guid.NewGuid();
        reopened.Append(restartedRun, 1, Update(Slice(100000)));
        check(reopened.ReadAll().Segments.Last().RunId == restartedRun &&
            reopened.ReadAll().Segments.Last().DurationMs == 1000, "new process run cannot merge with old run");

        long before = reopened.ReadAll().Segments.Sum(x => x.DurationMs);
        rejected = false;
        try { reopened.Append(run, 8, Update(Slice(500, epoch: 1))); } catch (ArgumentException) { rejected = true; }
        check(rejected && reopened.ReadAll().Segments.Sum(x => x.DurationMs) == before, "overlap rejection preserves stored totals");

        // 后半段无效，验证同批前半段和新增软件也没有部分提交。
        rejected = false;
        try { reopened.Append(run, 8, Update(Slice(1000, epoch: 1, app: "rollback-app"),
            Slice(1500, epoch: 1, app: "rollback-app"))); } catch (ArgumentException) { rejected = true; }
        saved = reopened.ReadAll();
        check(rejected && saved.Applications.All(x => x.Identity != "rollback-app") &&
            saved.Checkpoints.Single(x => x.RunId == run).LastSequence == 7, "invalid batch rolls back application and checkpoint");

        // 让数据库在 SaveChanges 阶段拒绝检查点，测试真实事务错误而非仅前置验证。
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TRIGGER reject_checkpoint BEFORE UPDATE ON RunCheckpoints BEGIN SELECT RAISE(ABORT, 'synthetic failure'); END;";
            command.ExecuteNonQuery();
        }
        rejected = false;
        try { reopened.Append(run, 8, Update(Slice(1000, epoch: 1, app: "db-failure-app"))); }
        catch (DbUpdateException) { rejected = true; }
        saved = reopened.ReadAll();
        check(rejected && saved.Segments.Sum(x => x.DurationMs) == before &&
            saved.Applications.All(x => x.Identity != "db-failure-app") &&
            saved.Checkpoints.Single(x => x.RunId == run).LastSequence == 7, "database failure rolls back complete transaction");

        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO __EFMigrationsHistory(MigrationId,ProductVersion) VALUES ('20990101000100_Future','99.0.0');";
            command.ExecuteNonQuery();
        }
        rejected = false;
        try { reopened.Initialize(); } catch (InvalidOperationException) { rejected = true; }
        check(rejected, "newer database migration is rejected without rewriting history");
    }
}
