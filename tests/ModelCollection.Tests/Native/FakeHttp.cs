using System.Net;
using System.Text;

namespace ModelCollection.Tests.Native;

/// <summary>Records requests and answers each with the first matching canned response.</summary>
internal sealed class FakeHttp : HttpMessageHandler
{
    public sealed record Sent(HttpMethod Method, string Url, string? Authorization, string Body, string? ContentType);

    private readonly List<(Func<HttpRequestMessage, bool> Match, Func<HttpResponseMessage> Respond)> _routes = [];

    public List<Sent> Requests { get; } = [];

    public Exception? Throw { get; set; }

    public FakeHttp On(HttpMethod method, string urlContains, string json, HttpStatusCode status = HttpStatusCode.OK) =>
        On(method, urlContains, () => new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") });

    public FakeHttp On(HttpMethod method, string urlContains, Func<HttpResponseMessage> respond)
    {
        _routes.Add((r => r.Method == method && r.RequestUri!.ToString().Contains(urlContains, StringComparison.Ordinal), respond));
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add(new Sent(request.Method, request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(), body,
            request.Content?.Headers.ContentType?.MediaType));
        if (Throw is not null)
        {
            throw Throw;
        }

        foreach (var (match, respond) in _routes)
        {
            if (match(request))
            {
                return respond();
            }
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"error\":{\"message\":\"no route\"}}") };
    }
}

internal sealed class FixedToken(string token = "id-token") : ModelCollection.Native.Firebase.IFirebaseTokenSource
{
    public Task<string> GetIdTokenAsync(CancellationToken cancellationToken) => Task.FromResult(token);
}
