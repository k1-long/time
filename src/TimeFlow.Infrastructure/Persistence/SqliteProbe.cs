using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace TimeFlow.Infrastructure.Persistence;

public sealed record SqliteProbeResult(bool WalEnabled, bool BackupValid, int BackupRows);

public static class SqliteProbe
{
    // 只接受新目录，防止技术验证覆盖用户数据库。数据为固定合成样本。
    public static SqliteProbeResult Run(string directory)
    {
        if (Directory.Exists(directory)) throw new IOException("验证目录必须不存在。");
        Directory.CreateDirectory(directory);
        string source = Path.Combine(directory, "probe.db");
        string backup = Path.Combine(directory, "backup.db");
        using var db = new ProbeContext(source);
        db.Database.EnsureCreated();
        db.Samples.Add(new ProbeRow { Name = "synthetic-sample" });
        db.SaveChanges();
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        connection.Open();
        using var journal = connection.CreateCommand();
        journal.CommandText = "PRAGMA journal_mode;";
        bool wal = string.Equals(journal.ExecuteScalar()?.ToString(), "wal", StringComparison.OrdinalIgnoreCase);
        using var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = backup, Pooling = false }.ToString());
        target.Open();
        // 源库保持打开且处于 WAL 模式，用一致性备份 API，不复制主文件。
        connection.BackupDatabase(target);
        db.Samples.Add(new ProbeRow { Name = "after-backup" });
        db.SaveChanges();
        using var integrity = target.CreateCommand();
        integrity.CommandText = "PRAGMA integrity_check;";
        bool valid = integrity.ExecuteScalar()?.ToString() == "ok";
        using var count = target.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM Samples;";
        return new(wal, valid, Convert.ToInt32(count.ExecuteScalar()));
    }

    private sealed class ProbeContext(string path) : DbContext
    {
        public DbSet<ProbeRow> Samples => Set<ProbeRow>();
        protected override void OnConfiguring(DbContextOptionsBuilder options) =>
            options.UseSqlite(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
    }
    private sealed class ProbeRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }
}

