using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MikiRhino.Tools.Grasshopper.Models;
using MikiRhino.Tools.Grasshopper.Serialization;

namespace MikiRhino.Plugin.Host;

internal sealed record GrasshopperScriptRevision(Guid ComponentId, string SourceHash);
internal sealed record GrasshopperPersistentRevision(Guid ComponentId, string StateHash);

/// <summary>Hashes supported persistent inputs, not transient solution diagnostics or geometric caches.</summary>
internal static class GrasshopperParameterRevision
{
    internal static string Create(GhGraphSnapshot graph, IEnumerable<GrasshopperScriptRevision> scripts, string locale,
        IEnumerable<GrasshopperPersistentRevision>? persistent = null)
    {
        var inputs = new
        {
            graph.DocumentId, graph.RuntimeId, graph.DefinitionPath,
            components = graph.Components.OrderBy(item => item.InstanceGuid).Select(item => new
            {
                item.InstanceGuid, item.TypeGuid, item.Name, item.NickName, item.Locked, item.X, item.Y, item.StageId, item.StageTitle, item.UpstreamNodeIds
            }),
            wires = graph.Wires.OrderBy(item => item.TargetParameterGuid).ThenBy(item => item.SourceParameterGuid),
            parameters = graph.Parameters.OrderBy(item => item.InstanceGuid),
            scripts = scripts.OrderBy(item => item.ComponentId),
            persistent = (persistent ?? []).OrderBy(item => item.ComponentId)
        };
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            GhOutputBudget.Serialize(inputs, new JsonSerializerOptions(JsonSerializerDefaults.Web), locale)))).ToLowerInvariant();
    }
}
