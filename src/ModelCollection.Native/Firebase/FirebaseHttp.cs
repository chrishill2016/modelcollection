using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ModelCollection.Native.Firebase;

/// <summary>Sends Firebase REST requests with a hard time limit, so a weak signal fails fast instead of hanging.</summary>
internal static class FirebaseHttp
{
    /// <summary>Time allowed for a small request (sign-in, Firestore reads and writes).</summary>
    public static readonly TimeSpan ShortTimeout = TimeSpan.FromSeconds(20);

    /// <summary>Time allowed for a photo upload or download.</summary>
    public static readonly TimeSpan PhotoTimeout = TimeSpan.FromSeconds(90);

    public static async Task<HttpResponseMessage> SendAsync(
        HttpClient http, Func<HttpRequestMessage> createRequest, TimeSpan timeout, string? bearer = null, string scheme = "Bearer")
    {
        using var cts = new CancellationTokenSource(timeout);
        using var request = createRequest();
        if (bearer is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue(scheme, bearer);
        }

        try
        {
            var response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cts.Token);
            return response;
        }
        catch (OperationCanceledException ex) when (cts.IsCancellationRequested)
        {
            throw new WeakSignalException(ex);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is null)
        {
            // DNS failure, connection refused or dropped: no usable connection.
            throw new WeakSignalException(ex);
        }
    }

    public static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response, string action)
    {
        var text = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            throw new FirebaseException(action, response.StatusCode, ErrorMessage(text));
        }

        return string.IsNullOrWhiteSpace(text) ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    public static async Task EnsureSuccessAsync(HttpResponseMessage response, string action)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new FirebaseException(action, response.StatusCode, ErrorMessage(await response.Content.ReadAsStringAsync()));
        }
    }

    public static HttpContent JsonContent(JsonNode body) =>
        new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json");

    private static string ErrorMessage(string body)
    {
        try
        {
            var error = JsonNode.Parse(body)?["error"];
            return error?["message"]?.GetValue<string>() ?? error?.GetValue<string>() ?? body;
        }
        catch (Exception)
        {
            return body.Length > 200 ? body[..200] : body;
        }
    }
}

public sealed class FirebaseException(string action, System.Net.HttpStatusCode status, string message)
    : Exception($"{action} failed ({(int)status}): {message}")
{
    public System.Net.HttpStatusCode Status { get; } = status;
    public string ServerMessage { get; } = message;
}
