using System.Text.Json;
using Microsoft.Extensions.Logging;
using ModelCollection.Features.Collection;
using ModelCollection.Mobile.Services;
using ModelCollection.Models;
using ModelCollection.Native.Firebase;
using ModelCollection.Native.Storage;
using ModelCollection.Services;
using MudBlazor;
using MudBlazor.Services;

namespace ModelCollection.Mobile;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        StartupDiagnostics.HookUnhandledErrors();
        StartupDiagnostics.Note("app starting");
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts => { });

        builder.Services.AddMauiBlazorWebView();
        builder.Logging.AddProvider(new DiagnosticsLoggerProvider());
#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        builder.Services.AddMudServices(config =>
        {
            config.SnackbarConfiguration.PositionClass = Defaults.Classes.Position.BottomCenter;
            config.SnackbarConfiguration.VisibleStateDuration = 5000;
        });

        var firebaseOptions = ReadFirebaseOptions();
        builder.Services.AddSingleton(firebaseOptions);
        builder.Services.AddSingleton(TimeProvider.System);

        // One HttpClient for Firebase; each request sets its own short time limit (see FirebaseHttp).
        builder.Services.AddSingleton(_ => new HttpClient { Timeout = Timeout.InfiniteTimeSpan });

        // Phone-only pieces: SQLite on the phone, native sign-in, camera and network status.
        builder.Services.AddSingleton<IIndexedDb>(_ => new SqliteIndexedDb(Path.Combine(FileSystem.AppDataDirectory, "model-collection.db")));
        builder.Services.AddSingleton<IConnectivityService, MauiConnectivityService>();
        builder.Services.AddSingleton<ISecureSettings, MauiSecureSettings>();
#if ANDROID
        builder.Services.AddSingleton<IGoogleSignIn, GoogleSignIn>();
#endif
        builder.Services.AddSingleton<INativePhotoPicker, MauiPhotoPicker>();
        builder.Services.AddSingleton<IUpdateService, NoUpdateService>();
        builder.Services.AddSingleton<ISystemBars, SystemBars>();
        builder.Services.AddSingleton<FirebaseRestAuthService>();
        builder.Services.AddSingleton<IAuthService>(sp => sp.GetRequiredService<FirebaseRestAuthService>());
        builder.Services.AddSingleton<IFirebaseTokenSource>(sp => sp.GetRequiredService<FirebaseRestAuthService>());
        builder.Services.AddSingleton<IRemoteStore, FirestoreRestRemoteStore>();

        // Shared with the web app.
        builder.Services.AddSingleton<BrowserInterop>();
        builder.Services.AddSingleton<ILocalStore, LocalStore>();
        builder.Services.AddSingleton<ICollectionService, CollectionService>();
        builder.Services.AddSingleton<ISyncService, SyncService>();
        builder.Services.AddSingleton<IPhotoService, PhotoService>();
        builder.Services.AddSingleton<IBackupService, BackupService>();
        // Per web view: it follows the page's own navigation.
        builder.Services.AddScoped<AppNavigation>();
        builder.Services.AddSingleton<ThemeService>();
        builder.Services.AddSingleton<IThemeService>(sp => sp.GetRequiredService<ThemeService>());
        builder.Services.AddSingleton<CollectionViewState>();

        var app = builder.Build();

        // Load the saved theme before the first screen draws, so it never starts in the wrong theme.
        try
        {
            Task.Run(() => app.Services.GetRequiredService<ThemeService>().InitializeAsync()).GetAwaiter().GetResult();
            StartupDiagnostics.Note("database opened");
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Error("startup", ex, "Couldn't open the database.");
        }

        return app;
    }

    /// <summary>Reads the Firebase config that CI embeds from the repository variables.</summary>
    private static FirebaseOptions ReadFirebaseOptions()
    {
        using var stream = typeof(MauiProgram).Assembly.GetManifestResourceStream("appsettings.json");
        if (stream is null)
        {
            return new FirebaseOptions();
        }

        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.TryGetProperty("Firebase", out var firebase)
            ? firebase.Deserialize<FirebaseOptions>() ?? new FirebaseOptions()
            : new FirebaseOptions();
    }
}
