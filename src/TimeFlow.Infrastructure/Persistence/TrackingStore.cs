using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using TimeFlow.Core.Tracking;

namespace TimeFlow.Infrastructure.Persistence;

/// <summary>
/// 同步存储边界，必须在后台调用。每次操作创建自己的 DbContext，不跨线程共享。
/// 一个实例串行写入；运行服务后续负责五秒调度及有界队列。
/// </summary>
public sealed class TrackingStore : ITrackingPersistence
{
    private readonly string databasePath;
    private readonly object gate = new();

    public TrackingStore(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        this.databasePath = Path.GetFullPath(databasePath);
    }

    public void Initialize()
    {
        lock (gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
            using var db = Open();
            if (db.Database.GetAppliedMigrations().Except(db.Database.GetMigrations()).Any())
                throw new InvalidOperationException("The database contains migrations unsupported by this application.");
            db.Database.Migrate();
            db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
        }
    }

    public void BackupTo(string destinationPath)
    {
        string destination = Path.GetFullPath(destinationPath);
        if (!string.Equals(Path.GetExtension(destination), ".db", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("备份文件需要使用 .db 扩展名。", nameof(destinationPath));

        lock (gate)
        {
            if (File.Exists(destination)) throw new IOException("备份目标已存在。");
            string temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".timeflow-backup-{Guid.NewGuid():N}.tmp");
            // 只清理本次确实创建的临时文件。和目标同目录，交付时不覆盖已有文件。
            using (File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            try
            {
                using (var source = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 5
                }.ToString()))
                using (var snapshot = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = temporary, Mode = SqliteOpenMode.ReadWrite, Pooling = false, DefaultTimeout = 5
                }.ToString()))
                {
                    source.Open();
                    snapshot.Open();
                    source.BackupDatabase(snapshot);
                    using var check = snapshot.CreateCommand();
                    check.CommandText = "PRAGMA journal_mode=DELETE;";
                    if (!string.Equals(check.ExecuteScalar() as string, "delete", StringComparison.OrdinalIgnoreCase))
                        throw new IOException("备份无法保存为单个 SQLite 文件。");

                    check.CommandText = "PRAGMA integrity_check;";
                    if (!string.Equals(check.ExecuteScalar() as string, "ok", StringComparison.Ordinal))
                        throw new IOException("备份完整性检查失败。");

                    check.CommandText = "PRAGMA foreign_key_check;";
                    if (check.ExecuteScalar() is not null)
                        throw new IOException("备份外键检查失败。");
                }

                File.Move(temporary, destination);
            }
            finally { File.Delete(temporary); }
        }
    }

    public bool ReadSaveTitles()
    {
        using var db = Open();
        return db.AppSettings.Find("SaveTitles")?.Value != "false";
    }

    public void WriteSaveTitles(bool value)
    {
        lock (gate)
        {
            using var db = Open();
            var row = db.AppSettings.Find("SaveTitles");
            if (row is null) db.AppSettings.Add(new SettingRow { Key = "SaveTitles", Value = value ? "true" : "false" });
            else row.Value = value ? "true" : "false";
            db.SaveChanges();
        }
    }

    public PersistedTotals ReadTotals()
    {
        using var db = Open();
        var totals = db.UsageSegments.GroupBy(x => x.State)
            .Select(x => new { State = x.Key, Total = x.Sum(v => v.DurationMs) }).ToArray();
        return new(totals.FirstOrDefault(x => x.State == (int)UsageState.Active)?.Total ?? 0,
            totals.FirstOrDefault(x => x.State == (int)UsageState.Idle)?.Total ?? 0);
    }

    // sequence 从 1 严格递增。最后一批允许原样重试；提交结果未知时可以安全重试。
    // 重启进程必须使用新 RunId，不延续停机前本次活跃或补计停机时间。
    public bool Append(Guid runId, long sequence, TrackingUpdate update, bool saveTitles = true)
    {
        ArgumentNullException.ThrowIfNull(update);
        if (runId == Guid.Empty) throw new ArgumentException("A nonempty run identity is required.", nameof(runId));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sequence);
        var slices = update.Slices.Select(x => x with { WindowTitle = saveTitles ? x.WindowTitle : "" }).ToArray();
        // 关闭标题保存时，重试摘要也不包含原始标题。
        string digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Slices = slices, update.Gaps, saveTitles
        })));
        lock (gate)
        {
            using var db = Open();
            using var transaction = db.Database.BeginTransaction();
            var checkpoint = db.RunCheckpoints.Find(runId);
            if (checkpoint is not null && sequence == checkpoint.LastSequence && digest == checkpoint.Digest)
                return false;
            if (sequence != (checkpoint?.LastSequence ?? 0) + 1)
                throw new InvalidOperationException("Out-of-order or conflicting checkpoint.");
            checkpoint ??= new RunCheckpoint { RunId = runId };
            if (db.Entry(checkpoint).State == EntityState.Detached) db.RunCheckpoints.Add(checkpoint);

            var intervals = slices.Select(x => new Interval(x.StartUtc, x.DurationMilliseconds, x.ClockEpoch, x, null))
                .Concat(update.Gaps.Select(x => new Interval(x.StartUtc, x.DurationMilliseconds, x.ClockEpoch, null, x)))
                .OrderBy(x => x.Epoch).ThenBy(x => x.Start).ToArray();
            var lastUsage = db.UsageSegments.Where(x => x.RunId == runId).OrderByDescending(x => x.Id).FirstOrDefault();
            var lastGap = db.MonitoringGaps.Where(x => x.RunId == runId).OrderByDescending(x => x.Id).FirstOrDefault();
            foreach (var interval in intervals)
            {
                if (interval.Duration <= 0 || interval.Epoch < 0)
                    throw new ArgumentException("Intervals must have positive duration and nonnegative mapping.");
                long start = interval.Start.ToUnixTimeMilliseconds();
                long end = checked(start + interval.Duration);
                _ = DateTimeOffset.FromUnixTimeMilliseconds(end);
                if (checkpoint.LastEpoch is { } epoch &&
                    (interval.Epoch < epoch || (interval.Epoch == epoch && start < checkpoint.LastEndUtcMs)))
                    throw new ArgumentException("Intervals overlap or move backwards within the same mapping.");

                if (interval.Slice is { } slice)
                {
                    if (string.IsNullOrWhiteSpace(slice.ApplicationIdentity) || !Enum.IsDefined(slice.State))
                        throw new ArgumentException("Invalid application or usage state.");
                    var app = db.Applications.Find(slice.ApplicationIdentity);
                    if (app is null)
                        db.Applications.Add(new ApplicationRow { Identity = slice.ApplicationIdentity, DisplayName = slice.ApplicationName });
                    else app.DisplayName = slice.ApplicationName;
                    string? title = saveTitles ? slice.WindowTitle : null;
                    if (lastUsage is not null && lastUsage.ClockEpoch == interval.Epoch &&
                        lastUsage.StartUtcMs + lastUsage.DurationMs == start &&
                        lastUsage.ApplicationIdentity == slice.ApplicationIdentity &&
                        lastUsage.State == (int)slice.State && lastUsage.WindowTitle == title)
                        lastUsage.DurationMs = checked(lastUsage.DurationMs + interval.Duration);
                    else
                    {
                        lastUsage = new UsageRow { RunId = runId, ClockEpoch = interval.Epoch,
                            ApplicationIdentity = slice.ApplicationIdentity, WindowTitle = title,
                            StartUtcMs = start, DurationMs = interval.Duration, State = (int)slice.State };
                        db.UsageSegments.Add(lastUsage);
                    }
                    lastGap = null;
                }
                else if (interval.Gap is { } gap)
                {
                    if (!Enum.IsDefined(gap.Reason)) throw new ArgumentException("Invalid gap reason.");
                    if (lastGap is not null && lastGap.ClockEpoch == interval.Epoch &&
                        lastGap.StartUtcMs + lastGap.DurationMs == start && lastGap.Reason == (int)gap.Reason)
                        lastGap.DurationMs = checked(lastGap.DurationMs + interval.Duration);
                    else
                    {
                        lastGap = new GapRow { RunId = runId, ClockEpoch = interval.Epoch,
                            StartUtcMs = start, DurationMs = interval.Duration, Reason = (int)gap.Reason };
                        db.MonitoringGaps.Add(lastGap);
                    }
                    lastUsage = null;
                }
                checkpoint.LastEpoch = interval.Epoch;
                checkpoint.LastEndUtcMs = end;
            }
            checkpoint.LastSequence = sequence;
            checkpoint.Digest = digest;
            // 事实区间、合并后的累计与序列号在同一个事务中提交，异常时全部回滚。
            db.SaveChanges();
            transaction.Commit();
            return true;
        }
    }

    // 当前供 M2 验证和少量历史读取；正式统计应另加按日期范围查询，不能全量加载永久历史。
    public StoredTracking ReadAll()
    {
        using var db = Open();
        return new(db.Applications.AsNoTracking().ToArray(),
            db.UsageSegments.AsNoTracking().OrderBy(x => x.Id).ToArray(),
            db.MonitoringGaps.AsNoTracking().OrderBy(x => x.Id).ToArray(),
            db.RunCheckpoints.AsNoTracking().ToArray());
    }

    private TimeFlowDbContext Open() => new(databasePath);
    private sealed record Interval(DateTimeOffset Start, long Duration, long Epoch, UsageSlice? Slice, TrackingGap? Gap);
}

public sealed record StoredTracking(
    IReadOnlyList<ApplicationRow> Applications, IReadOnlyList<UsageRow> Segments,
    IReadOnlyList<GapRow> Gaps, IReadOnlyList<RunCheckpoint> Checkpoints);
