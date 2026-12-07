using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace TimeFlow.Infrastructure.Persistence.Migrations;
[DbContext(typeof(TimeFlowDbContext))]
[Migration("20261121000100_AddTodos")]
public sealed class AddTodos : Migration
{
    // 独立待办表用参数化 SQLite 访问，不改变已发布的计时模型和历史迁移。
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(
        "CREATE TABLE Todos (Id TEXT NOT NULL PRIMARY KEY, Title TEXT NOT NULL CHECK(length(trim(Title)) BETWEEN 1 AND 200), Completed INTEGER NOT NULL DEFAULT 0, CreatedUtc INTEGER NOT NULL);");
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("Todos");
    protected override void BuildTargetModel(ModelBuilder modelBuilder)
    { InitialTrackingSchema.Configure(modelBuilder); SettingsSchema.Configure(modelBuilder); }
}
