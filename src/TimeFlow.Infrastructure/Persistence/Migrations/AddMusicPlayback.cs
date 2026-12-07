using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TimeFlow.Infrastructure.Persistence.Migrations;

[DbContext(typeof(TimeFlowDbContext))]
[Migration("20261123000100_AddMusicPlayback")]
public sealed class AddMusicPlayback : Migration
{
    protected override void Up(MigrationBuilder builder) => builder.Sql("""
        CREATE TABLE MusicPlayback (
            Id TEXT PRIMARY KEY NOT NULL,
            StartUtcMs INTEGER NOT NULL,
            DurationMs INTEGER NOT NULL CHECK(DurationMs >= 0));
        CREATE INDEX IX_MusicPlayback_Start ON MusicPlayback(StartUtcMs);
        """);
    protected override void Down(MigrationBuilder builder) => builder.DropTable("MusicPlayback");
    protected override void BuildTargetModel(ModelBuilder model)
    {
        InitialTrackingSchema.Configure(model);
        SettingsSchema.Configure(model);
    }
}
