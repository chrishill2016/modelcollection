using ModelCollection.Native.Firebase;

namespace ModelCollection.Mobile.Services;

/// <summary>Encrypted storage for the sign-in (Android Keystore / iOS Keychain).</summary>
public sealed class MauiSecureSettings : ISecureSettings
{
    public Task<string?> GetAsync(string key) => SecureStorage.Default.GetAsync(key);

    public Task SetAsync(string key, string value) => SecureStorage.Default.SetAsync(key, value);

    public void Remove(string key) => SecureStorage.Default.Remove(key);
}
