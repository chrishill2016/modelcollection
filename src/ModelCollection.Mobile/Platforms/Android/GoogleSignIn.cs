using Android.OS;
using AndroidX.Credentials;
using Java.Util.Concurrent;
using Microsoft.Extensions.Logging;
using ModelCollection.Models;
using ModelCollection.Native.Firebase;
using Xamarin.GoogleAndroid.Libraries.Identity.GoogleId;

namespace ModelCollection.Mobile.Services;

/// <summary>
/// "Sign in with Google" using Android's built-in account picker (Credential Manager). It returns a
/// Google ID token for the Firebase project's web client, which Firebase Auth accepts.
/// </summary>
public sealed class GoogleSignIn(FirebaseOptions options, ILogger<GoogleSignIn> logger) : IGoogleSignIn
{
    public async Task<string?> SignInAsync()
    {
        if (string.IsNullOrWhiteSpace(options.GoogleWebClientId))
        {
            throw new InvalidOperationException("Google sign-in isn't set up in this build (missing web client ID).");
        }

        var activity = Platform.CurrentActivity ?? throw new InvalidOperationException("The app isn't in the foreground.");
        var request = new GetCredentialRequest.Builder()
            .AddCredentialOption(new GetSignInWithGoogleOption.Builder(options.GoogleWebClientId).Build())
            .Build();

        var callback = new Callback();
        var manager = CredentialManager.Create(activity);
        manager.GetCredentialAsync(activity, request, new CancellationSignal(), Executors.NewSingleThreadExecutor()!, callback);

        Java.Lang.Object? result;
        try
        {
            result = await callback.Task;
        }
        catch (CredentialException ex) when (ex.JavaType.EndsWith("GetCredentialCancellationException", StringComparison.Ordinal))
        {
            return null;
        }
        catch (CredentialException ex) when (ex.JavaType.EndsWith("NoCredentialException", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("No Google account found on this phone. Add one in the phone's Settings → Accounts, then try again.", ex);
        }

        var credential = (result as GetCredentialResponse)?.Credential;
        if (credential is CustomCredential custom
            && custom.Type is GoogleIdTokenCredential.TypeGoogleIdTokenCredential or GoogleIdTokenCredential.TypeGoogleIdTokenSiwgCredential)
        {
            return GoogleIdTokenCredential.CreateFrom(custom.Data).IdToken;
        }

        logger.LogWarning("Unexpected credential type {Type}", credential?.Type);
        throw new InvalidOperationException("Google sign-in returned an unexpected response.");
    }

    public async Task SignOutAsync()
    {
        var activity = Platform.CurrentActivity;
        if (activity is null)
        {
            return;
        }

        var callback = new Callback();
        CredentialManager.Create(activity).ClearCredentialStateAsync(
            new ClearCredentialStateRequest(), new CancellationSignal(), Executors.NewSingleThreadExecutor()!, callback);
        await callback.Task;
    }

    private sealed class Callback : Java.Lang.Object, ICredentialManagerCallback
    {
        private readonly TaskCompletionSource<Java.Lang.Object?> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<Java.Lang.Object?> Task => _tcs.Task;

        public void OnResult(Java.Lang.Object? result) => _tcs.TrySetResult(result);

        public void OnError(Java.Lang.Object e) => _tcs.TrySetException(new CredentialException(e));
    }

    /// <summary>A Credential Manager error (a Java exception object), e.g. the user cancelled.</summary>
    private sealed class CredentialException(Java.Lang.Object error) : Exception($"Google sign-in failed: {error}")
    {
        public string JavaType { get; } = error.Class.Name;
    }
}
