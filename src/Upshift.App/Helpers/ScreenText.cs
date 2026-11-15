using Upshift.Core.Services;

namespace Upshift.App.Helpers;

/// <summary>Error text for Upshift's window: full paths become file names, and the Windows user name never shows.</summary>
public static class ScreenText
{
    public static string Clean(string text) =>
        ProblemReport.HidePaths(text, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.UserName);

    /// <summary>A folder or file path to show: the user's own folder written as %USERPROFILE%, never the user name.</summary>
    public static string FriendlyPath(string path)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (profile.Length > 0 && path.StartsWith(profile, StringComparison.OrdinalIgnoreCase)) path = "%USERPROFILE%" + path[profile.Length..];
        var name = Environment.UserName;
        return name.Length < 2 ? path : System.Text.RegularExpressions.Regex.Replace(path, System.Text.RegularExpressions.Regex.Escape(name), "%USERNAME%",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }
}
