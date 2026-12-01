using System.Text.RegularExpressions;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Localization;

namespace MikiRhino.Core.Security;

/// <summary>Discovery never probes a remote host, numeric alias or wider 127/8 address.</summary>
public static partial class LocalBridgeEndpoint
{
    public static Uri Validate(string value)
    {
        var uri = EndpointValidator.ValidateAndNormalize(ProviderKind.MagpieGateway, value, true);
        if (!LiteralLoopback().IsMatch(value.Trim())) throw I18nCatalog.Error("endpoint.invalid");
        return uri;
    }

    [GeneratedRegex(@"\Ahttps?://(?:127\.0\.0\.1|localhost|\[::1\])(?::[0-9]{1,5})?(?:/[^?#]*)?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LiteralLoopback();
}
