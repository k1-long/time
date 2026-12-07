using Microsoft.Data.Sqlite;

namespace TimeFlow.Infrastructure.Persistence;

public readonly record struct MusicInterval(long Start, long Duration);

public sealed class MusicPlaybackStore(string databasePath)
{
    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath, Pooling = false, DefaultTimeout = 5
        }.ToString());
        connection.Open();
        return connection;
    }

    // 每个连续播放区间使用唯一ID，保存重试覆盖累计值，不重复追加时长。
    public void Save(string id, long start, long duration)
    {
        if (duration < 0) throw new ArgumentOutOfRangeException(nameof(duration));
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO MusicPlayback(Id,StartUtcMs,DurationMs) VALUES($id,$start,$duration)
            ON CONFLICT(Id) DO UPDATE SET DurationMs=max(DurationMs,excluded.DurationMs)
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$start", start);
        command.Parameters.AddWithValue("$duration", duration);
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<MusicInterval> Read(long start, long end)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT StartUtcMs,DurationMs FROM MusicPlayback
            WHERE StartUtcMs < $end AND StartUtcMs+DurationMs > $start
            """;
        command.Parameters.AddWithValue("$start", start);
        command.Parameters.AddWithValue("$end", end);
        using var reader = command.ExecuteReader();
        var result = new List<MusicInterval>();
        while (reader.Read())
        {
            long from = Math.Max(start, reader.GetInt64(0));
            long to = Math.Min(end, reader.GetInt64(0) + reader.GetInt64(1));
            result.Add(new(from, to - from));
        }
        return result;
    }

    public static long UnionDuration(IEnumerable<MusicInterval> intervals)
    {
        long total = 0, end = long.MinValue;
        foreach (var interval in intervals.OrderBy(x => x.Start))
        {
            long nextEnd = checked(interval.Start + interval.Duration);
            total += Math.Max(0, nextEnd - Math.Max(end, interval.Start));
            end = Math.Max(end, nextEnd);
        }
        return total;
    }
}
