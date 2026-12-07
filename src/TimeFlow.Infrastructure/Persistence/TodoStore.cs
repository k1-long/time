using Microsoft.Data.Sqlite;
namespace TimeFlow.Infrastructure.Persistence;
public sealed record TodoItem(string Id, string Title, bool Completed);

// 调用方在后台执行；每次操作独立连接，不与计时 DbContext 共享线程或事务。
public sealed class TodoStore(string databasePath)
{
    private SqliteConnection Open()
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false, DefaultTimeout = 5 }.ToString());
        db.Open(); return db;
    }
    public IReadOnlyList<TodoItem> Read()
    {
        using var db = Open(); using var command = db.CreateCommand();
        command.CommandText = "SELECT Id,Title,Completed FROM Todos ORDER BY Completed,CreatedUtc,Id";
        using var reader = command.ExecuteReader(); var items = new List<TodoItem>();
        while (reader.Read()) items.Add(new(reader.GetString(0), reader.GetString(1), reader.GetBoolean(2)));
        return items;
    }
    public void Save(string id, string title, bool completed)
    {
        title = title.Trim();
        if (title.Length is < 1 or > 200) throw new ArgumentException("任务名称需要 1–200 个字符。");
        using var db = Open(); using var command = db.CreateCommand();
        command.CommandText = "INSERT INTO Todos(Id,Title,Completed,CreatedUtc) VALUES($id,$title,$done,$created) ON CONFLICT(Id) DO UPDATE SET Title=excluded.Title,Completed=excluded.Completed";
        command.Parameters.AddWithValue("$id", id); command.Parameters.AddWithValue("$title", title);
        command.Parameters.AddWithValue("$done", completed); command.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        command.ExecuteNonQuery();
    }
    public void Delete(string id)
    {
        using var db = Open(); using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM Todos WHERE Id=$id"; command.Parameters.AddWithValue("$id", id); command.ExecuteNonQuery();
    }
}
