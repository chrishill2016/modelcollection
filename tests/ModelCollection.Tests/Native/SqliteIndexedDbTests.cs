using ModelCollection.Native.Storage;

namespace ModelCollection.Tests.Native;

public sealed class SqliteIndexedDbTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"mc-{Guid.NewGuid():N}.db");
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.Parse("2026-05-01T10:00:00Z"));

    [Fact]
    public async Task Cars_photos_and_outbox_round_trip_through_the_local_store()
    {
        using var db = new SqliteIndexedDb(_path);
        var store = new LocalStore(db, _clock);

        var car = await store.SaveCarAsync(TestData.Car(id: "a") with { Tags = ["Rally"], PurchasePrice = 12.5m });
        await store.AddPhotoAsync(new CarPhoto("p1", "a", "data:full", _clock.GetUtcNow()), new CarPhoto("p1", "a", "data:thumb", _clock.GetUtcNow()));
        await store.AddPhotoAsync(new CarPhoto("p2", "b", "data:full", _clock.GetUtcNow()), new CarPhoto("p2", "b", "data:thumb", _clock.GetUtcNow()));

        Assert.Equal(car, await store.GetCarAsync("a"));
        Assert.Equal("p1", Assert.Single(await store.GetThumbnailsAsync("a")).Id);
        Assert.Equal(1, await store.GetPendingCountAsync());
        Assert.Equal(2, await store.GetPendingPhotoCountAsync());
    }

    [Fact]
    public async Task Version_changes_only_when_that_store_is_written()
    {
        using var db = new SqliteIndexedDb(_path);
        var store = new LocalStore(db, _clock);
        var before = await db.GetVersionAsync(Stores.Cars);

        await store.SetMetaAsync("theme", "Dark");
        Assert.Equal(before, await db.GetVersionAsync(Stores.Cars));

        await store.SaveCarAsync(TestData.Car(id: "a"));
        var saved = await db.GetVersionAsync(Stores.Cars);
        Assert.NotEqual(before, saved);

        await db.DeleteAsync(Stores.Cars, "a");
        Assert.NotEqual(saved, await db.GetVersionAsync(Stores.Cars));
    }

    [Fact]
    public async Task Data_is_still_there_after_the_app_restarts()
    {
        using (var db = new SqliteIndexedDb(_path))
        {
            var store = new LocalStore(db, _clock);
            await store.SaveCarAsync(TestData.Car(id: "a"));
            await store.SetMetaAsync("theme", "Dark");
        }

        using var reopened = new SqliteIndexedDb(_path);
        var again = new LocalStore(reopened, _clock);
        Assert.NotNull(await again.GetCarAsync("a"));
        Assert.Equal("Dark", await again.GetMetaAsync("theme"));
    }

    [Fact]
    public async Task Put_replaces_and_delete_removes()
    {
        using var db = new SqliteIndexedDb(_path);
        var store = new LocalStore(db, _clock);
        await store.SetMetaAsync("k", "1");
        await store.SetMetaAsync("k", "2");
        Assert.Equal("2", await store.GetMetaAsync("k"));
        Assert.Equal(1, await db.CountAsync(Stores.Meta));

        await store.SetMetaAsync("k", null);
        Assert.Null(await store.GetMetaAsync("k"));
        Assert.Equal(0, await db.CountAsync(Stores.Meta));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var file in new[] { _path, _path + "-wal", _path + "-shm" })
        {
            File.Delete(file);
        }
    }
}
