using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MikiRhino.Agent.Localization;
using MikiRhino.Host.Abstractions;
using MikiRhino.Providers.Contracts;

namespace MikiRhino.Agent.Context;

public enum SceneDetailTier { Tier0, Tier1, Tier2 }

public sealed record SceneObjectDetail(
    string ObjectId, string GeometryType, IReadOnlyList<double>? BoundingBox = null,
    bool? IsValid = null, bool? IsSolid = null, double? Volume = null, IReadOnlyList<string>? ThroughOpenings = null);

public sealed record SceneDetailData(
    IReadOnlyList<string>? LayerTree = null,
    IReadOnlyList<string>? BlockDefinitions = null,
    IReadOnlyList<string>? SelectedObjects = null,
    IReadOnlyList<SceneObjectDetail>? Objects = null,
    IReadOnlyList<string>? TargetObjectIds = null);

public sealed class ModelingContextProjection
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public IReadOnlyList<ChatMessage> CompactHistory(IReadOnlyList<ChatMessage> history, string locale = "en")
    {
        var latest = new Dictionary<(string MediaType, string Base64), int>();
        var result = new ChatMessage[history.Count];
        for (var turn = history.Count - 1; turn >= 0; turn--)
        {
            var message = history[turn];
            ChatContentPart[]? changed = null;
            for (var index = message.Content.Count - 1; index >= 0; index--)
            {
                if (message.Content[index] is not ImageDataPart image) continue;
                var key = (image.MediaType, image.Base64Data);
                if (latest.TryGetValue(key, out var latestTurn))
                {
                    changed ??= message.Content.ToArray();
                    var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(image.Base64Data)))[..12];
                    changed[index] = new TextPart(AgentI18n.Text("context.duplicateViewport", locale, hash, latestTurn));
                }
                else latest.Add(key, turn + 1);
            }
            result[turn] = changed is null ? message : new ChatMessage(message.Role, Array.AsReadOnly(changed));
        }
        return Array.AsReadOnly(result);
    }

    public string ProjectScene(DocumentSnapshot snapshot, SceneDetailTier tier = SceneDetailTier.Tier0,
        SceneDetailData? details = null, string locale = "en")
    {
        if (!Enum.IsDefined(tier)) throw AgentI18n.Error("context.invalidTier", locale);
        var projection = new Dictionary<string, object?> { ["tier"] = (int)tier, ["document"] = snapshot };
        if (tier >= SceneDetailTier.Tier1)
        {
            projection["layerTree"] = details?.LayerTree?.Order(StringComparer.Ordinal).ToArray();
            projection["blockDefinitions"] = details?.BlockDefinitions?.Order(StringComparer.Ordinal).ToArray();
            projection["selectedObjects"] = details?.SelectedObjects?.Order(StringComparer.Ordinal).ToArray();
        }
        if (tier == SceneDetailTier.Tier2)
        {
            var targets = details?.TargetObjectIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            if (targets is null || targets.Length == 0) throw AgentI18n.Error("context.targetsRequired", locale);
            var objects = details?.Objects?.Where(item => targets.Contains(item.ObjectId, StringComparer.Ordinal))
                .OrderBy(item => item.ObjectId, StringComparer.Ordinal).ToArray() ?? [];
            projection["objects"] = objects;
            projection["missingObjectIds"] = targets.Where(id => !objects.Any(item => string.Equals(item.ObjectId, id, StringComparison.Ordinal))).ToArray();
        }
        return JsonSerializer.Serialize(projection, JsonOptions);
    }
}
