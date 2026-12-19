using ModelCollection.Services;

namespace ModelCollection.Mobile.Services;

/// <summary>Online/offline from the phone's own network status rather than the web view's.</summary>
public sealed class MauiConnectivityService : IConnectivityService, IDisposable
{
    public bool IsOnline { get; private set; }

    public event Action<bool>? Changed;

    public Task InitializeAsync()
    {
        IsOnline = Check();
        Connectivity.Current.ConnectivityChanged += OnChanged;
        return Task.CompletedTask;
    }

    private static bool Check() => Connectivity.Current.NetworkAccess == NetworkAccess.Internet;

    private void OnChanged(object? sender, ConnectivityChangedEventArgs e)
    {
        var online = Check();
        if (online == IsOnline)
        {
            return;
        }

        IsOnline = online;
        Changed?.Invoke(online);
    }

    public void Dispose() => Connectivity.Current.ConnectivityChanged -= OnChanged;
}
