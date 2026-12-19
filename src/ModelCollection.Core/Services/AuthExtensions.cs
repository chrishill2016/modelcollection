using MudBlazor;

namespace ModelCollection.Services;

public static class AuthExtensions
{
    /// <summary>Signs in, showing a message rather than crashing the page if it fails (e.g. no signal).</summary>
    public static async Task SignInOrShowErrorAsync(this IAuthService auth, ISnackbar snackbar)
    {
        try
        {
            await auth.SignInAsync();
        }
        catch (Exception ex)
        {
            snackbar.Add($"Couldn't sign in: {ex.Message}", Severity.Error);
        }
    }
}
