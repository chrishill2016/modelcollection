using Microsoft.JSInterop;

namespace ModelCollection.Services;

/// <summary>Loads js/browser.js: connectivity, image resizing, file downloads and app updates.</summary>
/// <remarks>
/// This is a singleton, but in the phone app the JS runtime belongs to the web view, not the app, so the
/// layout calls <see cref="Attach"/> with the page's own runtime. In the browser they are the same object.
/// </remarks>
public sealed class BrowserInterop(IJSRuntime js) : IAsyncDisposable
{
    /// <summary>Served from this library's static assets, so every host (web or phone) shares it.</summary>
    public const string ModulePath = "./_content/ModelCollection.Core/js/browser.js";

    private IJSRuntime _js = js;
    private Task<IJSObjectReference>? _module;

    /// <summary>Uses the page's JS runtime from now on.</summary>
    public void Attach(IJSRuntime runtime)
    {
        if (!ReferenceEquals(runtime, _js))
        {
            _js = runtime;
            _module = null;
        }
    }

    private Task<IJSObjectReference> ModuleAsync()
    {
        // Don't keep a failed load (e.g. called before the page was ready); try again next time.
        if (_module is null || _module.IsFaulted || _module.IsCanceled)
        {
            _module = _js.InvokeAsync<IJSObjectReference>("import", ModulePath).AsTask();
        }

        return _module;
    }

    public async Task<T> InvokeAsync<T>(string identifier, params object?[] args) =>
        await (await ModuleAsync()).InvokeAsync<T>(identifier, args);

    public async Task InvokeVoidAsync(string identifier, params object?[] args) =>
        await (await ModuleAsync()).InvokeVoidAsync(identifier, args);

    public async ValueTask DisposeAsync()
    {
        if (_module is { IsCompletedSuccessfully: true })
        {
            await _module.Result.DisposeAsync();
        }
    }
}
