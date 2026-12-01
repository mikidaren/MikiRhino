using System.Text.Json;

namespace MikiRhino.Host.Abstractions.Bridge;

public sealed record SetSkillEnabledRequest(string SkillId, bool Enabled) : UiToHostRequest;
public sealed record SkillsUpdatedEvent(IReadOnlyList<BridgeSkillMetadata> Skills) : HostToUiEvent;

public static partial class UiBridgeCodec
{
    private static bool SkillTogglePayload(string type, JsonElement p) => type switch
    {
        "setSkillEnabled" => Object(p, Required("skillId", v => Id(v) && v.GetString()!.Length <= 64), Required("enabled", Boolean)),
        "skillsUpdated" => Object(p, Required("skills", v => Array(v, Skill))),
        _ => false
    };
}
