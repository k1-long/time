using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TimeFlow.Infrastructure.Persistence.Migrations;

[DbContext(typeof(TimeFlowDbContext))]
[Migration("20261119000100_InitialTracking")]
public sealed class InitialTracking : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE Applications (
            Identity TEXT NOT NULL PRIMARY KEY,
            DisplayName TEXT NOT NULL,
            Category INTEGER NOT NULL CHECK (Category BETWEEN 0 AND 4));
        CREATE TABLE UsageSegments (
            Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            RunId TEXT NOT NULL, ClockEpoch INTEGER NOT NULL CHECK (ClockEpoch >= 0),
            ApplicationIdentity TEXT NOT NULL,
            WindowTitle TEXT NULL,
            StartUtcMs INTEGER NOT NULL,
            DurationMs INTEGER NOT NULL CHECK (DurationMs > 0),
            State INTEGER NOT NULL CHECK (State IN (0,1)),
            FOREIGN KEY (ApplicationIdentity) REFERENCES Applications(Identity) ON DELETE RESTRICT);
        CREATE INDEX IX_UsageSegments_ApplicationIdentity ON UsageSegments(ApplicationIdentity);
        CREATE INDEX IX_UsageSegments_RunId_Id ON UsageSegments(RunId,Id);
        CREATE INDEX IX_UsageSegments_StartUtcMs ON UsageSegments(StartUtcMs);
        CREATE TABLE MonitoringGaps (
            Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            RunId TEXT NOT NULL, ClockEpoch INTEGER NOT NULL CHECK (ClockEpoch >= 0),
            StartUtcMs INTEGER NOT NULL,
            DurationMs INTEGER NOT NULL CHECK (DurationMs > 0),
            Reason INTEGER NOT NULL CHECK (Reason BETWEEN 0 AND 4));
        CREATE TABLE RunCheckpoints (
            RunId TEXT NOT NULL PRIMARY KEY,
            LastSequence INTEGER NOT NULL CHECK (LastSequence > 0),
            Digest TEXT NOT NULL,
            LastEpoch INTEGER NULL,
            LastEndUtcMs INTEGER NULL);
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TABLE UsageSegments;
        DROP TABLE MonitoringGaps;
        DROP TABLE RunCheckpoints;
        DROP TABLE Applications;
        """);

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => InitialTrackingSchema.Configure(modelBuilder);
}

[DbContext(typeof(TimeFlowDbContext))]
public sealed class TimeFlowModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder)
    {
        InitialTrackingSchema.Configure(modelBuilder);
        SettingsSchema.Configure(modelBuilder);
    }
}
