namespace ModelCollection.Services;

/// <summary>Thin wrapper over the browser's IndexedDB. Values are stored as camelCase JSON.</summary>
public interface IIndexedDb
{
    Task<T?> GetAsync<T>(string store, string key);
    Task<IReadOnlyList<T>> GetAllAsync<T>(string store);
    Task<IReadOnlyList<T>> GetAllByIndexAsync<T>(string store, string index, string value);
    Task PutAsync<T>(string store, T value);
    Task DeleteAsync(string store, string key);
    Task<int> CountAsync(string store);

    /// <summary>
    /// A number that goes up whenever <paramref name="store"/> is written to (including, on the web, by another
    /// tab), so callers can tell whether something they read earlier is still current. Not kept between runs.
    /// </summary>
    Task<long> GetVersionAsync(string store);
}

public static class Stores
{
    public const string Cars = "cars";             // keyPath: id
    public const string Photos = "photos";         // keyPath: id, index: carId
    public const string Thumbnails = "thumbnails"; // keyPath: id, index: carId
    public const string Outbox = "outbox";         // keyPath: carId
    public const string Meta = "meta";             // keyPath: key
    public const string PhotoOutbox = "photoOutbox"; // keyPath: photoId

    public const string CarIdIndex = "carId";
}
