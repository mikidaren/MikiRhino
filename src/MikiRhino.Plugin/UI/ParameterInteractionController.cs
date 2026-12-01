using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MikiRhino.Host.Abstractions;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.Plugin.Host;
using MikiRhino.Skills.Catalog;
using MikiRhino.Skills.Model;
using MikiRhino.Tools.Grasshopper.Models;
using Rhino;

namespace MikiRhino.Plugin.UI;

/// <summary>Ephemeral capabilities issued from successful native tool results, never from model/UI supplied target IDs.</summary>
internal sealed class ParameterInteractionController(RhinoCadHost host, RhinoPreviewConduit preview,
    InProcessCadTools tools, SkillCatalog skills, string locale)
{
    private sealed record Target(ParameterControlsEvent Card, string Revision, string? GhRevision,
        SkillDefinition? Skill, JsonElement Arguments, string? ScriptHash, IReadOnlyList<Guid> OutputIds);
    private readonly ParameterCardRegistry _registry = new();
    private readonly Dictionary<string, Target> _targets = new(StringComparer.Ordinal);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { Converters = { new JsonStringEnumConverter() } };

    internal void Clear() { _registry.Clear(); _targets.Clear(); }

    internal ParameterControlsEvent? ObserveWorkbench(GrasshopperToolsAdapter.WorkbenchSnapshot snapshot)
    {
        host.BoundDocument();
        var controls = GhControls(snapshot.Graph);
        return ParameterCardRegistry.ValidControls(controls) && snapshot.Graph.RuntimeId is { } runtime
            ? Issue(snapshot.Graph.DocumentName, "Grasshopper", runtime, controls, null, default, null, [], snapshot.Revision) : null;
    }

    internal ParameterControlsEvent? Observe(string name, JsonElement args, ToolCallResult result)
    {
        host.BoundDocument();
        if (!result.Success) return null;
        var description = skills.ToToolDescriptions(locale).FirstOrDefault(item => item.Name == name);
        var skill = description is null ? null : skills.Skills.Single(item => item.Id == description.SkillId);
        if (name is not ("gh_inspect_graph" or "gh_set_parameters" or "gh_build_graph" or "gh_patch_graph") && skill?.ExecutionMode is not (SkillExecutionMode.Python or SkillExecutionMode.Grasshopper)) return null;
        using var content = JsonDocument.Parse(result.ContentText);
        if (skill?.ExecutionMode == SkillExecutionMode.Python)
        {
            // Replace only a successful additive output set; arbitrary destructive scripts need a fresh modeling turn.
            if (!skill.ReadOnly && (result.CreatedIds is not { Count: > 0 } || result.ModifiedIds is { Count: > 0 } || result.DeletedIds is { Count: > 0 })) return null;
            if (!content.RootElement.TryGetProperty("scriptHash", out var hash) || hash.ValueKind != JsonValueKind.String) return null;
            var controls = PythonParameterControls.Create(skill.Parameters, args);
            if (!ParameterCardRegistry.ValidControls(controls)) return null;
            return Issue(locale == "zh-CN" && !string.IsNullOrWhiteSpace(skill.NameZh) ? skill.NameZh : skill.Name, "PythonSkill", skill.Id, controls,
                skill, args.Clone(), hash.GetString(), result.CreatedIds?.ToArray() ?? [], null);
        }
        var graphJson = content.RootElement.TryGetProperty("graph", out var value) ? value : content.RootElement;
        if (graphJson.ValueKind != JsonValueKind.Object) return null;
        var graph = graphJson.Deserialize<GhGraphSnapshot>(Json);
        if (graph?.RuntimeId is null || !graph.RuntimeDiagnosticsAvailable) return null; // File inspection is not a live target.
        var snapshot = new GrasshopperToolsAdapter(host, locale).ReadParameterControlsSnapshot(graph.RuntimeId);
        var controlsGh = GhControls(snapshot.Graph);
        if (!ParameterCardRegistry.ValidControls(controlsGh)) return null;
        return Issue(snapshot.Graph.DocumentName, "Grasshopper", graph.RuntimeId, controlsGh, null, default, null, [], snapshot.Revision);
    }

    private ParameterControlsEvent Issue(string title, string kind, string id, IReadOnlyList<ParameterControlItem> controls,
        SkillDefinition? skill, JsonElement args, string? scriptHash, IReadOnlyList<Guid> outputs, string? ghRevision)
    {
        var revision = Revision(ghRevision, scriptHash);
        if (string.IsNullOrWhiteSpace(title)) title = kind == "Grasshopper" ? "Grasshopper" : id;
        var card = _registry.Issue(host.DocumentSerial, revision, title.Length > 256 ? title[..256] : title, kind, id, controls);
        if (_targets.Count >= 16) _targets.Remove(_targets.Keys.First());
        _targets.Add(card.CardId, new(card, revision, ghRevision, skill, args, scriptHash, outputs));
        return card;
    }

    internal ParameterControlsEvent Require(ApplyParametersRequest request)
    {
        host.BoundDocument(); host.RequirePreviewUnchanged();
        if (!_targets.TryGetValue(request.CardId, out var target)) throw PluginI18n.Error("panel.parametersStale", locale);
        var ghRevision = target.GhRevision is null ? null : new GrasshopperToolsAdapter(host, locale).ParameterRevision();
        var scriptHash = target.Skill is null ? null : Hash(Dispatch(target.Skill).ReadScript(locale));
        return _registry.Require(request, host.DocumentSerial, Revision(ghRevision, scriptHash));
    }

    internal async Task<(ToolCallResult Result, ParameterControlsEvent? Card)> ApplyAsync(ApplyParametersRequest request, CancellationToken token)
    {
        var target = await UiThread.Run(() => { Require(request); return _targets[request.CardId]; }).ConfigureAwait(false);
        ToolCallResult result;
        if (target.Skill is { } skill)
        {
            var arguments = target.Arguments.EnumerateObject().ToDictionary(property => property.Name, property => property.Value.Clone(), StringComparer.Ordinal);
            foreach (var (key, value) in request.Values) arguments[key] = JsonSerializer.SerializeToElement(value);
            var json = JsonSerializer.SerializeToElement(arguments);
            if (!ToolArgumentValidator.IsValid(json, skill.Parameters)) throw PluginI18n.Error("panel.parametersStale", locale);
            result = await tools.InvokePythonSkillAsync(Dispatch(skill), json, new(host.DocumentSerial, token),
                previewOnly: !request.Commit, replacementIds: target.OutputIds, expectedScriptHash: target.ScriptHash).ConfigureAwait(false);
        }
        else
        {
            var args = JsonSerializer.SerializeToElement(new { ghDocumentId = target.Card.TargetId,
                patches = request.Values.Select(pair => new { target = pair.Key, value = target.Card.Controls.Single(control => control.Name == pair.Key).Kind == "toggle"
                    ? JsonSerializer.SerializeToElement(pair.Value == 1) : JsonSerializer.SerializeToElement(pair.Value) }).ToArray(), clamp = false });
            result = await UiThread.Run(() =>
            {
                Require(request); token.ThrowIfCancellationRequested();
                return new GrasshopperToolsAdapter(host, locale).Invoke("gh_set_parameters", args, token,
                    previewOnly: !request.Commit, preview: preview, expectedRevision: target.GhRevision);
            }).ConfigureAwait(false);
        }
        if (!result.Success || !request.Commit) return (result, null);
        try
        {
            return await UiThread.Run(() =>
            {
                Clear(); preview.Clear();
                var controls = target.Card.Controls.Select(control => control with { Value = request.Values[control.Name] }).ToArray();
                string? ghRevision = null;
                if (target.GhRevision is not null)
                {
                    var current = new GrasshopperToolsAdapter(host, locale).ReadParameterControlsSnapshot(target.Card.TargetId);
                    controls = GhControls(current.Graph); ghRevision = current.Revision;
                }
                var args = target.Skill is null ? default : JsonSerializer.SerializeToElement(target.Arguments.EnumerateObject()
                    .ToDictionary(property => property.Name, property => request.Values.TryGetValue(property.Name, out var value)
                        ? JsonSerializer.SerializeToElement(value) : property.Value.Clone(), StringComparer.Ordinal));
                var card = Issue(target.Card.Title, target.Card.TargetKind, target.Card.TargetId, controls, target.Skill, args,
                    target.ScriptHash, result.CreatedIds?.ToArray() ?? [], ghRevision);
                return (result, (ParameterControlsEvent?)card);
            }).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Preserve the completed native receipt if the optional replacement card cannot be projected.
            return (result, null);
        }
    }

    private string Revision(string? ghRevision, string? scriptHash) => Hash(DocumentRevision(host.BoundDocument()) + "\n" + ghRevision + "\n" + scriptHash);
    internal static string DocumentRevision(RhinoDoc doc) =>
        Hash(JsonSerializer.Serialize(SyncSceneSnapshot.Capture(doc, CancellationToken.None), Json));
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    private static PythonSkillDispatch Dispatch(SkillDefinition skill) => new(skill.RootDirectory, skill.EntryScript!, skill.ResolvedEntryScriptPath!, skill.ReadOnly);

    private static ParameterControlItem[] GhControls(GhGraphSnapshot graph) => graph.Parameters
        .Where(control => control.Kind is GhParameterKind.Slider or GhParameterKind.BooleanToggle && !control.Locked && !control.HasSources && !control.HasExpression)
        .Select(GhControl).Where(control => control is not null).Cast<ParameterControlItem>().Take(32).ToArray();
    private static ParameterControlItem? GhControl(GhParameterControl control)
    {
        if (control.Kind == GhParameterKind.BooleanToggle)
            return control.CurrentValue.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? new(control.InstanceGuid.ToString("D"), string.IsNullOrWhiteSpace(control.NickName) ? control.InstanceGuid.ToString("D") : control.NickName,
                    0, 1, 1, control.CurrentValue.GetBoolean() ? 1 : 0, Kind: "toggle") : null;
        if (control.Min is null || control.Max is null || control.Decimals is not (>= 0 and <= 12) || !control.CurrentValue.TryGetDouble(out var value)) return null;
        var min = (double)control.Min.Value; var max = (double)control.Max.Value;
        var step = control.Accuracy == GhSliderAccuracy.Float ? Math.Pow(10, -control.Decimals.Value)
            : control.Accuracy is GhSliderAccuracy.Even or GhSliderAccuracy.Odd ? 2 : 1;
        if (control.Accuracy is GhSliderAccuracy.Even or GhSliderAccuracy.Odd)
        {
            var parity = control.Accuracy == GhSliderAccuracy.Odd ? 1 : 0;
            min = Math.Ceiling((min - parity) / 2) * 2 + parity;
            max = Math.Floor((max - parity) / 2) * 2 + parity;
        }
        var item = new ParameterControlItem(control.InstanceGuid.ToString("D"), string.IsNullOrWhiteSpace(control.NickName)
            ? control.InstanceGuid.ToString("D") : control.NickName, min, max, step, value);
        return ParameterCardRegistry.ValidControls([item]) ? item : null;
    }
}

internal sealed class ParameterObservingToolRegistry(IToolRegistry inner,
    Func<string, JsonElement, ToolCallResult, uint, Task> observe) : IToolRegistry
{
    public IReadOnlyList<ToolDescriptor> ListTools() => inner.ListTools();
    public async Task<ToolCallResult> InvokeAsync(string name, JsonElement arguments, ToolExecutionContext context)
    {
        var result = await inner.InvokeAsync(name, arguments, context).ConfigureAwait(false);
        if (result.Success) await observe(name, arguments, result, context.DocumentSerial).ConfigureAwait(false);
        return result;
    }
}
