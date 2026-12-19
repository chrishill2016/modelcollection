using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using ModelCollection.Native.Firebase;

namespace ModelCollection.Tests.Native;

public class FirebaseRestAuthServiceTests
{
    private readonly FakeHttp _http = new();
    private readonly FakeGoogle _google = new();
    private readonly FakeSecureSettings _settings = new();
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.Parse("2026-05-01T10:00:00Z"));

    private FirebaseRestAuthService Create() => new(
        new FirebaseOptions { ApiKey = "key", ProjectId = "proj" }, new HttpClient(_http), _google, _settings, _clock,
        NullLogger<FirebaseRestAuthService>.Instance);

    private const string SignInResponse = """
        {"localId":"uid-1","email":"dad@example.com","displayName":"Dad","photoUrl":"https://p","idToken":"id-1","refreshToken":"refresh-1","expiresIn":"3600"}
        """;

    [Fact]
    public async Task Opens_signed_in_with_no_signal()
    {
        var first = Create();
        _http.On(HttpMethod.Post, "accounts:signInWithIdp", SignInResponse);
        await first.InitializeAsync();
        await first.SignInAsync();

        _http.Throw = new HttpRequestException("offline");
        var reopened = Create();
        await reopened.InitializeAsync();

        Assert.True(reopened.IsReady);
        Assert.Equal("dad@example.com", reopened.User?.Email);
    }

    [Fact]
    public async Task Sign_in_swaps_the_google_token_for_a_firebase_session()
    {
        _http.On(HttpMethod.Post, "accounts:signInWithIdp?key=key", SignInResponse);
        var auth = Create();
        await auth.InitializeAsync();

        await auth.SignInAsync();

        Assert.Equal(new AppUser("uid-1", "dad@example.com", "Dad", "https://p"), auth.User);
        Assert.Equal("refresh-1", _settings.Values[FirebaseRestAuthService.RefreshTokenKey]);
        var body = JsonNode.Parse(_http.Requests[0].Body)!;
        Assert.Equal("id_token=google-token&providerId=google.com", body["postBody"]!.GetValue<string>());
        Assert.Equal("id-1", await auth.GetIdTokenAsync(default));
    }

    [Fact]
    public async Task Cancelling_the_account_picker_leaves_you_signed_out()
    {
        _google.Token = null;
        var auth = Create();
        await auth.InitializeAsync();

        await auth.SignInAsync();

        Assert.Null(auth.User);
        Assert.Empty(_http.Requests);
    }

    [Fact]
    public async Task An_expired_token_is_refreshed()
    {
        _http.On(HttpMethod.Post, "accounts:signInWithIdp", SignInResponse)
            .On(HttpMethod.Post, "securetoken.googleapis.com/v1/token", """{"id_token":"id-2","refresh_token":"refresh-2","expires_in":"3600"}""");
        var auth = Create();
        await auth.InitializeAsync();
        await auth.SignInAsync();

        _clock.Advance(TimeSpan.FromMinutes(58));
        Assert.Equal("id-2", await auth.GetIdTokenAsync(default));
        Assert.Contains("grant_type=refresh_token&refresh_token=refresh-1", _http.Requests[^1].Body);
        Assert.Equal("refresh-2", _settings.Values[FirebaseRestAuthService.RefreshTokenKey]);
    }

    [Fact]
    public async Task A_revoked_session_signs_out_and_asks_to_sign_in_again()
    {
        _http.On(HttpMethod.Post, "accounts:signInWithIdp", SignInResponse)
            .On(HttpMethod.Post, "securetoken", """{"error":{"message":"TOKEN_EXPIRED"}}""", HttpStatusCode.BadRequest);
        var auth = Create();
        await auth.InitializeAsync();
        await auth.SignInAsync();
        _clock.Advance(TimeSpan.FromHours(2));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => auth.GetIdTokenAsync(default));

        Assert.Contains("sign in again", ex.Message);
        Assert.Null(auth.User);
        Assert.False(_settings.Values.ContainsKey(FirebaseRestAuthService.RefreshTokenKey));
    }

    private sealed class FakeGoogle : IGoogleSignIn
    {
        public string? Token { get; set; } = "google-token";
        public Task<string?> SignInAsync() => Task.FromResult(Token);
        public Task SignOutAsync() => Task.CompletedTask;
    }

    private sealed class FakeSecureSettings : ISecureSettings
    {
        public Dictionary<string, string> Values { get; } = [];
        public Task<string?> GetAsync(string key) => Task.FromResult(Values.GetValueOrDefault(key));
        public Task SetAsync(string key, string value) { Values[key] = value; return Task.CompletedTask; }
        public void Remove(string key) => Values.Remove(key);
    }
}
