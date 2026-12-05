using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace Zalt.Services;

public static class UpdateService
{
    public sealed record UpdateInfo(Version Version, string Tag, string Url);

    public static Version CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);

    public static string CurrentVersionText
    {
        get
        {
            var v = CurrentVersion;
            return $"{v.Major}.{v.Minor}.{Math.Max(v.Build, 0)}";
        }
    }

    public static async Task<UpdateInfo?> CheckAsync(CancellationToken ct = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Zalt/" + CurrentVersionText);

        var json = await http.GetStringAsync(
            "https://api.github.com/repos/texxit710-maker/Zalt/releases/latest", ct);

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var tag = root.GetProperty("tag_name").GetString()?.Trim() ?? "";
        var url = root.GetProperty("html_url").GetString() ?? "";
        var versionText = tag.TrimStart('v', 'V');

        if (!Version.TryParse(versionText, out var remote)) return null;

        return Normalize(remote) > Normalize(CurrentVersion)
            ? new UpdateInfo(remote, tag, url)
            : null;
    }

    private static Version Normalize(Version version) =>
        new(version.Major, version.Minor, Math.Max(version.Build, 0));
}
