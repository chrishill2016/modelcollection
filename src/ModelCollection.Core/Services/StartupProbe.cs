namespace ModelCollection.Services;

/// <summary>Lets the host app know the first screen has drawn (the phone app uses it to spot a stalled start).</summary>
public static class StartupProbe
{
    public static bool HasRendered { get; private set; }

    public static event Action? Rendered;

    public static void MarkRendered()
    {
        if (HasRendered)
        {
            return;
        }

        HasRendered = true;
        Rendered?.Invoke();
    }
}
