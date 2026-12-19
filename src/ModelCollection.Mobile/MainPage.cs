using Microsoft.AspNetCore.Components.WebView.Maui;
using ModelCollection.Mobile.Services;
using ModelCollection.Services;

namespace ModelCollection.Mobile;

/// <summary>A full-screen web view showing the shared Blazor screens, served from inside the app (no network).</summary>
public sealed class MainPage : ContentPage
{
    /// <summary>How long to wait for the first screen before showing what went wrong.</summary>
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(15);

    private readonly BlazorWebView _webView;
    private readonly Label _diagnostics;
    private readonly ScrollView _diagnosticsPanel;

    private readonly Models.FirebaseOptions _firebase;

    public MainPage(Models.FirebaseOptions firebase)
    {
        _firebase = firebase;
        BackgroundColor = SystemBars.Light;
        _webView = new BlazorWebView { HostPage = "wwwroot/index.html" };
        _webView.RootComponents.Add(new RootComponent { Selector = "#app", ComponentType = typeof(ModelCollection.App) });
        // No HeadOutlet: page titles mean nothing inside an app, and the Release build trims away
        // HeadOutlet's constructor (it's only referenced by type here), which crashed the page on load.
        _webView.BlazorWebViewInitializing += (_, _) => StartupDiagnostics.Note("web view initialising");
        _webView.BlazorWebViewInitialized += (_, e) =>
        {
            StartupDiagnostics.Note("web view initialised");
#if ANDROID
            StartupDiagnostics.Note($"WebView {Android.Webkit.WebView.CurrentWebViewPackage?.PackageName} {Android.Webkit.WebView.CurrentWebViewPackage?.VersionName}");
#endif
        };
        _webView.UrlLoading += (_, e) => StartupDiagnostics.Note($"url {e.Url}");

        _diagnostics = new Label { FontSize = 12, TextColor = Colors.Black, LineBreakMode = LineBreakMode.CharacterWrap };
        _diagnosticsPanel = new ScrollView
        {
            IsVisible = false,
            BackgroundColor = Color.FromArgb("#fff8e1"),
            Padding = new Thickness(12),
            Content = new VerticalStackLayout
            {
                Spacing = 8,
                Children =
                {
                    new Label { Text = "Something went wrong in Model Cars", FontSize = 18, FontAttributes = FontAttributes.Bold, TextColor = Colors.Black },
                    new Label { Text = "Please take a screenshot of this and send it to Chris. Your cars are safe.", FontSize = 14, TextColor = Colors.Black },
                    new Button { Text = "Close", HorizontalOptions = LayoutOptions.Start, Command = new Command(HideDiagnostics) },
                    _diagnostics,
                },
            },
        };

        var grid = new Grid { RowDefinitions = { new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) } };
        grid.Add(_webView, 0, 0);
        grid.Add(_diagnosticsPanel, 0, 1);
        Content = grid;

        // Show any error as it happens (Blazor's own error bar only says "An unhandled error has occurred").
        StartupDiagnostics.ErrorRecorded += () => MainThread.BeginInvokeOnMainThread(ShowDiagnostics);
        StartupProbe.Rendered += () => StartupDiagnostics.Note("first screen drawn");
        Dispatcher.StartTimer(StallTimeout, () =>
        {
            if (!StartupProbe.HasRendered)
            {
                StartupDiagnostics.Note($"no screen after {StallTimeout.TotalSeconds:0}s");
                ShowDiagnostics();
            }

            return false;
        });
    }

    private void HideDiagnostics() => _diagnosticsPanel.IsVisible = false;

    private void ShowDiagnostics()
    {
        _diagnostics.Text =
            $"Version {Microsoft.Maui.ApplicationModel.AppInfo.Current.VersionString} ({Microsoft.Maui.ApplicationModel.AppInfo.Current.BuildString}), Android {DeviceInfo.Current.VersionString}, " +
            $"{DeviceInfo.Current.Manufacturer} {DeviceInfo.Current.Model}\n" +
            $"Cloud sync set up: {(_firebase.IsConfigured ? "yes" : "no")}, Google sign-in set up: {(string.IsNullOrWhiteSpace(_firebase.GoogleWebClientId) ? "no" : "yes")}\n\n" +
            StartupDiagnostics.Report();
        _diagnosticsPanel.MaximumHeightRequest = Height > 0 ? Height * 0.6 : 500;
        _diagnosticsPanel.IsVisible = true;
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
