using System.Reflection;
using System.Text;

namespace MikiRhino.Plugin.UI;

internal sealed class PanelNavigationPolicy
{
    private string? _html;
    private string? _acceptedSource;
    private bool _etoPending;
    private bool _nativePending;

    // Each host LoadHtml has one permission at each layer. A website cannot grant
    // itself another permission by navigating back to about:blank or to a data URI.
    internal void BeginLoad(string html)
    {
        _html = html;
        _acceptedSource = null;
        _etoPending = _nativePending = true;
    }

    internal bool AllowEtoNavigation(string? source)
    {
        // Eto on .NET 8 cannot construct a System.Uri for a large NavigateToString data URL.
        // Its first null is only a preflight; WebView2 must still validate the original string.
        if (!_etoPending || (source is not null && !MatchesHostDocument(source))) return false;
        _etoPending = false;
        return true;
    }

    internal bool AllowNativeNavigation(string? source, bool redirected = false, bool userInitiated = false)
    {
        if (!_nativePending || redirected || userInitiated || !MatchesHostDocument(source)) return false;
        _nativePending = false;
        _acceptedSource = source;
        return true;
    }

    internal bool IsTrustedMessageSource(string? source, string? currentSource = null) =>
        _acceptedSource is not null && (currentSource is null
            ? string.Equals(source, _acceptedSource, StringComparison.Ordinal)
            : string.Equals(source, currentSource, StringComparison.Ordinal) && MatchesHostDocument(source));

    internal void MarkReady() => _etoPending = _nativePending = false;

    private bool MatchesHostDocument(string? source)
    {
        if (_html is null || source is null) return false;
        if (source == "about:blank") return true;
        if (!source.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase) || source.Length > _html.Length * 12L + 128) return false;
        var comma = source.IndexOf(',');
        if (comma < 0) return false;
        var metadata = source["data:text/html".Length..comma];
        if (metadata.Length != 0 && !metadata.StartsWith(';')) return false;
        var parameters = metadata.Split(';', StringSplitOptions.RemoveEmptyEntries);
        if (parameters.Any(value => !value.Equals("base64", StringComparison.OrdinalIgnoreCase) &&
            !value.Equals("charset=utf-8", StringComparison.OrdinalIgnoreCase))) return false;
        try
        {
            var content = source[(comma + 1)..];
            byte[] bytes;
            if (parameters.Any(value => value.Equals("base64", StringComparison.OrdinalIgnoreCase)))
            {
                if (content.Contains('%')) content = Encoding.ASCII.GetString(DecodePercentEscapes(content));
                bytes = Convert.FromBase64String(content);
            }
            else bytes = DecodePercentEscapes(content);
            return bytes.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(_html));
        }
        catch (FormatException) { return false; }
    }

    // Decode percent-encoded UTF-8 directly, with no System.Uri length limit and no
    // splitting of multibyte characters at arbitrary chunk boundaries.
    private static byte[] DecodePercentEscapes(string content)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        if (!content.Contains('%')) return bytes;
        var written = 0;
        for (var read = 0; read < bytes.Length; read++)
        {
            var value = bytes[read];
            if (value == (byte)'%')
            {
                if (read + 2 >= bytes.Length) throw new FormatException();
                var high = Hex(bytes[++read]);
                var low = Hex(bytes[++read]);
                if (high < 0 || low < 0) throw new FormatException();
                value = (byte)((high << 4) | low);
            }
            bytes[written++] = value;
        }
        return bytes[..written];
    }

    private static int Hex(byte value) => value switch
    {
        >= (byte)'0' and <= (byte)'9' => value - '0',
        >= (byte)'A' and <= (byte)'F' => value - 'A' + 10,
        >= (byte)'a' and <= (byte)'f' => value - 'a' + 10,
        _ => -1
    };
}

internal sealed class PanelBootstrapState
{
    internal bool Ready { get; private set; }
    private bool _retried;
    private bool _reopenAttempted;
    internal bool TryReopenRecovery(bool hasDocument)
    {
        if (_reopenAttempted || (!_retried && !Ready) || (Ready && hasDocument)) return false;
        _reopenAttempted = true;
        Ready = false;
        return true;
    }
    internal void PanelHidden() => _reopenAttempted = false;

    internal bool TryInitializationRetry()
    {
        if (Ready || _retried) return false;
        _retried = true;
        return true;
    }
    internal void MarkReady() => Ready = true;
}

internal static class EmbeddedPanelDocument
{
    private const string Policy = "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src data: blob:; connect-src 'none'; frame-src 'none'; object-src 'none'; base-uri 'none'; form-action 'none'\">";

    internal static string Read(Assembly assembly)
    {
        using var resource = assembly.GetManifestResourceStream("MikiRhino.Plugin.Panel.html");
        if (resource is null) throw new InvalidOperationException("The embedded panel bundle is missing.");
        return new StreamReader(resource).ReadToEnd().Replace("<head>", "<head>" + Policy, StringComparison.Ordinal);
    }
}
