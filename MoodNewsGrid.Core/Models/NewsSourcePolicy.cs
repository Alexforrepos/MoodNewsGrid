namespace MoodNewsGrid.Core.Models;

public static class NewsSourcePolicy
{
    public static bool TryGetHttpUrl(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value) || value.Length > 2000 ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("https" or "http") || string.IsNullOrWhiteSpace(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo))
            return false;
        normalized = new UriBuilder(uri) { Fragment = string.Empty }.Uri.AbsoluteUri;
        return normalized.Length <= 2000;
    }
}
