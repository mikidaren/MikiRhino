using System.Net;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Localization;

namespace MikiRhino.Core.Security;

public static class EndpointValidator
{
    public static Uri ValidateAndNormalize(ProviderKind kind, string rawBaseUrl, bool allowMissingKeyForLoopback)
    {
        if (!Enum.IsDefined(kind) || string.IsNullOrWhiteSpace(rawBaseUrl) ||
            rawBaseUrl.Any(char.IsControl) || rawBaseUrl.Contains('\\') ||
            !Uri.TryCreate(rawBaseUrl.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) || string.IsNullOrEmpty(uri.Host))
            throw I18nCatalog.Error("endpoint.invalid");
        var raw = rawBaseUrl.Trim();
        var authority = raw[(raw.IndexOf("://", StringComparison.Ordinal) + 3)..].Split('/')[0];
        if (authority.Contains('@') || uri.UserInfo.Length != 0 || raw.Contains('?') || raw.Contains('#'))
            throw I18nCatalog.Error("endpoint.credentialsNotAllowed");
        if (uri.Scheme == Uri.UriSchemeHttp && !IsLoopback(uri))
            throw I18nCatalog.Error("endpoint.httpsRequired");
        if (kind is ProviderKind.OpenAiCompatible or ProviderKind.MagpieGateway && uri.AbsolutePath == "/")
            return new UriBuilder(uri) { Path = "/v1" }.Uri;
        return uri;
    }

    public static bool IsLoopback(Uri uri) => uri.IsAbsoluteUri &&
        (uri.IdnHost.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
         IPAddress.TryParse(uri.IdnHost.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip));

    public static string RedactForDiagnostics(ProviderEndpointConfig config) =>
        $"{config.Kind} {config.BaseUri.GetLeftPart(UriPartial.Authority)}";
}
