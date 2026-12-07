using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace TimeFlow.Infrastructure.Persistence;

public enum ApplicationCategory { Work, Study, Social, Entertainment, Other }

public sealed class ApplicationRow
{
    public string Identity { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public ApplicationCategory Category { get; set; } = ApplicationCategory.Other;
}

public sealed class UsageRow
{
    public long Id { get; set; }
    public Guid RunId { get; set; }
    public long ClockEpoch { get; set; }
    public string ApplicationIdentity { get; set; } = "";
    public string? WindowTitle { get; set; }
    public long StartUtcMs { get; set; }
    public long DurationMs { get; set; }
    public int State { get; set; }
}

public sealed class GapRow
{
    public long Id { get; set; }
    public Guid RunId { get; set; }
    public long ClockEpoch { get; set; }
    public long StartUtcMs { get; set; }
    public long DurationMs { get; set; }
    public int Reason { get; set; }
}

public sealed class RunCheckpoint
{
    public Guid RunId { get; set; }
    public long LastSequence { get; set; }
    public string Digest { get; set; } = "";
    public long? LastEpoch { get; set; }
    public long? LastEndUtcMs { get; set; }
}

public sealed class SettingRow
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

internal static class SettingsSchema
{
    internal static void Configure(ModelBuilder model)
    {
        var setting = model.Entity<SettingRow>();
        setting.ToTable("AppSettings"); setting.HasKey(x => x.Key);
        setting.Property(x => x.Key).HasColumnType("TEXT");
        setting.Property(x => x.Value).HasColumnType("TEXT").IsRequired();
    }
}

public sealed class TimeFlowDbContext(string databasePath) : DbContext
{
    public DbSet<ApplicationRow> Applications => Set<ApplicationRow>();
    public DbSet<UsageRow> UsageSegments => Set<UsageRow>();
    public DbSet<GapRow> MonitoringGaps => Set<GapRow>();
    public DbSet<RunCheckpoint> RunCheckpoints => Set<RunCheckpoint>();
    public DbSet<SettingRow> AppSettings => Set<SettingRow>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseSqlite(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath, Pooling = false, ForeignKeys = true, DefaultTimeout = 5
        }.ToString());

    protected override void OnModelCreating(ModelBuilder model)
    {
        InitialTrackingSchema.Configure(model);
        SettingsSchema.Configure(model);
    }
}

// V1 模型由首个迁移与快照引用；后续模型变更应修改 DbContext 并生成新迁移，不能修改此冻结定义。
internal static class InitialTrackingSchema
{
    internal static void Configure(ModelBuilder model)
    {
        model.HasAnnotation("ProductVersion", "10.0.15");
        var app = model.Entity<ApplicationRow>();
        app.ToTable("Applications"); app.HasKey(x => x.Identity);
        app.Property(x => x.Identity).HasColumnType("TEXT");
        app.Property(x => x.DisplayName).HasColumnType("TEXT").IsRequired();
        app.Property(x => x.Category).HasConversion<int>().HasColumnType("INTEGER");

        var usage = model.Entity<UsageRow>();
        usage.ToTable("UsageSegments"); usage.HasKey(x => x.Id);
        usage.Property(x => x.Id).ValueGeneratedOnAdd().HasColumnType("INTEGER").HasAnnotation("Sqlite:Autoincrement", true);
        usage.Property(x => x.RunId).HasColumnType("TEXT");
        usage.Property(x => x.ClockEpoch).HasColumnType("INTEGER");
        usage.Property(x => x.ApplicationIdentity).HasColumnType("TEXT").IsRequired();
        usage.Property(x => x.WindowTitle).HasColumnType("TEXT");
        usage.Property(x => x.StartUtcMs).HasColumnType("INTEGER");
        usage.Property(x => x.DurationMs).HasColumnType("INTEGER");
        usage.Property(x => x.State).HasColumnType("INTEGER");
        usage.HasOne<ApplicationRow>().WithMany().HasForeignKey(x => x.ApplicationIdentity).OnDelete(DeleteBehavior.Restrict);
        usage.HasIndex(x => x.ApplicationIdentity);
        usage.HasIndex(x => new { x.RunId, x.Id });
        usage.HasIndex(x => x.StartUtcMs);

        var gap = model.Entity<GapRow>();
        gap.ToTable("MonitoringGaps"); gap.HasKey(x => x.Id);
        gap.Property(x => x.Id).ValueGeneratedOnAdd().HasColumnType("INTEGER").HasAnnotation("Sqlite:Autoincrement", true);
        gap.Property(x => x.RunId).HasColumnType("TEXT");
        gap.Property(x => x.ClockEpoch).HasColumnType("INTEGER");
        gap.Property(x => x.StartUtcMs).HasColumnType("INTEGER");
        gap.Property(x => x.DurationMs).HasColumnType("INTEGER");
        gap.Property(x => x.Reason).HasColumnType("INTEGER");

        var run = model.Entity<RunCheckpoint>();
        run.ToTable("RunCheckpoints"); run.HasKey(x => x.RunId);
        run.Property(x => x.RunId).HasColumnType("TEXT");
        run.Property(x => x.LastSequence).HasColumnType("INTEGER");
        run.Property(x => x.Digest).HasColumnType("TEXT").IsRequired();
        run.Property(x => x.LastEpoch).HasColumnType("INTEGER");
        run.Property(x => x.LastEndUtcMs).HasColumnType("INTEGER");
    }
}
