using ModelCollection.Services;

namespace ModelCollection.Mobile.Services;

/// <summary>The installed app is updated by installing a new APK, so there is no in-app "new version" prompt.</summary>
public sealed class NoUpdateService : IUpdateService
{
    public bool UpdateAvailable => false;

    public event Action? Changed { add { } remove { } }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task ApplyUpdateAsync() => Task.CompletedTask;
}
