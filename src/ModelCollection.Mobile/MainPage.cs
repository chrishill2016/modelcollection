using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebView.Maui;

namespace ModelCollection.Mobile;

/// <summary>A full-screen web view showing the shared Blazor screens, served from inside the app (no network).</summary>
public sealed class MainPage : ContentPage
{
    private readonly BlazorWebView _webView;

    public MainPage()
    {
        BackgroundColor = Services.SystemBars.Light;
        _webView = new BlazorWebView { HostPage = "wwwroot/index.html" };
        _webView.RootComponents.Add(new RootComponent { Selector = "#app", ComponentType = typeof(ModelCollection.App) });
        _webView.RootComponents.Add(new RootComponent { Selector = "head::after", ComponentType = typeof(HeadOutlet) });
        Content = _webView;
    }

    /// <summary>The phone's Back button goes back a page in the app, and only leaves the app from the first page.</summary>
    protected override bool OnBackButtonPressed()
    {
#if ANDROID
        if (_webView.Handler?.PlatformView is Android.Webkit.WebView web && web.CanGoBack())
        {
            web.GoBack();
            return true;
        }
#endif
        return base.OnBackButtonPressed();
    }
}
