using System.Text.Json;
using System.Text.Json.Nodes;
using ModelCollection.Models;
using ModelCollection.Services;

namespace ModelCollection.Native.Firebase;

/// <summary>
/// Firebase sign-in for the phone app. The phone's Google account picker supplies a Google ID token,
/// which is exchanged for a Firebase session over the Firebase Auth REST API. The signed-in user and
/// refresh token are kept in secure storage, so the app opens signed in straight away with no signal.
/// </summary>
public sealed class FirebaseRestAuthService(
    FirebaseOptions options,
    HttpClient http,
    IGoogleSignIn google,
    ISecureSettings settings,
    TimeProvider clock,
    ILogger<FirebaseRestAuthService> logger) : IAuthService, IFirebaseTokenSource
{
    internal const string RefreshTokenKey = "firebase.refreshToken";
    internal const string UserKey = "firebase.user";

    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private string? _refreshToken;
    private string? _idToken;
    private DateTimeOffset _idTokenExpires;

    public bool IsConfigured => options.IsConfigured;
    public bool IsReady { get; private set; }
    public AppUser? User { get; private set; }

    public event Action? Changed;

    public async Task InitializeAsync()
    {
        try
        {
            _refreshToken = await settings.GetAsync(RefreshTokenKey);
            if (_refreshToken is not null && await settings.GetAsync(UserKey) is { } userJson)
            {
                User = JsonSerializer.Deserialize<AppUser>(userJson, FirestoreValues.Json);
            }
        }
        catch (Exception ex)
        {
            // Secure storage can be wiped (e.g. app data restored to a new phone); just sign in again.
            logger.LogWarning(ex, "Could not read the saved sign-in");
            _refreshToken = null;
            User = null;
        }

        IsReady = true;
        Changed?.Invoke();
    }

    public async Task SignInAsync()
    {
        if (!IsConfigured)
        {
            throw new InvalidOperationException("Cloud sync isn't set up in this build.");
        }

        var googleIdToken = await google.SignInAsync();
        if (googleIdToken is null)
        {
            return; // Cancelled.
        }

        var body = new JsonObject
        {
            ["postBody"] = $"id_token={Uri.EscapeDataString(googleIdToken)}&providerId=google.com",
            ["requestUri"] = "http://localhost",
            ["returnSecureToken"] = true,
            ["returnIdpCredential"] = true,
        };
        using var response = await FirebaseHttp.SendAsync(http, () => new HttpRequestMessage(HttpMethod.Post,
            $"https://identitytoolkit.googleapis.com/v1/accounts:signInWithIdp?key={options.ApiKey}")
        { Content = FirebaseHttp.JsonContent(body) }, FirebaseHttp.ShortTimeout);
        var result = await FirebaseHttp.ReadJsonAsync(response, "Sign-in");

        var user = new AppUser(
            result.GetProperty("localId").GetString()!,
            result.GetProperty("email").GetString()!,
            Optional(result, "displayName") ?? Optional(result, "fullName"),
            Optional(result, "photoUrl"));

        await SaveSessionAsync(
            result.GetProperty("idToken").GetString()!,
            result.GetProperty("refreshToken").GetString()!,
            ExpiresIn(result, "expiresIn"));
        User = user;
        await settings.SetAsync(UserKey, JsonSerializer.Serialize(user, FirestoreValues.Json));
        Changed?.Invoke();
    }

    public async Task SignOutAsync()
    {
        settings.Remove(RefreshTokenKey);
        settings.Remove(UserKey);
        _refreshToken = null;
        _idToken = null;
        User = null;
        try
        {
            await google.SignOutAsync();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not clear the Google account choice");
        }

        Changed?.Invoke();
    }

    public async Task<string> GetIdTokenAsync(CancellationToken cancellationToken)
    {
        await _tokenLock.WaitAsync(cancellationToken);
        try
        {
            // Refresh a little early so a token doesn't expire part-way through a sync.
            if (_idToken is not null && clock.GetUtcNow() < _idTokenExpires - TimeSpan.FromMinutes(5))
            {
                return _idToken;
            }

            var refreshToken = _refreshToken ?? throw new InvalidOperationException("Sign in to sync");
            using var response = await FirebaseHttp.SendAsync(http, () => new HttpRequestMessage(HttpMethod.Post,
                $"https://securetoken.googleapis.com/v1/token?key={options.ApiKey}")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["refresh_token"] = refreshToken,
                }),
            }, FirebaseHttp.ShortTimeout);

            JsonElement result;
            try
            {
                result = await FirebaseHttp.ReadJsonAsync(response, "Refreshing sign-in");
            }
            catch (FirebaseException ex) when (ex.ServerMessage is "TOKEN_EXPIRED" or "USER_DISABLED" or "USER_NOT_FOUND" or "INVALID_REFRESH_TOKEN")
            {
                // The session was revoked; the user needs to sign in again (local data is untouched).
                await SignOutAsync();
                throw new InvalidOperationException("Please sign in again to sync.", ex);
            }

            await SaveSessionAsync(
                result.GetProperty("id_token").GetString()!,
                result.GetProperty("refresh_token").GetString()!,
                ExpiresIn(result, "expires_in"));
            return _idToken!;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private async Task SaveSessionAsync(string idToken, string refreshToken, TimeSpan expiresIn)
    {
        _idToken = idToken;
        _idTokenExpires = clock.GetUtcNow() + expiresIn;
        if (refreshToken != _refreshToken)
        {
            _refreshToken = refreshToken;
            await settings.SetAsync(RefreshTokenKey, refreshToken);
        }
    }

    private static TimeSpan ExpiresIn(JsonElement result, string property) =>
        TimeSpan.FromSeconds(result.TryGetProperty(property, out var e) && int.TryParse(e.GetString(), out var s) ? s : 3600);

    private static string? Optional(JsonElement result, string property) =>
        result.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
