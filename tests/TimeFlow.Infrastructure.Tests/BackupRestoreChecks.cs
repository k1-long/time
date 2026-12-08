using Microsoft.Data.Sqlite;
using TimeFlow.Core.Tracking;
using TimeFlow.Infrastructure.Persistence;

internal static class BackupRestoreChecks
{
    internal static void Run(string root, Action<bool, string> check)
    {
        string sourcePath = Path.Combine(root, "rehearsal-source.db");
        string backupPath = Path.Combine(root, "rehearsal-snapshot.db");
        string restoredPath = Path.Combine(root, "rehearsal-restored.db");

        var source = new TrackingStore(sourcePath);
        source.Initialize();

        // 保持源库连接打开，让备份覆盖已提交但仍位于 WAL 的数据。
        using var online = Open(sourcePath, SqliteOpenMode.ReadWrite);
        using (var schema = online.CreateCommand())
        {
            // Open 本身不会触发页读取，先访问 Schema 以打开 WAL 读句柄。
            schema.CommandText = "SELECT COUNT(*) FROM __EFMigrationsHistory;";
            schema.ExecuteScalar();
        }
        var start = new DateTimeOffset(2026, 11, 19, 8, 0, 0, TimeSpan.Zero);
        var run = Guid.NewGuid();
        var preferences = new ReminderPreferences(Sound: false, ShowTasks: false);
        var batch = new TrackingUpdate(
            new[] { new UsageSlice("backup-test", "Backup test", "synthetic title", start, 2000, UsageState.Active) },
            new[] { new TrackingGap(start.AddSeconds(2), 1000, GapReason.Locked) }, null, 0, false);

        source.WriteSaveTitles(false);
        source.Append(run, 1, batch, saveTitles: false);
        var todos = new TodoStore(sourcePath);
        todos.Save("saved", "备份前任务", true);
        new ReminderPreferencesStore(sourcePath).Save(preferences);
        new MusicPlaybackStore(sourcePath).Save("playback", start.ToUnixTimeMilliseconds(), 1500);

        var wal = new FileInfo(sourcePath + "-wal");
        check(wal.Exists && wal.Length > 32, "TimeFlow backup source has an active WAL");
        source.BackupTo(backupPath);

        // 备份后继续使用源库，恢复结果应停留在备份时点。
        todos.Rename("saved", "备份后改名");
        todos.Save("later", "备份后新增", false);
        bool overwriteRejected = false;
        try { source.BackupTo(backupPath); }
        catch (IOException) { overwriteRejected = true; }
        check(overwriteRejected, "manual backup refuses to overwrite the existing snapshot");
        check(!File.Exists(backupPath + "-wal") && !File.Exists(backupPath + "-shm") &&
            !Directory.EnumerateFiles(root, ".timeflow-backup-*").Any(), "manual backup publishes one self-contained file");

        string failedPath = Path.Combine(root, "rehearsal-failed.db");
        bool failureReported = false;
        try { new TrackingStore(Path.Combine(root, "missing-source.db")).BackupTo(failedPath); }
        catch (SqliteException) { failureReported = true; }
        check(failureReported && !File.Exists(failedPath) && !Directory.EnumerateFiles(root, ".timeflow-backup-*").Any(),
            "failed manual backup publishes no file and removes staging");
        using (var snapshot = Open(backupPath, SqliteOpenMode.ReadOnly))
        {
            check(IsValid(snapshot), "TimeFlow snapshot passes integrity and foreign key checks");
            using var destination = Open(restoredPath, SqliteOpenMode.ReadWriteCreate);
            snapshot.BackupDatabase(destination);
            check(IsValid(destination), "restored TimeFlow database passes integrity and foreign key checks");
        }

        var restored = new TrackingStore(restoredPath);
        restored.Initialize();
        var tracking = restored.ReadAll();
        check(tracking.Segments.Single().DurationMs == 2000 && tracking.Segments.Single().WindowTitle is null &&
            tracking.Gaps.Single().DurationMs == 1000 && tracking.Checkpoints.Single().RunId == run &&
            !restored.Append(run, 1, batch, saveTitles: false), "restore preserves usage, gaps and checkpoint deduplication");
        check(!restored.ReadSaveTitles() && new ReminderPreferencesStore(restoredPath).Read() == preferences,
            "restore preserves privacy and reminder settings");

        var restoredTodos = new TodoStore(restoredPath);
        check(restoredTodos.Read().Single() == new TodoItem("saved", "备份前任务", true),
            "restore preserves saved todos and excludes later source changes");
        long startMs = start.ToUnixTimeMilliseconds();
        check(new MusicPlaybackStore(restoredPath).Read(startMs, startMs + 2000).Single() == new MusicInterval(startMs, 1500),
            "restore preserves music playback intervals");
        restoredTodos.Rename("saved", "恢复后改名");
        check(restoredTodos.Read().Single().Title == "恢复后改名" &&
            todos.Read().Count == 2 && todos.Read().Single(x => x.Id == "saved").Title == "备份后改名",
            "restored copy accepts writes independently of the source");
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = mode, Pooling = false
        }.ToString());
        connection.Open();
        return connection;
    }

    private static bool IsValid(SqliteConnection db)
    {
        using var command = db.CreateCommand();
        command.CommandText = "PRAGMA integrity_check;";
        if (!string.Equals(command.ExecuteScalar() as string, "ok", StringComparison.Ordinal)) return false;
        command.CommandText = "PRAGMA foreign_key_check;";
        return command.ExecuteScalar() is null;
    }
}