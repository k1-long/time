using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TimeFlow.Infrastructure.Persistence.Migrations;

[DbContext(typeof(TimeFlowDbContext))]
[Migration("20261119000200_AddSettings")]
public sealed class AddSettings : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("CREATE TABLE AppSettings (Key TEXT NOT NULL PRIMARY KEY, Value TEXT NOT NULL);");
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("AppSettings");
    protected override void BuildTargetModel(ModelBuilder modelBuilder)
    {
        InitialTrackingSchema.Configure(modelBuilder);
        SettingsSchema.Configure(modelBuilder);
    }
}
