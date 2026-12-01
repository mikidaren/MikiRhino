using System.Text.Json;
using System.Text.Json.Serialization;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Localization;

namespace MikiRhino.Host.Abstractions.Bridge;

public sealed record TestConnectionRequest(string ProviderKind, string BaseUrl, string ModelId, string? ApiKey = null) : UiToHostRequest
{
    public override string ToString() => nameof(TestConnectionRequest) + " { Settings = [REDACTED] }";
}
public sealed record ConnectionTestedEvent(bool Ok, int LatencyMs, int ModelCount, string Message, IReadOnlyList<BridgeModelDescriptor>? Models = null) : HostToUiEvent
{
    public static string LocalizedMessage(bool ok, string locale) => I18nCatalog.Get(ok ? "provider.connectionOk" : "provider.connectionFailed", locale);
}
public sealed record UpdateConstraintsRequest(string DocumentId, IReadOnlyList<DesignConstraint> Constraints, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ReplaceUnreadable = false) : UiToHostRequest;
public sealed record ConstraintsUpdatedEvent(string DocumentId, IReadOnlyList<DesignConstraint> Constraints, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ConstraintsUnavailable = false) : HostToUiEvent;

public static partial class UiBridgeCodec
{
    private static bool ConstraintList(JsonElement value)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        return value.ValueKind == JsonValueKind.Array && value.GetArrayLength() <= DesignConstraint.MaximumCount &&
            value.EnumerateArray().All(item => Object(item, Required("id", v => Text(v) && DesignConstraint.ValidId(v.GetString()) && ids.Add(v.GetString()!)),
                Required("label", v => Text(v) && DesignConstraint.ValidText(v.GetString())),
                Required("ruleText", v => Text(v) && DesignConstraint.ValidText(v.GetString())),
                Optional("enabled", Boolean), Optional("status", v => Choice(v, "Unknown", "Pass", "Fail"))));
    }

    private static bool OnboardingPayload(string type, JsonElement p) => type switch
    {
        "testConnection" => Object(p, Required("providerKind", v => Choice(v, "OpenAiCompatible", "Anthropic", "Gemini", "MagpieGateway")),
            Required("baseUrl", v => NonEmptyText(v) && BoundedText(v, 2048)), Required("modelId", v => BoundedText(v, 256)),
            Optional("apiKey", v => BoundedText(v, 4096))),
        "connectionTested" => Object(p, Required("ok", Boolean), Required("latencyMs", Count), Required("modelCount", Count),
            Required("message", v => BoundedText(v, 256)), Optional("models", v => Array(v, Model) && v.GetArrayLength() <= 4096)) &&
            new[] { "en", "zh-CN" }.Any(locale => p.GetProperty("message").GetString() == ConnectionTestedEvent.LocalizedMessage(p.GetProperty("ok").GetBoolean(), locale)),
        "updateConstraints" => Object(p, Required("documentId", Id), Required("constraints", ConstraintList), Optional("replaceUnreadable", Boolean)),
        _ => Object(p, Required("documentId", Id), Required("constraints", ConstraintList), Optional("constraintsUnavailable", Boolean))
    };
}
