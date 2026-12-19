using System.Text.RegularExpressions;

namespace ModelCollection.Tests.Native;

/// <summary>
/// The phone app's start page must leave starting Blazor to MAUI. If the page starts it first (autostart, or
/// its own Blazor.start()), the request for the first screen is lost and the app never gets past loading.
/// </summary>
public class MobileHostPageTests
{
    private static string HostPage()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ModelCollection.slnx")))
        {
            dir = dir.Parent;
        }

        return File.ReadAllText(Path.Combine(dir!.FullName, "src", "ModelCollection.Mobile", "wwwroot", "index.html"));
    }

    private static string WithoutComments(string html) =>
        Regex.Replace(Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline), @"//[^\n]*", "");

    [Fact]
    public void Loads_blazor_without_starting_it()
    {
        var tag = Regex.Match(HostPage(), "<script[^>]*_framework/blazor\\.webview\\.js[^>]*>");

        Assert.True(tag.Success, "index.html must load _framework/blazor.webview.js");
        Assert.Contains("autostart=\"false\"", tag.Value);
    }

    [Fact]
    public void Never_calls_Blazor_start_itself() =>
        Assert.DoesNotContain("Blazor.start(", WithoutComments(HostPage()));

    private static string RepoFile(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ModelCollection.slnx")))
        {
            dir = dir.Parent;
        }

        return File.ReadAllText(Path.Combine([dir!.FullName, .. parts]));
    }

    [Fact]
    public void Release_build_keeps_blazor_component_constructors()
    {
        // Trimming once removed HeadOutlet's constructor and the page crashed with CtorNotLocated.
        var project = RepoFile("src", "ModelCollection.Mobile", "ModelCollection.Mobile.csproj");

        foreach (var assembly in new[] { "Microsoft.AspNetCore.Components", "Microsoft.AspNetCore.Components.Web", "MudBlazor" })
        {
            Assert.Contains($"<TrimmerRootAssembly Include=\"{assembly}\" />", project);
        }
    }
}
