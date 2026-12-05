using System.Globalization;
using System.Text.RegularExpressions;

namespace Zalt.Services;

public static class SiteListService
{
    public static string? NormalizeDomain(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;

        var value = input.Trim().ToLowerInvariant();

        if (value.Contains("://"))
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)) return null;
            value = uri.Host;
        }

        value = value.Split('/', '?', '#')[0].Trim().TrimEnd('.');
        if (value.Length == 0) return null;

        try
        {
            value = new IdnMapping().GetAscii(value);
        }
        catch
        {
            return null;
        }

        return Regex.IsMatch(value, @"^\^?(\*\.)?[a-z0-9]([a-z0-9\-\.]*[a-z0-9])?$")
            ? value
            : null;
    }
}
