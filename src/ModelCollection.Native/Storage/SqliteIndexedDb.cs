using System.Text.Json;
using Microsoft.Data.Sqlite;
using ModelCollection.Services;

namespace ModelCollection.Native.Storage;

/// <summary>
/// The phone app's database: a SQLite file in the app's private storage. It stores the same camelCase
/// JSON records as the web app's IndexedDB, so <see cref="LocalStore"/> works unchanged on top of it.
/// </summary>
public sealed class SqliteIndexedDb : IIndexedDb, IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // The property each store is keyed on (IndexedDB's keyPath).
    internal static readonly IReadOnlyDictionary<string, string> KeyPaths = new Dictionary<string, string>
    {
        [Stores.Cars] = "id",
        [Stores.Photos] = "id",
        [Stores.Thumbnails] = "id",
        [Stores.Outbox] = "carId",
        [Stores.Meta] = "key",
        [Stores.PhotoOutbox] = "photoId",
    };

    private readonly SqliteConnection _connection;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly Dictionary<string, long> _versions = KeyPaths.Keys.ToDictionary(store => store, _ => 0L);

    public SqliteIndexedDb(string path)
    {
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        _connection.Open();
        Execute("PRAGMA journal_mode = WAL;");
        foreach (var store in KeyPaths.Keys)
        {
            Execute($"""
                CREATE TABLE IF NOT EXISTS "{store}" (key TEXT PRIMARY KEY NOT NULL, car_id TEXT NULL, json TEXT NOT NULL);
                CREATE INDEX IF NOT EXISTS "ix_{store}_car_id" ON "{store}" (car_id);
                """);
        }
    }

    public Task<T?> GetAsync<T>(string store, string key) => Locked(() =>
    {
        using var cmd = Command($"SELECT json FROM \"{Table(store)}\" WHERE key = $key", ("$key", key));
        return cmd.ExecuteScalar() is string json ? JsonSerializer.Deserialize<T>(json, Json) : default;
    });

    public Task<IReadOnlyList<T>> GetAllAsync<T>(string store) => Locked(() =>
        ReadAll<T>(Command($"SELECT json FROM \"{Table(store)}\" ORDER BY rowid")));

    public Task<IReadOnlyList<T>> GetAllByIndexAsync<T>(string store, string index, string value) => Locked(() =>
    {
        if (index != Stores.CarIdIndex)
        {
            throw new ArgumentException($"Unknown index {index}", nameof(index));
        }

        return ReadAll<T>(Command($"SELECT json FROM \"{Table(store)}\" WHERE car_id = $value ORDER BY rowid", ("$value", value)));
    });

    public Task PutAsync<T>(string store, T value) => Locked(() =>
    {
        var json = JsonSerializer.Serialize(value, Json);
        using var doc = JsonDocument.Parse(json);
        var key = doc.RootElement.GetProperty(KeyPaths[store]).GetString()
            ?? throw new InvalidOperationException($"Missing key for {store}");
        var carId = doc.RootElement.TryGetProperty("carId", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
        using var cmd = Command(
            $"INSERT INTO \"{Table(store)}\" (key, car_id, json) VALUES ($key, $carId, $json) " +
            "ON CONFLICT(key) DO UPDATE SET car_id = excluded.car_id, json = excluded.json",
            ("$key", key), ("$carId", carId), ("$json", json));
        cmd.ExecuteNonQuery();
        _versions[store]++;
        return true;
    });

    public Task DeleteAsync(string store, string key) => Locked(() =>
    {
        using var cmd = Command($"DELETE FROM \"{Table(store)}\" WHERE key = $key", ("$key", key));
        cmd.ExecuteNonQuery();
        _versions[store]++;
        return true;
    });

    public Task<int> CountAsync(string store) => Locked(() =>
    {
        using var cmd = Command($"SELECT COUNT(*) FROM \"{Table(store)}\"");
        return Convert.ToInt32(cmd.ExecuteScalar());
    });

    public Task<long> GetVersionAsync(string store) => Locked(() => _versions[Table(store)]);

    private static string Table(string store) =>
        KeyPaths.ContainsKey(store) ? store : throw new ArgumentException($"Unknown store {store}", nameof(store));

    private static IReadOnlyList<T> ReadAll<T>(SqliteCommand cmd)
    {
        using (cmd)
        using (var reader = cmd.ExecuteReader())
        {
            var list = new List<T>();
            while (reader.Read())
            {
                list.Add(JsonSerializer.Deserialize<T>(reader.GetString(0), Json)!);
            }

            return list;
        }
    }

    private SqliteCommand Command(string sql, params (string Name, object? Value)[] parameters)
    {
        var cmd = _connection.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return cmd;
    }

    private void Execute(string sql)
    {
        using var cmd = Command(sql);
        cmd.ExecuteNonQuery();
    }

    // One connection, one operation at a time. Queries are small and fast, so a lock is simplest.
    private async Task<T> Locked<T>(Func<T> action)
    {
        await _lock.WaitAsync();
        try
        {
            return action();
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Dispose()
    {
        _connection.Dispose();
        _lock.Dispose();
    }
}
