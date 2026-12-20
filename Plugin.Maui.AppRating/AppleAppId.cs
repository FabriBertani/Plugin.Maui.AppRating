namespace Plugin.Maui.AppRating;

internal static class AppleAppId
{
    internal static bool TryNormalize(string? applicationId, out string normalizedId)
    {
        normalizedId = string.Empty;

        if (string.IsNullOrWhiteSpace(applicationId))
            return false;

        var id = applicationId.Trim();

        if (id.StartsWith("id", StringComparison.OrdinalIgnoreCase) && id.Length > 2 && id[2..].All(char.IsDigit))
        {
            id = id[2..];
        }

        if (id.Length == 0 || id.Any(static c => !char.IsDigit(c)))
            return false;

        normalizedId = id;

        return true;
    }

    internal static string IosReviewUrl(string normalizedId) => $"itms-apps://itunes.apple.com/app/id{normalizedId}?action=write-review";

    internal static string MacReviewUrl(string normalizedId) => $"macappstore://apps.apple.com/app/id{normalizedId}?action=write-review";

    internal static string HttpsReviewUrl(string normalizedId) => $"https://apps.apple.com/app/id{normalizedId}?action=write-review";
}