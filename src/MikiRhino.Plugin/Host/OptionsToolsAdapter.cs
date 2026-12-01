using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using MikiRhino.Host.Abstractions;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.Plugin.UI;
using MikiRhino.Tools.Options;
using MikiRhino.Tools.Options.Engines;
using MikiRhino.Tools.Options.Localization;
using MikiRhino.Tools.Options.Models;
using Rhino.DocObjects;

namespace MikiRhino.Plugin.Host;

/// <summary>Bound synchronous native operations. Preview geometry exists only as conduit-owned duplicates.</summary>
internal sealed class OptionsToolsAdapter(RhinoCadHost host, RhinoPreviewConduit preview, string locale)
{
    private sealed record Candidate(string Code, string Title, string Summary, DesignOptionMetrics Metrics,
        DesignOptionSourceKind SourceKind, string TargetId, string? ThumbnailDataUrl = null,
        IReadOnlyDictionary<string, double>? ParameterValues = null, IReadOnlyList<string>? PreviewObjectIds = null);
    private sealed record Presentation(string Title, IReadOnlyList<Candidate> Options);
    private readonly DesignOptionStore _store = new(locale);
    private readonly DesignOptionPreviewOwnership _ownership = new();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }, MaxDepth = 16 };
    internal event Action<DesignOptionSetPayload>? Updated;

    internal ToolCallResult Invoke(string name, JsonElement arguments, CancellationToken token)
    {
        host.BoundDocument(); token.ThrowIfCancellationRequested();
        if (!DesignOptionContract.UniqueProperties(arguments)) throw Error("options.invalid");
        if (name == "options_present") return Present(arguments, token);
        var schema = OptionsToolDefinitions.ForLocale(locale).Single(x => x.Name == name).Parameters;
        if (!ToolArgumentValidator.IsValid(arguments, schema)) throw Error("options.invalid");
        var setId = arguments.GetProperty("setId").GetString()!;
        if (_store.Get(setId).IsResolved) throw Error("options.resolved");
        if (name == "options_discard")
        {
            // If native redraw fails after release, leave the capability pending so discard can be retried.
            preview.Clear(); _store.Discard(setId); _ownership.Clear(); return Publish(setId);
        }
        var optionId = arguments.GetProperty("optionId").GetString()!;
        var binding = CurrentBinding(setId);
        var commit = name == "options_commit";
        if (!commit && name != "options_preview") throw Error("options.invalid");
        if (commit) { _store.Require(setId, optionId, binding, true); RequireOwnedPreview(setId, optionId); }
        var result = DesignOptionOperation.Execute(_store, setId, optionId, binding, commit, option =>
        {
            host.RequirePreviewUnchanged();
            if (option.SourceKind == DesignOptionSourceKind.GrasshopperParameters)
            {
                var args = JsonSerializer.SerializeToElement(new { ghDocumentId = option.TargetId,
                    patches = option.ParameterValues!.Select(x => new { target = x.Key, value = x.Value }).ToArray(), clamp = false });
                // GH owns its atomic Rhino transaction; nesting another UndoRecord would break rollback.
                var applied = new GrasshopperToolsAdapter(host, locale).Invoke("gh_set_parameters", args, token,
                    previewOnly: !commit, preview: preview, expectedRevision: binding.GrasshopperRevision);
                if (applied.Success && !commit) _store.Require(setId, optionId, CurrentBinding(setId));
                return applied;
            }
            var objects = option.PreviewObjectIds!.Select(x => host.FindObject(Guid.Parse(x))).ToArray();
            if (!commit)
            {
                token.ThrowIfCancellationRequested();
                preview.SetPreview(objects.Select(x => new PreviewItem(x.Id, PreviewKind.Add, x.Geometry)));
                return new(true, "{}");
            }
            return CommitGeometry(setId, option, objects, token);
        }, token);
        if (!result.Success) return result;
        if (!commit) _ownership.Capture(setId, optionId, preview.GeometryRevision);
        if (commit)
        {
            _ownership.Clear();
            try { preview.Clear(); }
            catch (Exception) { result = DesignOptionCommitBatch.FinalizationWarning(result, locale); }
        }
        return Publish(setId, result);
    }

    internal DesignOptionSetPayload Require(string setId, string? optionId, bool commit = false)
    {
        host.BoundDocument(); host.RequirePreviewUnchanged();
        var set = _store.Get(setId);
        if (set.IsResolved) throw Error("options.resolved");
        if (optionId is not null)
        {
            _store.Require(setId, optionId, CurrentBinding(setId), commit);
            if (commit) RequireOwnedPreview(setId, optionId);
        }
        return _store.Payload(setId);
    }

    internal void Invalidate()
    {
        _ownership.Clear();
        foreach (var set in _store.Invalidate()) Notify(_store.Payload(set.SetId));
    }

    private void RequireOwnedPreview(string setId, string optionId)
    {
        if (_ownership.Matches(setId, optionId, preview.GeometryRevision, preview.Enabled && preview.Items.Count > 0)) return;
        _ownership.Clear(); _store.ClearPreview(setId); Notify(_store.Payload(setId));
        throw Error("options.previewRequired");
    }

    private ToolCallResult Present(JsonElement arguments, CancellationToken token)
    {
        Presentation input;
        try { input = arguments.Deserialize<Presentation>(Json) ?? throw Error("options.invalid"); }
        catch (Exception error) when (error is JsonException or NotSupportedException) { throw Error("options.invalid"); }
        if (input.Options is not { Count: >= 2 and <= 4 } || input.Options.Any(x => x is null || x.Metrics is null) ||
            !arguments.TryGetProperty("options", out var rows) || rows.EnumerateArray().Any(x => !x.TryGetProperty("sourceKind", out _) ||
                !x.TryGetProperty("summary", out _))) throw Error("options.invalid");
        var candidates = input.Options.Select(x => new DesignOption(Guid.NewGuid().ToString("N"), x.Code, x.Title,
            x.Summary, x.ThumbnailDataUrl, x.Metrics, x.SourceKind, x.TargetId, x.ParameterValues, x.PreviewObjectIds)).ToArray();
        return Present(new DesignOptionSet(Guid.NewGuid().ToString("N"), input.Title, null, false, candidates), token);
    }

    internal ToolCallResult Present(DesignOptionSet set, CancellationToken token, DesignOptionBinding? measuredBinding = null)
    {
        var candidates = set.Options;
        var ghTargets = candidates.Where(x => x.SourceKind == DesignOptionSourceKind.GrasshopperParameters).Select(x => x.TargetId).Distinct().ToArray();
        if (ghTargets.Length > 1) throw Error("options.invalid");
        string? ghRevision = null;
        if (ghTargets.Length > 0) ghRevision = new GrasshopperToolsAdapter(host, locale).ReadParameterControlsSnapshot(ghTargets[0]).Revision;
        var binding = new DesignOptionBinding(host.DocumentSerial, ParameterInteractionController.DocumentRevision(host.BoundDocument()), ghTargets.FirstOrDefault(), ghRevision);
        if (measuredBinding is not null && binding != measuredBinding) throw Error("options.stale");
        // Validate before any native mutation or registration, including duplicate codes and malformed PNGs.
        var validation = new DesignOptionStore(locale); validation.Present(set, binding);
        foreach (var option in candidates.Where(x => x.SourceKind == DesignOptionSourceKind.RhinoPreviewGeometry))
        {
            if (option.TargetId != host.DocumentSerial.ToString(CultureInfo.InvariantCulture)) throw Error("options.stale");
            foreach (var id in option.PreviewObjectIds!)
            {
                token.ThrowIfCancellationRequested();
                var obj = host.FindObject(Guid.Parse(id));
                if (!obj.Geometry.IsValid || obj.IsInstanceDefinitionGeometry) throw Error("options.invalid");
            }
        }
        token.ThrowIfCancellationRequested();
        _store.Present(set, binding);
        return Publish(set.SetId);
    }

    private DesignOptionBinding CurrentBinding(string setId)
    {
        var expected = _store.Binding(setId);
        try
        {
            var ghRevision = expected.GrasshopperRuntimeId is { } runtime
                ? new GrasshopperToolsAdapter(host, locale).ReadParameterControlsSnapshot(runtime).Revision : null;
            var current = new DesignOptionBinding(host.DocumentSerial, ParameterInteractionController.DocumentRevision(host.BoundDocument()), expected.GrasshopperRuntimeId, ghRevision);
            if (current == expected) return current;
        }
        catch (Exception error) when (error.Data["i18nKey"] as string is "gh.documentChanged" or "gh.notLoaded" or "gh.noDocument") { }
        Invalidate(); preview.Clear(); throw Error("options.stale");
    }

    private ToolCallResult CommitGeometry(string setId, DesignOption option, RhinoObject[] sources, CancellationToken token)
    {
        var doc = host.BoundDocument();
        return DesignOptionCommitBatch.Execute(host.BeginTransaction(OptionsI18n.Text("options.transaction", locale)), () =>
        {
            using var layer = new Layer { Name = "MikiOptions_" + setId[..12] + "_" + option.Code };
            layer.SetUserString("miki:options:setId", setId);
            var layerIndex = doc.Layers.Add(layer);
            if (layerIndex < 0) throw Error("options.failed");
            var ids = new List<Guid>();
            foreach (var source in sources)
            {
                token.ThrowIfCancellationRequested();
                using var geometry = source.Geometry.Duplicate();
                using var attributes = source.Attributes.Duplicate();
                attributes.ObjectId = Guid.Empty; attributes.LayerIndex = layerIndex; attributes.Mode = ObjectMode.Normal;
                attributes.RemoveFromAllGroups();
                attributes.SetUserString("miki:options:setId", setId);
                attributes.SetUserString("miki:options:optionId", option.OptionId);
                attributes.SetUserString("miki:options:sourceId", source.Id.ToString("D"));
                var id = doc.Objects.Add(geometry, attributes);
                if (id == Guid.Empty || !host.InspectGeometry(id).IsValid) throw Error("options.failed");
                ids.Add(id);
            }
            // Conduit copies are the only unchosen previews. Never delete an input object supplied by a model.
            return new(true, JsonSerializer.Serialize(new { applied = true, createdObjects = ids.Select(host.InspectGeometry).ToArray() }, Json), CreatedIds: ids.ToArray());
        }, token, locale);
    }

    private ToolCallResult Publish(string id, ToolCallResult? receipt = null)
    {
        var payload = _store.Payload(id);
        // A UI transport failure must not rewrite a completed native commit into a failed result.
        Notify(payload);
        return (receipt ?? new(true, "{}")) with { ContentText = JsonSerializer.Serialize(new { designOptions = payload,
            nativeResult = receipt is null ? (JsonElement?)null : JsonSerializer.Deserialize<JsonElement>(receipt.ContentText) }, Json) };
    }
    private void Notify(DesignOptionSetPayload payload)
    {
        try { Updated?.Invoke(payload); } catch (Exception) { /* Native receipt remains authoritative if the WebView transport closes. */ }
    }
    private InvalidOperationException Error(string key) => OptionsI18n.Error(key, locale);
}
