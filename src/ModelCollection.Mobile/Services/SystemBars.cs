using ModelCollection.Services;
#if ANDROID
using AndroidX.Core.View;
using Microsoft.Maui.Platform;
#endif

namespace ModelCollection.Mobile.Services;

/// <summary>Colours the phone's status and navigation bars to match the app's light or dark theme.</summary>
public sealed class SystemBars : ISystemBars
{
    public static readonly Color Light = Colors.White;
    public static readonly Color Dark = Color.FromArgb("#1c1f24");

    public void Apply(bool isDark) => MainThread.BeginInvokeOnMainThread(() =>
    {
        var color = isDark ? Dark : Light;

        // Behind the status bar on phones that draw the app edge to edge (Android 15+).
        if (Application.Current?.Windows.FirstOrDefault()?.Page is { } page)
        {
            page.BackgroundColor = color;
        }

#if ANDROID
        if (Platform.CurrentActivity?.Window is not { } window || window.DecorView is not { } decor)
        {
            return;
        }

        // Shows behind the status and navigation bars on Android 15+ (the app is padded clear of them).
        decor.SetBackgroundColor(color.ToPlatform());
#pragma warning disable CA1422 // Ignored on Android 15+, where the window background above shows through instead.
        window.SetStatusBarColor(color.ToPlatform());
        window.SetNavigationBarColor(color.ToPlatform());
#pragma warning restore CA1422
        if (WindowCompat.GetInsetsController(window, decor) is { } controller)
        {
            controller.AppearanceLightStatusBars = !isDark;
            controller.AppearanceLightNavigationBars = !isDark;
        }
#endif
    });
}
