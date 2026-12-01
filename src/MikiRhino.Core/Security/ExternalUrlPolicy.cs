using MikiRhino.Core.Configuration;
using MikiRhino.Core.Localization;

namespace MikiRhino.Core.Security;

/// <summary>Only shipped provider consoles and the Magpie setup guide may be opened by WebView commands.</summary>
public static class ExternalUrlPolicy
{
    public const string MagpieSetupUrl = "https://github.com/mikidaren/Magpie-Rhino";

    public static bool IsAllowed(string? value) => value is not null && value.Length <= 2048 &&
        !value.Any(char.IsControl) && Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0 &&
        (value == MagpieSetupUrl || ProviderPresets.All.Any(p => !string.IsNullOrEmpty(p.DocsUrl) && p.DocsUrl == value));

    public static Uri Validate(string value) => IsAllowed(value) ? new Uri(value) : throw I18nCatalog.Error("auth.externalUrlDenied");
}
