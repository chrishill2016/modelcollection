using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelCollection.Native.Firebase;

namespace ModelCollection.Tests.Native;

public class FirestoreRestRemoteStoreTests
{
    private const string Docs = "projects/proj/databases/(default)/documents";
    private readonly FakeHttp _http = new();
    private readonly FirestoreRestRemoteStore _store;

    public FirestoreRestRemoteStoreTests() =>
        _store = new FirestoreRestRemoteStore(
            new FirebaseOptions { ApiKey = "key", ProjectId = "proj", StorageBucket = "bucket.app" },
            new HttpClient(_http), new FixedToken());

    private static string QueryResult(params (string Name, object Fields)[] docs) =>
        new JsonArray(docs.Select(d => (JsonNode)new JsonObject
        {
            ["document"] = new JsonObject { ["name"] = $"{Docs}/{d.Name}", ["fields"] = JsonSerializer.SerializeToNode(d.Fields) },
        }).Append(new JsonObject { ["readTime"] = "2026-05-01T10:00:00Z" }).ToArray()).ToJsonString();

    [Fact]
    public async Task Finds_the_collection_the_user_belongs_to()
    {
        _http.On(HttpMethod.Post, $"{Docs}:runQuery", QueryResult(("collections/abc123", new
        {
            name = new { stringValue = "Dad's cars" },
            memberEmails = new { arrayValue = new { values = new[] { new { stringValue = "dad@example.com" }, new { stringValue = "chris@example.com" } } } },
        })));

        var found = await _store.FindCollectionAsync("dad@example.com");

        Assert.Equal("abc123", found!.Id);
        Assert.Equal("Dad's cars", found.Name);
        Assert.Equal(["dad@example.com", "chris@example.com"], found.MemberEmails);
        var sent = Assert.Single(_http.Requests);
        Assert.Equal("Bearer id-token", sent.Authorization);
        var where = JsonNode.Parse(sent.Body)!["structuredQuery"]!["where"]!["fieldFilter"]!;
        Assert.Equal("ARRAY_CONTAINS", where["op"]!.GetValue<string>());
    }

    [Fact]
    public async Task Pulls_changed_cars_and_moves_the_cursor_to_the_newest()
    {
        _http.On(HttpMethod.Post, $"{Docs}/collections/c1:runQuery", QueryResult(
            ("collections/c1/cars/a", new
            {
                id = new { stringValue = "a" },
                make = new { stringValue = "Mini" },
                year = new { integerValue = "1965" },
                serverUpdatedAt = new { timestampValue = "2026-05-01T10:00:00.250Z" },
            }),
            ("collections/c1/cars/b", new
            {
                id = new { stringValue = "b" },
                make = new { stringValue = "Jaguar" },
                serverUpdatedAt = new { timestampValue = "2026-05-01T09:00:00Z" },
            })));

        var result = await _store.PullAsync("c1", 1000);

        Assert.Equal(["Mini", "Jaguar"], result.Cars.Select(c => c.Make));
        Assert.Equal(1965, result.Cars[0].Year);
        Assert.Equal(DateTimeOffset.Parse("2026-05-01T10:00:00.250Z").ToUnixTimeMilliseconds(), result.Cursor);
        var query = JsonNode.Parse(_http.Requests[0].Body)!["structuredQuery"]!;
        Assert.Equal("cars", query["from"]![0]!["collectionId"]!.GetValue<string>());
        Assert.Equal("1970-01-01T00:00:01.000Z", query["where"]!["fieldFilter"]!["value"]!["timestampValue"]!.GetValue<string>());
    }

    [Fact]
    public async Task Pushing_replaces_each_car_and_stamps_the_server_time()
    {
        _http.On(HttpMethod.Post, ":commit", "{}");

        await _store.PushAsync("c1", [TestData.Car(id: "a"), TestData.Car(id: "b")]);

        var writes = JsonNode.Parse(Assert.Single(_http.Requests).Body)!["writes"]!.AsArray();
        Assert.Equal(2, writes.Count);
        Assert.Equal($"{Docs}/collections/c1/cars/a", writes[0]!["update"]!["name"]!.GetValue<string>());
        Assert.Equal("Ferrari", writes[0]!["update"]!["fields"]!["make"]!["stringValue"]!.GetValue<string>());
        Assert.Null(writes[0]!["updateMask"]);
        Assert.Equal("serverUpdatedAt", writes[0]!["updateTransforms"]![0]!["fieldPath"]!.GetValue<string>());
        Assert.Equal("REQUEST_TIME", writes[0]!["updateTransforms"]![0]!["setToServerValue"]!.GetValue<string>());
    }

    [Fact]
    public async Task Uploads_thumbnail_then_photo_then_metadata()
    {
        _http.On(HttpMethod.Post, "firebasestorage.googleapis.com", "{}").On(HttpMethod.Post, ":commit", "{}");
        var created = DateTimeOffset.Parse("2026-05-01T10:00:00Z");
        var jpeg = "data:image/jpeg;base64," + Convert.ToBase64String([1, 2, 3]);

        await _store.UploadPhotoAsync("c1", new CarPhoto("p1", "a", jpeg, created), new CarPhoto("p1", "a", jpeg, created));

        Assert.Equal(3, _http.Requests.Count);
        Assert.Contains("name=collections%2Fc1%2Fthumbs%2Fp1.jpg", _http.Requests[0].Url);
        Assert.Contains("name=collections%2Fc1%2Fphotos%2Fp1.jpg", _http.Requests[1].Url);
        Assert.Equal("Firebase id-token", _http.Requests[0].Authorization);
        Assert.Equal("multipart/related", _http.Requests[0].ContentType);
        Assert.Contains("\"contentType\":\"image/jpeg\"", _http.Requests[0].Body);
        Assert.Contains($"{Docs}/collections/c1/photos/p1", _http.Requests[2].Body);
    }

    [Fact]
    public async Task Downloads_a_photo_as_a_data_url()
    {
        _http.On(HttpMethod.Get, "/o/collections%2Fc1%2Fthumbs%2Fp1.jpg?alt=media", () =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) { Headers = { ContentType = new("image/jpeg") } } });

        var dataUrl = await _store.DownloadPhotoAsync("c1", "p1", thumbnail: true);

        Assert.Equal("data:image/jpeg;base64,AQID", dataUrl);
    }

    [Fact]
    public async Task Deleting_a_photo_ignores_files_that_are_already_gone()
    {
        _http.On(HttpMethod.Post, ":commit", "{}").On(HttpMethod.Delete, "firebasestorage", "{}", HttpStatusCode.NotFound);

        await _store.DeletePhotoAsync("c1", "p1", "a");

        Assert.Equal(3, _http.Requests.Count);
        Assert.Contains("\"isDeleted\":{\"booleanValue\":true}", _http.Requests[0].Body);
    }

    [Fact]
    public async Task No_connection_is_reported_as_a_weak_signal_not_a_crash()
    {
        _http.Throw = new HttpRequestException("Network is unreachable");

        var ex = await Assert.ThrowsAsync<WeakSignalException>(() => _store.PullAsync("c1", 0));

        Assert.Contains("safe on this phone", ex.Message);
    }

    [Fact]
    public async Task Server_errors_say_what_went_wrong()
    {
        _http.On(HttpMethod.Post, ":commit", "{\"error\":{\"message\":\"Missing or insufficient permissions.\"}}", HttpStatusCode.Forbidden);

        var ex = await Assert.ThrowsAsync<FirebaseException>(() => _store.PushAsync("c1", [TestData.Car()]));

        Assert.Contains("insufficient permissions", ex.Message);
    }
}
