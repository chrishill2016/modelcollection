using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelCollection.Models;
using ModelCollection.Services;

namespace ModelCollection.Native.Firebase;

/// <summary>
/// Firestore and Cloud Storage over their REST APIs. Reads and writes exactly the same documents and
/// files as the web app's js/firebase.js, so phones and the website share one collection.
/// Every request has a time limit (see <see cref="FirebaseHttp"/>).
/// </summary>
public sealed class FirestoreRestRemoteStore(FirebaseOptions options, HttpClient http, IFirebaseTokenSource tokens) : IRemoteStore
{
    private const string ServerUpdatedAt = "serverUpdatedAt";

    private string DatabasePath => $"projects/{options.ProjectId}/databases/(default)";
    private string DocumentsPath => $"{DatabasePath}/documents";
    private string FirestoreUrl => "https://firestore.googleapis.com/v1/";

    public bool SupportsPhotos => options.HasStorage;

    public async Task<SharedCollection?> FindCollectionAsync(string email)
    {
        var query = new JsonObject
        {
            ["from"] = new JsonArray(new JsonObject { ["collectionId"] = "collections" }),
            ["where"] = FieldFilter("memberEmails", "ARRAY_CONTAINS", new JsonObject { ["stringValue"] = email }),
            ["limit"] = 1,
        };
        var docs = await RunQueryAsync(DocumentsPath, query);
        return docs.Count == 0 ? null : ToCollection(docs[0].Name, docs[0].Fields);
    }

    public async Task<SharedCollection> CreateCollectionAsync(string name, string ownerEmail)
    {
        var id = NewDocumentId();
        var fields = FirestoreValues.ToFields(new { name, memberEmails = new[] { ownerEmail } });
        await CommitAsync(new JsonObject
        {
            ["update"] = new JsonObject { ["name"] = $"{DocumentsPath}/collections/{id}", ["fields"] = fields },
            ["updateTransforms"] = ServerTimestamp("createdAt"),
            ["currentDocument"] = new JsonObject { ["exists"] = false },
        });
        return new SharedCollection(id, name, [ownerEmail]);
    }

    public Task UpdateMembersAsync(string collectionId, IReadOnlyList<string> memberEmails) =>
        CommitAsync(new JsonObject
        {
            ["update"] = new JsonObject
            {
                ["name"] = $"{DocumentsPath}/collections/{collectionId}",
                ["fields"] = FirestoreValues.ToFields(new { memberEmails }),
            },
            ["updateMask"] = new JsonObject { ["fieldPaths"] = new JsonArray("memberEmails") },
        });

    public async Task<RemotePullResult> PullAsync(string collectionId, long cursor)
    {
        var (items, next) = await PullChangedAsync<ModelCar>(collectionId, "cars", cursor);
        return new RemotePullResult(items, next);
    }

    public async Task PushAsync(string collectionId, IReadOnlyList<ModelCar> cars)
    {
        // Firestore commits are limited to 500 writes.
        foreach (var chunk in cars.Chunk(400))
        {
            await CommitAsync(chunk.Select(car => SetWithServerTimestamp($"collections/{collectionId}/cars/{car.Id}", car)).ToArray());
        }
    }

    public async Task<RemotePhotoPullResult> PullPhotosAsync(string collectionId, long cursor)
    {
        var (items, next) = await PullChangedAsync<RemotePhoto>(collectionId, "photos", cursor);
        return new RemotePhotoPullResult(items, next);
    }

    public async Task UploadPhotoAsync(string collectionId, CarPhoto photo, CarPhoto thumbnail)
    {
        await UploadFileAsync(PhotoPath(collectionId, photo.Id, thumbnail: true), thumbnail.DataUrl);
        await UploadFileAsync(PhotoPath(collectionId, photo.Id, thumbnail: false), photo.DataUrl);
        // Write metadata last so other devices only see photos whose files exist.
        await CommitAsync(SetWithServerTimestamp($"collections/{collectionId}/photos/{photo.Id}",
            new RemotePhoto(photo.Id, photo.CarId, photo.Created, IsDeleted: false)));
    }

    public async Task DeletePhotoAsync(string collectionId, string photoId, string carId)
    {
        await CommitAsync(SetWithServerTimestamp($"collections/{collectionId}/photos/{photoId}",
            new { id = photoId, carId, created = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"), isDeleted = true }));
        foreach (var thumbnail in new[] { true, false })
        {
            var token = await TokenAsync();
            using var response = await FirebaseHttp.SendAsync(http,
                () => new HttpRequestMessage(HttpMethod.Delete, StorageObjectUrl(PhotoPath(collectionId, photoId, thumbnail))),
                FirebaseHttp.ShortTimeout, token, "Firebase");
            if (response.StatusCode != HttpStatusCode.NotFound)
            {
                await FirebaseHttp.EnsureSuccessAsync(response, "Deleting a photo");
            }
        }
    }

    public async Task<string> DownloadPhotoAsync(string collectionId, string photoId, bool thumbnail)
    {
        var token = await TokenAsync();
        using var response = await FirebaseHttp.SendAsync(http,
            () => new HttpRequestMessage(HttpMethod.Get, StorageObjectUrl(PhotoPath(collectionId, photoId, thumbnail)) + "?alt=media"),
            FirebaseHttp.PhotoTimeout, token, "Firebase");
        await FirebaseHttp.EnsureSuccessAsync(response, "Downloading a photo");
        var bytes = await response.Content.ReadAsByteArrayAsync();
        var type = response.Content.Headers.ContentType?.MediaType ?? "image/jpeg";
        return $"data:{type};base64,{Convert.ToBase64String(bytes)}";
    }

    // ---- Firestore ----

    private async Task<(List<T> Items, long Cursor)> PullChangedAsync<T>(string collectionId, string subcollection, long cursor)
    {
        var query = new JsonObject
        {
            ["from"] = new JsonArray(new JsonObject { ["collectionId"] = subcollection }),
            ["where"] = FieldFilter(ServerUpdatedAt, "GREATER_THAN_OR_EQUAL",
                new JsonObject { ["timestampValue"] = FirestoreValues.Timestamp(cursor) }),
            ["orderBy"] = new JsonArray(new JsonObject
            {
                ["field"] = new JsonObject { ["fieldPath"] = ServerUpdatedAt },
                ["direction"] = "ASCENDING",
            }),
        };

        var next = cursor;
        var items = new List<T>();
        foreach (var (_, fields) in await RunQueryAsync($"{DocumentsPath}/collections/{collectionId}", query))
        {
            var plain = FirestoreValues.PlainObject(fields);
            if (plain[ServerUpdatedAt] is JsonValue updated && updated.TryGetValue<long>(out var millis))
            {
                next = Math.Max(next, millis);
            }

            plain.Remove(ServerUpdatedAt);
            items.Add(plain.Deserialize<T>(FirestoreValues.Json)!);
        }

        return (items, next);
    }

    private async Task<List<(string Name, JsonElement Fields)>> RunQueryAsync(string parent, JsonObject structuredQuery)
    {
        var token = await TokenAsync();
        var body = new JsonObject { ["structuredQuery"] = structuredQuery };
        using var response = await FirebaseHttp.SendAsync(http,
            () => new HttpRequestMessage(HttpMethod.Post, $"{FirestoreUrl}{parent}:runQuery") { Content = FirebaseHttp.JsonContent(body) },
            FirebaseHttp.ShortTimeout, token);
        var result = await FirebaseHttp.ReadJsonAsync(response, "Reading from the cloud");

        // runQuery streams one entry per document, plus entries without "document" for progress.
        var docs = new List<(string, JsonElement)>();
        foreach (var entry in result.EnumerateArray())
        {
            if (entry.TryGetProperty("document", out var doc))
            {
                docs.Add((doc.GetProperty("name").GetString()!,
                    doc.TryGetProperty("fields", out var fields) ? fields : JsonDocument.Parse("{}").RootElement.Clone()));
            }
        }

        return docs;
    }

    private async Task CommitAsync(params JsonObject[] writes)
    {
        var token = await TokenAsync();
        var body = new JsonObject { ["writes"] = new JsonArray(writes.Select(w => (JsonNode)w).ToArray()) };
        using var response = await FirebaseHttp.SendAsync(http,
            () => new HttpRequestMessage(HttpMethod.Post, $"{FirestoreUrl}{DatabasePath}/documents:commit") { Content = FirebaseHttp.JsonContent(body) },
            FirebaseHttp.ShortTimeout, token);
        await FirebaseHttp.EnsureSuccessAsync(response, "Saving to the cloud");
    }

    /// <summary>Replaces a whole document (like the JS SDK's setDoc) and stamps serverUpdatedAt.</summary>
    private JsonObject SetWithServerTimestamp<T>(string path, T value)
    {
        var fields = FirestoreValues.ToFields(value);
        fields.Remove(ServerUpdatedAt);
        return new JsonObject
        {
            ["update"] = new JsonObject { ["name"] = $"{DocumentsPath}/{path}", ["fields"] = fields },
            ["updateTransforms"] = ServerTimestamp(ServerUpdatedAt),
        };
    }

    private static JsonArray ServerTimestamp(string field) =>
        new(new JsonObject { ["fieldPath"] = field, ["setToServerValue"] = "REQUEST_TIME" });

    private static JsonObject FieldFilter(string field, string op, JsonObject value) => new()
    {
        ["fieldFilter"] = new JsonObject
        {
            ["field"] = new JsonObject { ["fieldPath"] = field },
            ["op"] = op,
            ["value"] = value,
        },
    };

    private static SharedCollection ToCollection(string documentName, JsonElement fields)
    {
        var plain = FirestoreValues.PlainObject(fields);
        var members = plain["memberEmails"] is JsonArray list ? list.Select(m => m!.GetValue<string>()).ToList() : [];
        // The id is the last segment of the document's full name.
        return new SharedCollection(documentName[(documentName.LastIndexOf('/') + 1)..], plain["name"]?.GetValue<string>() ?? "", members);
    }

    /// <summary>A random 20-character id, like the Firebase SDKs generate.</summary>
    internal static string NewDocumentId()
    {
        const string chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
        return string.Create(20, 0, (span, _) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = chars[RandomNumberGenerator.GetInt32(chars.Length)];
            }
        });
    }

    // ---- Cloud Storage ----

    private static string PhotoPath(string collectionId, string photoId, bool thumbnail) =>
        $"collections/{collectionId}/{(thumbnail ? "thumbs" : "photos")}/{photoId}.jpg";

    private string StorageObjectUrl(string path) =>
        $"https://firebasestorage.googleapis.com/v0/b/{options.StorageBucket}/o/{Uri.EscapeDataString(path)}";

    private async Task UploadFileAsync(string path, string dataUrl)
    {
        var (contentType, bytes) = ParseDataUrl(dataUrl);
        var metadata = new JsonObject
        {
            ["name"] = path,
            ["contentType"] = contentType,
            ["cacheControl"] = "private, max-age=31536000, immutable",
        };

        var token = await TokenAsync();
        using var response = await FirebaseHttp.SendAsync(http, () =>
        {
            // Multipart upload (metadata + file in one request), as the Firebase JS SDK does.
            var content = new MultipartContent("related");
            content.Add(new StringContent(metadata.ToJsonString(), System.Text.Encoding.UTF8, "application/json"));
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            content.Add(file);
            var request = new HttpRequestMessage(HttpMethod.Post,
                $"https://firebasestorage.googleapis.com/v0/b/{options.StorageBucket}/o?name={Uri.EscapeDataString(path)}")
            { Content = content };
            request.Headers.Add("X-Goog-Upload-Protocol", "multipart");
            return request;
        }, FirebaseHttp.PhotoTimeout, token, "Firebase");
        await FirebaseHttp.EnsureSuccessAsync(response, "Uploading a photo");
    }

    internal static (string ContentType, byte[] Bytes) ParseDataUrl(string dataUrl)
    {
        // data:image/jpeg;base64,....
        var comma = dataUrl.IndexOf(',');
        if (!dataUrl.StartsWith("data:", StringComparison.Ordinal) || comma < 0 || !dataUrl[..comma].EndsWith(";base64", StringComparison.Ordinal))
        {
            throw new FormatException("Photo is not a base64 data URL");
        }

        var contentType = dataUrl[5..dataUrl.IndexOf(';')];
        return (contentType, Convert.FromBase64String(dataUrl[(comma + 1)..]));
    }

    private async Task<string> TokenAsync()
    {
        using var cts = new CancellationTokenSource(FirebaseHttp.ShortTimeout);
        return await tokens.GetIdTokenAsync(cts.Token);
    }
}
