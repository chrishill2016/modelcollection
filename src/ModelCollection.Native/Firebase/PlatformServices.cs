namespace ModelCollection.Native.Firebase;

/// <summary>The phone's own Google account picker. Returns a Google ID token, or null if the user cancelled.</summary>
public interface IGoogleSignIn
{
    Task<string?> SignInAsync();

    /// <summary>Forgets the chosen account so the picker shows again next time.</summary>
    Task SignOutAsync();
}

/// <summary>Small encrypted key/value storage on the phone (Android Keystore / iOS Keychain).</summary>
public interface ISecureSettings
{
    Task<string?> GetAsync(string key);
    Task SetAsync(string key, string value);
    void Remove(string key);
}

/// <summary>Hands out a current Firebase ID token for calls to Firestore and Storage.</summary>
public interface IFirebaseTokenSource
{
    Task<string> GetIdTokenAsync(CancellationToken cancellationToken);
}

/// <summary>Thrown when the phone can't reach the cloud in time; syncing simply tries again later.</summary>
public sealed class WeakSignalException(Exception inner)
    : Exception("Signal too weak to sync just now. Your changes are safe on this phone and will sync later.", inner);
