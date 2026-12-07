using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace TimeFlow.Infrastructure.Persistence;

public sealed record ReminderPreferences(bool Hourly = true, bool HalfHourly = true, bool Sound = true,
    bool AtScreenCorner = false, bool ShowTasks = true);

public sealed class ReminderPreferencesStore(string databasePath)
{
    private SqliteConnection CreateConnection() => new(new SqliteConnectionStringBuilder
    {
        DataSource = databasePath, Pooling = false, DefaultTimeout = 5
    }.ToString());

    public ReminderPreferences Read()
    {
        using var db = CreateConnection();
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT Value FROM AppSettings WHERE Key='TimeReminder'";
        if (command.ExecuteScalar() is not string value) return new();
        try { return JsonSerializer.Deserialize<ReminderPreferences>(value) ?? new(); }
        catch (JsonException) { return new(); }
    }

    public void Save(ReminderPreferences preferences)
    {
        using var db = CreateConnection();
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO AppSettings(Key,Value) VALUES('TimeReminder',$value)
            ON CONFLICT(Key) DO UPDATE SET Value=excluded.Value
            """;
        command.Parameters.AddWithValue("$value", JsonSerializer.Serialize(preferences));
        command.ExecuteNonQuery();
    }
}
