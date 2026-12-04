using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MikiRhino.Host.Abstractions;
using MikiRhino.Skills.Model;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Tools.Grasshopper.Models;
using MikiRhino.Tools.Grasshopper.Serialization;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace MikiRhino.Plugin.Host;

/// <summary>Optional, public-API-only GH integration. All entry points run in the bound Rhino UI thread.</summary>
internal sealed partial class GrasshopperToolsAdapter(RhinoCadHost host, string locale)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    { Converters = { new JsonStringEnumConverter() } };

    public ToolCallResult Invoke(string name, JsonElement arguments, CancellationToken cancellationToken,
        bool previewOnly = false, RhinoPreviewConduit? preview = null, string? expectedRevision = null)
    {
        host.BoundDocument();
        cancellationToken.ThrowIfCancellationRequested();
        if (previewOnly && (name != "gh_set_parameters" || preview is null) || expectedRevision is not null && name != "gh_set_parameters")
            throw Error("gh.invalidArguments");
        switch (name)
        {
            case "gh_build_graph": return BuildGraph(arguments, cancellationToken);
            case "gh_patch_graph": return PatchGraph(arguments, cancellationToken);
            case "gh_bake_outputs": return BakeOutputs(arguments, cancellationToken);
            case "gh_tidy_and_explain": return TidyCanvas(arguments, cancellationToken);
            case "gh_inspect_graph":
                RequireFields(arguments, [], ["ghxPath", "ghPath"]);
                return Result(true, ArchivePath(arguments) is { } path
                    ? new GhxGraphParser().ParseFile(GrasshopperGraphFile.ResolveInspectionPath(
                        Path.IsPathFullyQualified(path) ? null : Path.GetDirectoryName(host.BoundDocument().Path), path, locale), locale)
                    : ReadGraph(ActiveDocument()));
            case "gh_set_parameters":
                RequireFields(arguments, ["ghDocumentId", "patches"], ["clamp"]);
                var document = ActiveDocument();
                var runtimeId = Text(arguments, "ghDocumentId", 20);
                RequireIdentity(document, runtimeId);
                RequireIdle(document);
                var patches = arguments.GetProperty("patches");
                if (patches.ValueKind != JsonValueKind.Array || patches.GetArrayLength() is < 1 or > GhParameterPatchPlanner.MaximumPatches)
                    throw Error("gh.invalidArguments");
                var requests = patches.EnumerateArray().Select(patch =>
                {
                    RequireFields(patch, ["target", "value"], []);
                    return new GhParameterRequest(Text(patch, "target", 256), patch.GetProperty("value").Clone());
                }).ToArray();
                var clamp = false;
                if (arguments.TryGetProperty("clamp", out var flag))
                {
                    if (flag.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw Error("gh.invalidArguments");
                    clamp = flag.GetBoolean();
                }
                return ApplyParameters(document, new GhParameterPatchPlanner().Plan(ReadGraph(document), requests, clamp, locale),
                    cancellationToken, previewOnly, preview, expectedRevision);
            case "gh_patch_script_component": return Script(arguments, cancellationToken);
            default: throw Error("gh.invalidArguments");
        }
    }

    /// <summary>Revision of serialized persistent objects, supported script sources and editable control schema.</summary>
    public string ParameterRevision()
    {
        host.BoundDocument(); var document = ActiveDocument(); RequireIdle(document);
        var result = ParameterRevision(document); RequireIdentity(document, RuntimeId(document)); return result;
    }

    /// <summary>Reads controls and their revision from the same expected live graph without yielding the UI thread.</summary>
    public (GhGraphSnapshot Graph, string Revision) ReadParameterControlsSnapshot(string expectedRuntimeId)
    {
        host.BoundDocument();
        var document = ActiveDocument();
        RequireIdentity(document, expectedRuntimeId); RequireIdle(document);
        var graph = ReadGraph(document);
        var revision = ParameterRevision(document);
        RequireIdentity(document, expectedRuntimeId); RequireIdle(document);
        return (graph, revision);
    }

    private string ParameterRevision(object document)
    {
        var objects = Objects(document);
        var scripts = objects.Where(obj => new[] {
            "GhPython.Component.ScriptingAncestorComponent", "ScriptComponents.Component_CSNET_Script",
            "RhinoCodePluginGH.Components.Python3Component", "RhinoCodePluginGH.Components.IronPython2Component",
            "RhinoCodePluginGH.Components.CSharpComponent", "RhinoCodePluginGH.Components.ScriptComponent"
        }.Any(name => IsType(obj, name))).Select(obj =>
            new GrasshopperScriptRevision(Get<Guid>(obj, "InstanceGuid"), GrasshopperScriptSource.Open(obj, locale).SourceHash));
        return GrasshopperParameterRevision.Create(ReadGraph(document), scripts, locale, PersistentRevisions(objects));
    }

    private IEnumerable<GrasshopperPersistentRevision> PersistentRevisions(IEnumerable<object> objects, bool ignoreControlValues = false, HashSet<Guid>? canvasRenameIds = null, bool ignoreLayout = false)
    {
        var chunkType = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly => assembly.GetName().Name == "GH_IO")?
            .GetType("GH_IO.Serialization.GH_LooseChunk", throwOnError: false) ?? throw Error("gh.unsupportedApi");
        var create = chunkType.GetConstructor([typeof(string)]) ?? throw Error("gh.unsupportedApi");
        var bytes = 0L;
        foreach (var obj in objects)
        {
            // Normal GH object serialization includes expressions, port modifiers and persistent data.
            // Loose chunks omit document header/archive metadata and cannot store runtime messages.
            var chunk = create.Invoke(["ParameterRevision"]);
            try
            {
                if (Call(obj, "Write", chunk) is not true) throw Error("gh.unsupportedApi");
                if (ignoreControlValues)
                {
                    // A patch preserves the current value of each live slider, panel and toggle.
                    // All other persistent object state, including editable domains and scripts, stays guarded.
                    if (IsType(obj, "Grasshopper.Kernel.Special.GH_NumberSlider"))
                        Call(Call(chunk, "FindChunk", "Slider") ?? throw Error("gh.unsupportedApi"), "RemoveItem", "Value");
                    if (IsType(obj, "Grasshopper.Kernel.Special.GH_Panel")) Call(chunk, "RemoveItem", "UserText");
                    if (IsType(obj, "Grasshopper.Kernel.Special.GH_BooleanToggle")) Call(chunk, "RemoveItem", "ToggleValue");
                }
                if (Call(chunk, "Serialize_Xml") is not string xml) throw Error("gh.unsupportedApi");
                var data = Encoding.UTF8.GetBytes(GrasshopperGraphRevisionInput.PersistentXml(xml,
                    ignoreLayout || canvasRenameIds is not null && !IsType(obj, "Grasshopper.Kernel.Special.GH_Group"),
                    canvasRenameIds?.Contains(Get<Guid>(obj, "InstanceGuid")) == true));
                if ((bytes += data.Length) > 8 * 1024 * 1024) throw Error("gh.graphTooLarge");
                yield return new(Get<Guid>(obj, "InstanceGuid"), Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant());
            }
            finally { (chunk as IDisposable)?.Dispose(); }
        }
    }

    private void RequireRevision(object document, string? expected)
    {
        if (expected is not null && !string.Equals(expected, ParameterRevision(document), StringComparison.Ordinal)) throw Error("gh.documentChanged");
    }

    public ToolCallResult InvokeSkill(SkillDefinition skill, JsonElement arguments, CancellationToken cancellationToken)
    {
        host.BoundDocument();
        cancellationToken.ThrowIfCancellationRequested();
        if (skill is { Id: "twisted-tower", Scope: SkillScope.BuiltIn, ReadOnly: false })
        {
            var source = GrasshopperParametricSkillSource.Read(skill,
                Path.GetDirectoryName(typeof(GrasshopperToolsAdapter).Assembly.Location)!, locale)
                ?? throw Error("gh.graphUnmanaged");
            var canvas = Builder()?.Canvas;
            var active = canvas is null ? null : GetOptional(canvas, "Document");
            var graphPath = active is null ? null : ReadGraph(active).DefinitionPath;
            if (!string.Equals(graphPath, source.ArchivePath, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                var archived = new GhxGraphParser().Parse(source.Archive, locale) with
                    { RuntimeId = "packaged-prototype", DefinitionPath = source.ArchivePath };
                var prototypeBinding = new GhSkillParameterBinder().Bind(skill, arguments, archived, locale);
                if (prototypeBinding.Patches.Any(p => !p.ClampedOrValid))
                    return Result(false, new { applied = false, patches = prototypeBinding.Patches });
                var values = prototypeBinding.Patches.ToDictionary(p => p.InstanceGuid!.Value, p => p.Value!.Value);
                var recipe = source.Plan.Recipe with { Nodes = source.Plan.Nodes.Select(n =>
                {
                    if (!values.TryGetValue(n.InstanceGuid, out var value)) return n.Node;
                    return n.Node.Component switch
                    {
                        "NumberSlider" => n.Node with { Slider = n.Node.Slider! with { Value = value.GetDouble() } },
                        "Panel" => n.Node with { PanelText = value.GetString() },
                        "BooleanToggle" => n.Node with { ToggleValue = value.GetBoolean() },
                        _ => throw Error("gh.skill.invalid")
                    };
                }).ToArray() };
                source.RequireUnchanged(locale);
                if (canvas is null)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    RhinoApp.RunScript("_Grasshopper", false);
                    host.BoundDocument();
                }
                return BuildGraph(JsonSerializer.SerializeToElement(new { recipe, openInLiveGh = true }, GhRecipeJson.Options), cancellationToken);
            }
        }
        var document = ActiveDocument();
        var graph = ReadGraph(document);
        var binding = new GhSkillParameterBinder().Bind(skill, arguments, graph, locale);
        if (binding.Patches.Any(patch => !patch.ClampedOrValid)) return Result(false, new { applied = false, patches = binding.Patches });
        return InvokeAssociatedParametricSkill(skill, document, graph, binding, arguments, cancellationToken);
    }

    private ToolCallResult ApplyParameters(object document, IReadOnlyList<GhParameterPatch> patches, CancellationToken cancellationToken,
        bool previewOnly = false, RhinoPreviewConduit? preview = null, string? expectedRevision = null, Action? readbackGuard = null,
        Action<ParameterPreviewGeometry>? measure = null)
    {
        RequireRevision(document, expectedRevision);
        if (patches.Any(patch => !patch.ClampedOrValid)) return Result(false, new { applied = false, patches });
        var before = ReadGraph(document);
        var targets = patches.Select(patch => FindObject(document, patch.InstanceGuid!.Value)).ToArray();
        return Mutate(document, before, targets, () =>
        {
            RequireRevision(document, expectedRevision);
            for (var index = 0; index < patches.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                RequireIdentity(document, before.RuntimeId!);
                var control = before.Parameters.Single(item => item.InstanceGuid == patches[index].InstanceGuid);
                var value = patches[index].Value!.Value;
                switch (control.Kind)
                {
                    case GhParameterKind.Slider: Call(targets[index], "SetSliderValue", value.GetDecimal()); break;
                    case GhParameterKind.Panel: Set(targets[index], "UserText", value.GetString()!); break;
                    case GhParameterKind.BooleanToggle: Set(targets[index], "Value", value.GetBoolean()); break;
                }
                // GH_Panel.SetUserText recomputes immediately; UserText + ExpireSolution(false) keeps this batch atomic.
                Call(targets[index], "ExpireSolution", false);
                var attributes = GetOptional(targets[index], "Attributes");
                if (attributes is not null) Call(attributes, "ExpireLayout");
            }
        }, graph =>
        {
            readbackGuard?.Invoke();
            return patches.All(patch => graph.Parameters.Any(control => control.InstanceGuid == patch.InstanceGuid && SameValue(control.CurrentValue, patch.Value!.Value)));
        },
            () => true, new { patches }, cancellationToken, previewOnly, preview, expectedRevision, measure);
    }

    private ToolCallResult Script(JsonElement arguments, CancellationToken cancellationToken)
    {
        RequireFields(arguments, ["ghDocumentId", "target"], ["code", "expectedSourceHash"]);
        var document = ActiveDocument();
        RequireIdentity(document, Text(arguments, "ghDocumentId", 20));
        var target = Text(arguments, "target", 256);
        var matches = Objects(document).Where(obj => Guid.TryParse(target, out var id)
            ? Get<Guid>(obj, "InstanceGuid") == id : Get<string>(obj, "NickName") == target).ToArray();
        if (matches.Length == 0) throw Error("gh.patch.missing");
        if (matches.Length != 1) throw Error("gh.patch.ambiguous");
        var component = matches[0];
        var componentId = Get<Guid>(component, "InstanceGuid");
        var source = GrasshopperScriptSource.Open(component, locale);
        if (!arguments.TryGetProperty("code", out var code))
        {
            if (arguments.TryGetProperty("expectedSourceHash", out _)) throw Error("gh.invalidArguments");
            return Result(true, new { runtimeId = RuntimeId(document), instanceGuid = Get<Guid>(component, "InstanceGuid"),
                source.Kind, source.Code, source.AdditionalCode, source.UsingCode, source.SourceHash });
        }
        RequireIdle(document);
        if (Get<bool>(component, "Locked")) throw Error("gh.patch.locked");
        if (code.ValueKind != JsonValueKind.String || !arguments.TryGetProperty("expectedSourceHash", out _)) throw Error("gh.invalidArguments");
        var originalHash = source.SourceHash;
        if (!string.Equals(originalHash, Text(arguments, "expectedSourceHash", 64), StringComparison.OrdinalIgnoreCase)) throw Error("gh.script.changed");
        var prepared = source.Prepare(code.GetString()!);
        return Mutate(document, ReadGraph(document), [component], () =>
        {
            if (source.SourceHash != originalHash) throw Error("gh.script.changed");
            source.WritePrepared(prepared);
            Call(component, "ExpireSolution", false);
        }, _ => GrasshopperScriptSource.Open(FindObject(document, componentId), locale).Code == prepared,
            () => GrasshopperScriptSource.Open(FindObject(document, componentId), locale).SourceHash == originalHash,
            new { instanceGuid = componentId, source.Kind, code = prepared }, cancellationToken);
    }

    private ToolCallResult Mutate(object document, GhGraphSnapshot before, object[] targets, Action apply,
        Func<GhGraphSnapshot, bool> verify, Func<bool> verifySourceRollback, object changes, CancellationToken cancellationToken,
        bool previewOnly = false, RhinoPreviewConduit? preview = null, string? expectedRevision = null,
        Action<ParameterPreviewGeometry>? measure = null)
    {
        RequireIdentity(document, before.RuntimeId!);
        RequireIdle(document);
        var previousEnabled = Get<bool>(document, "Enabled");
        var previousModified = Get<bool>(document, "IsModified");
        var rollbackTargets = previewOnly ? Objects(document) : targets;
        if (previewOnly) GrasshopperPreviewSafety.RequireRestorable(rollbackTargets, locale);
        var originalRevision = previewOnly ? ParameterRevision(document) : null;
        var undoUtil = Get<object>(document, "UndoUtil");
        var undoServer = Get<object>(document, "UndoServer");
        // Each generic record is built before editing. Combine their public actions into one private batch record.
        // Preview owns all serializable original GH objects: a component can change its own
        // persistent state during evaluation even when only a slider was directly edited.
        var records = rollbackTargets.Select(obj => Call(undoUtil, "CreateGenericObjectEvent", GhI18n.Text("gh.transactionTitle", locale), obj)!).ToArray();
        var record = records[0];
        foreach (var extra in records.Skip(1))
            foreach (var action in Enumerate(Get<object>(extra, "Actions"))) Call(record, "AddAction", action);
        var recordId = Get<Guid>(record, "Guid");
        _ = Method(record, "Undo", [document]);
        _ = Method(undoServer, "RemoveRecord", [recordId]);
        _ = Method(undoUtil, "RecordEvent", [record]);
        GhGraphSnapshot? after = null;
        GhGraphSnapshot? restoredGraph = null;
        using var previewGeometry = new ParameterPreviewGeometry(locale);
        var beforeGeometry = previewOnly ? ParameterPreviewGeometry.Snapshot(host.BoundDocument()) : null;
        var deletedGeometry = new Dictionary<Guid, GeometryBase>();
        var beforeCad = RhinoState();
        var modifiedComponentIds = targets.Select(obj => Get<Guid>(obj, "InstanceGuid")).ToArray();
        var changedAttributes = new HashSet<Guid>();
        void AttributesChanged(object? sender, RhinoModifyObjectAttributesEventArgs args)
        {
            if (args.Document.RuntimeSerialNumber == host.DocumentSerial) changedAttributes.Add(args.RhinoObject.Id);
        }
        void ObjectDeleted(object? sender, RhinoObjectEventArgs args)
        {
            if (previewOnly && args.TheObject.Document?.RuntimeSerialNumber == host.DocumentSerial &&
                beforeCad.ContainsKey(args.ObjectId) && !deletedGeometry.ContainsKey(args.ObjectId))
                deletedGeometry.Add(args.ObjectId, args.TheObject.Geometry.Duplicate());
        }
        ITransactionScope? transaction = null;
        ToolCallResult? committedResult = null;
        ToolCallResult? finalizationResult = null;
        RhinoDoc.ModifyObjectAttributes += AttributesChanged;
        if (previewOnly) RhinoDoc.DeleteRhinoObject += ObjectDeleted;
        try
        {
            transaction = previewOnly
                ? RhinoTransactionScope.BeginPreview(host, GhI18n.Text("gh.transactionTitle", locale))
                : host.BeginTransaction(GhI18n.Text("gh.transactionTitle", locale));
            committedResult = GrasshopperBatchTransaction.Execute(
                transaction, action => WhileDisabled(document, action, previousEnabled),
                () => { RequireIdentity(document, before.RuntimeId!); RequireIdle(document); }, apply,
                () => SolveSilently(document, false),
                () =>
                {
                    after = ReadGraph(document);
                    if (!verify(after)) throw Error("gh.readbackFailed");
                    var oldErrors = before.Diagnostics.Where(item => item.Level == GhDiagnosticLevel.Error).ToHashSet();
                    if (after.Diagnostics.Any(item => item.Level == GhDiagnosticLevel.Error && !oldErrors.Contains(item))) throw Error("gh.solveFailed");
                    Set(document, "IsModified", true);
                    var afterCad = RhinoState();
                    var createdIds = afterCad.Keys.Except(beforeCad.Keys).Order().ToArray();
                    var modifiedIds = afterCad.Keys.Intersect(beforeCad.Keys).Where(id => changedAttributes.Contains(id) || afterCad[id] != beforeCad[id]).Order().ToArray();
                    var deletedIds = beforeCad.Keys.Except(afterCad.Keys).Order().ToArray();
                    if (previewOnly)
                    {
                        CaptureSolvedGeometry(document, previewGeometry, cancellationToken);
                        foreach (var id in createdIds) previewGeometry.Add(id, PreviewKind.Add, host.FindObject(id).Geometry);
                        foreach (var id in modifiedIds) previewGeometry.Add(id, PreviewKind.Modify, host.FindObject(id).Geometry);
                        foreach (var id in deletedIds) previewGeometry.Add(id, PreviewKind.Delete,
                            deletedGeometry.GetValueOrDefault(id) ?? throw Error("gh.readbackFailed"));
                        if (measure is not null)
                        {
                            if (after.Diagnostics.Any(item => item.Level == GhDiagnosticLevel.Error)) throw Error("gh.solveFailed");
                            measure(previewGeometry);
                            var measured = new ToolCallResult(true, "{}");
                            return (measured, measured);
                        }
                        var evaluated = Result(true, new { applied = false, preview = true, changes, graph = after, capturedGeometryCount = previewGeometry.Count,
                            gfaM2 = Metric(document, "gfam2", "gfa(m²)", "gfa(m2)"), wwrPct = Metric(document, "wwrpct", "wwr%", "wwr(%)") });
                        finalizationResult = evaluated;
                        return (evaluated, evaluated);
                    }
                    var result = new ToolCallResult(true, GhOutputBudget.Serialize(new { applied = true, changes, modifiedComponentIds, graph = after }, JsonOptions, locale),
                        CreatedIds: createdIds, ModifiedIds: modifiedIds, DeletedIds: deletedIds);
                    finalizationResult = result with
                    {
                        ContentText = GhOutputBudget.Serialize(new
                        {
                            applied = true, changes, modifiedComponentIds, graph = after,
                            finalizationDiagnostic = new { i18nKey = "gh.finalizationFailed", message = GhI18n.Text("gh.finalizationFailed", locale) }
                        }, JsonOptions, locale)
                    };
                    return (result, finalizationResult!);
                },
                () =>
                {
                    if (Call(Get<object>(document, "UndoUtil"), "RecordEvent", record) is not Guid id || id != recordId)
                        throw Error("gh.unsupportedApi");
                },
                () =>
                {
                    // Undo this private snapshot directly. Never pop the document's previous user undo event.
                    try { Call(record, "Undo", document); }
                    finally { Call(undoServer, "RemoveRecord", recordId); }
                    if (previewOnly)
                    {
                        // Clear candidate outputs before restoring the native display in its
                        // separately protected original-parameter solution below.
                        Call(document, "ExpireSolution"); Call(document, "ExpirePreview", false);
                    }
                },
                () =>
                {
                    var restored = ReadGraph(document);
                    var ids = modifiedComponentIds.ToHashSet();
                    if (!verifySourceRollback() || !before.Wires.SequenceEqual(restored.Wires) ||
                        !before.Components.Select(item => item.InstanceGuid).SequenceEqual(restored.Components.Select(item => item.InstanceGuid)) ||
                        before.Parameters.Where(item => ids.Contains(item.InstanceGuid)).Any(old => !restored.Parameters.Any(current =>
                            current.InstanceGuid == old.InstanceGuid && SameValue(old.CurrentValue, current.CurrentValue))))
                        throw Error("gh.rollbackFailed");
                    Set(document, "IsModified", previousModified);
                    if (previewOnly)
                    {
                        ParameterPreviewGeometry.VerifyRestored(host.BoundDocument(), beforeGeometry!, locale);
                        RequireRevision(document, originalRevision);
                        restoredGraph = restored;
                    }
                }, cancellationToken, locale, previewOnly,
                () => restoredGraph = RestorePreviewEvaluation(document, before, beforeGeometry!, originalRevision!, previousModified, previousEnabled));
            if (previewOnly)
            {
                RequireIdentity(document, before.RuntimeId!); cancellationToken.ThrowIfCancellationRequested();
                if (measure is not null) return committedResult!;
                var evaluated = Result(true, new { applied = false, preview = true, changes, graph = after, restoredGraph, capturedGeometryCount = previewGeometry.Count });
                previewGeometry.Publish(preview!);
                committedResult = finalizationResult = evaluated;
            }
        }
        catch (Exception failure) when (transaction is not null && failure is not OperationCanceledException && failure.Data["i18nKey"] as string != "gh.rollbackFailed")
        {
            var key = failure.Data["i18nKey"] as string ?? "gh.solveFailed";
            return Result(false, new { applied = false, rolledBack = true, i18nKey = key,
                error = key.StartsWith("gh.", StringComparison.Ordinal) ? GhI18n.Text(key, locale) : HostMessages.Text(key, locale), attemptedDiagnostics = after?.Diagnostics });
        }
        finally
        {
            if (previewOnly) RhinoDoc.DeleteRhinoObject -= ObjectDeleted;
            foreach (var geometry in deletedGeometry.Values) geometry.Dispose();
            try { RhinoDoc.ModifyObjectAttributes -= AttributesChanged; }
            catch (Exception) when (committedResult is not null) { committedResult = finalizationResult!; }
        }
        return committedResult!;
    }

    private GhGraphSnapshot RestorePreviewEvaluation(object document, GhGraphSnapshot before,
        ParameterPreviewSnapshot beforeGeometry, string originalRevision, bool previousModified, bool previousEnabled)
    {
        RequireIdentity(document, before.RuntimeId!); RequireIdle(document);
        var objects = Objects(document);
        GrasshopperPreviewSafety.RequireRestorable(objects, locale);
        RequireRevision(document, originalRevision);
        var undoUtil = Get<object>(document, "UndoUtil");
        var undoServer = Get<object>(document, "UndoServer");
        var records = objects.Select(obj => Call(undoUtil, "CreateGenericObjectEvent", GhI18n.Text("gh.transactionTitle", locale), obj)!).ToArray();
        var record = records[0];
        foreach (var extra in records.Skip(1))
            foreach (var action in Enumerate(Get<object>(extra, "Actions"))) Call(record, "AddAction", action);
        var recordId = Get<Guid>(record, "Guid");
        GhGraphSnapshot? restoredGraph = null;
        var transaction = RhinoTransactionScope.BeginPreview(host, GhI18n.Text("gh.transactionTitle", locale));
        GrasshopperPreviewRestoration.Execute(transaction,
            action => WhileDisabled(document, action, previousEnabled),
            () =>
            {
                // Real evaluation restores component-owned display caches, which generic Undo
                // and volatile parameter-tree copies cannot reconstruct. This is one extra
                // synchronous solve, not a time bound or a sandbox for third-party components.
                // Random/time-dependent outputs can differ from the earlier original solution.
                SolveSilently(document, true);
                RequireIdentity(document, before.RuntimeId!); RequireIdle(document);
                RequireRevision(document, originalRevision);
                restoredGraph = ReadGraph(document);
                var previousErrors = before.Diagnostics.Where(item => item.Level == GhDiagnosticLevel.Error).ToHashSet();
                if (restoredGraph.Diagnostics.Any(item => item.Level == GhDiagnosticLevel.Error && !previousErrors.Contains(item)))
                    throw Error("gh.solveFailed");
            },
            () =>
            {
                try { Call(record, "Undo", document); }
                finally { Call(undoServer, "RemoveRecord", recordId); }
            },
            () =>
            {
                RequireIdentity(document, before.RuntimeId!);
                ParameterPreviewGeometry.VerifyRestored(host.BoundDocument(), beforeGeometry, locale);
                RequireRevision(document, originalRevision);
                // Expire only the display cache; ExpireSolution here would erase the restored data.
                Call(document, "ExpirePreview", false);
                // GH ExpirePreview itself calls Modified(), so reset this flag afterward.
                Set(document, "IsModified", previousModified);
            }, locale);
        host.BoundDocument().Views.Redraw();
        return ReadGraph(document);
    }

    private void CaptureSolvedGeometry(object document, ParameterPreviewGeometry capture, CancellationToken cancellationToken)
    {
        var visited = 0;
        foreach (var obj in Objects(document))
        {
            if (GetOptional(obj, "Hidden") is true) continue;
            var parameters = GetOptional(obj, "Params");
            IEnumerable<object> outputs = parameters is null ? [obj] : Enumerate(Get<object>(parameters, "Output"));
            foreach (var output in outputs)
            {
                var data = GetOptional(output, "VolatileData");
                if (data is null) continue;
                // IGH_StructureEnumerator implements IEnumerable<IGH_Goo>, despite its name.
                if (Call(data, "AllData", true) is not IEnumerable items) throw Error("gh.unsupportedApi");
                foreach (var goo in items)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (++visited > 100000) throw Error("gh.graphTooLarge");
                    if (goo is null || !goo.GetType().GetInterfaces().Any(type => type.FullName == "Grasshopper.Kernel.Types.IGH_GeometricGoo")) continue;
                    var variable = Call(goo, "ScriptVariable");
                    if (variable is GeometryBase geometry) capture.Add(Guid.NewGuid(), PreviewKind.Add, geometry);
                    else
                    {
                        using GeometryBase? converted = variable switch
                        {
                            Point3d point => new Rhino.Geometry.Point(point), Line line => new LineCurve(line),
                            Arc arc => new ArcCurve(arc), Circle circle => new ArcCurve(circle), Box box => box.ToBrep(),
                            Rectangle3d rectangle => rectangle.ToNurbsCurve(), _ => null
                        };
                        if (converted is not null) capture.Add(Guid.NewGuid(), PreviewKind.Add, converted);
                    }
                }
            }
        }
    }

    private void SolveSilently(object document, bool expireAll)
    {
        // The one-argument overload uses Default mode and may open a modal component exception dialog.
        var method = document.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance).SingleOrDefault(m =>
            m.Name == "NewSolution" && m.GetParameters() is [{ ParameterType: var flag }, { ParameterType: var mode }] &&
            flag == typeof(bool) && mode.IsEnum && mode.FullName == "Grasshopper.Kernel.GH_SolutionMode") ?? throw Error("gh.unsupportedApi");
        var modeType = method.GetParameters()[1].ParameterType;
        if (!Enum.TryParse(modeType, "Silent", out var silent)) throw Error("gh.unsupportedApi");
        method.Invoke(document, [expireAll, silent]);
    }

    private void WhileDisabled(object document, Action action, bool? restoreEnabled = null)
    {
        var enabled = restoreEnabled ?? Get<bool>(document, "Enabled");
        try { Set(document, "Enabled", false); action(); }
        finally { Set(document, "Enabled", enabled); }
    }

    private object ActiveDocument()
    {
        var assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(item => item.GetName().Name == "Grasshopper")
            ?? throw Error("gh.notLoaded");
        var instances = assembly.GetType("Grasshopper.Instances", throwOnError: false) ?? throw Error("gh.unsupportedApi");
        var canvas = instances.GetProperty("ActiveCanvas", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        return canvas is null ? throw Error("gh.noDocument") : GetOptional(canvas, "Document") ?? throw Error("gh.noDocument");
    }

    private RhinoDoc RequireCanvasIdentity(object document, string expected)
    {
        var rhino = host.BoundDocument();
        GoalGraphOwnership.RequireActiveCanvas(document, ActiveDocument(), expected, RuntimeId(document), locale);
        return rhino;
    }

    private void RequireIdentity(object document, string expected)
    {
        var rhino = RequireCanvasIdentity(document, expected);
        if (GetOptional(document, "RhinoDocument") is RhinoDoc bound && bound.RuntimeSerialNumber != rhino.RuntimeSerialNumber)
            throw Error("gh.documentChanged");
        if (GoalOwnership.For(document) is { } source)
        {
            ManagedGraphs.TryGetValue(document, out var owner);
            source.Require(expected, Get<Guid>(document, "DocumentID"), rhino.RuntimeSerialNumber, owner?.RhinoSerial, locale);
        }
    }

    private void RequireIdle(object document)
    {
        if (!Get<bool>(document, "Enabled") || Get<int>(document, "SolutionDepth") != 0 || Get<int>(document, "ScheduleDelay") >= 0 ||
            Get<bool>(document, "AbortRequested") || Get<bool>(document, "Nested") ||
            Get<object>(document, "SolutionState").ToString() is not ("PreProcess" or "PostProcess") ||
            document.GetType().GetProperty("EnableSolutions", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is not true)
            throw Error("gh.busy");
    }

    private GhGraphSnapshot ReadGraph(object document, GhLiveBuildPlan? plan = null)
    {
        var budget = new GhOutputBudget(locale);
        var objects = Objects(document);
        plan ??= ManagedGraphs.TryGetValue(document, out var managed) ? managed.Plan : null;
        var stages = ReadGroups(objects, plan, Get<Guid>(document, "DocumentID"));
        var components = new List<GhComponent>();
        var groups = new List<GhCanvasGroup>();
        var controls = new List<GhParameterControl>();
        var ports = new List<(object Port, Guid Owner)>();
        var diagnostics = new List<GhDiagnostic>();
        foreach (var obj in objects)
        {
            var id = Get<Guid>(obj, "InstanceGuid");
            var name = budget.Text(Get<string>(obj, "NickName"), 256);
            var locked = GetOptional(obj, "Locked") is true;
            if (IsType(obj, "Grasshopper.Kernel.Special.GH_Group"))
            {
                var bounds = GetOptional(obj, "Attributes") is { } attr ? GetOptional(attr, "Bounds") as System.Drawing.RectangleF? : null;
                groups.Add(new(id, name, Enumerate(Get<object>(obj, "ObjectIDs")).Cast<Guid>().ToArray(),
                    bounds is { } box ? new(box.X, box.Y, box.Width, box.Height) : null, Get<System.Drawing.Color>(obj, "Colour").ToArgb()));
                continue;
            }
            components.Add(InspectComponent(obj, id, name, locked, budget, stages));
            ports.Add((obj, id));
            var parameters = GetOptional(obj, "Params");
            if (parameters is not null)
                ports.AddRange(Enumerate(Get<object>(parameters, "Input")).Concat(Enumerate(Get<object>(parameters, "Output"))).Select(port => (port, id)));
            var hasSources = Enumerate(GetOptional(obj, "Sources")).Any();
            if (IsType(obj, "Grasshopper.Kernel.Special.GH_NumberSlider"))
            {
                var slider = Get<object>(obj, "Slider");
                if (!Enum.TryParse<GhSliderAccuracy>(Get<object>(slider, "Type").ToString(), out var accuracy)) throw Error("gh.unsupportedApi");
                controls.Add(new(id, name, GhParameterKind.Slider, JsonSerializer.SerializeToElement(Get<decimal>(slider, "Value")),
                    Get<decimal>(slider, "Minimum"), Get<decimal>(slider, "Maximum"), Get<int>(slider, "DecimalPlaces"), locked,
                    hasSources, Get<bool>(obj, "IsExpression"), accuracy));
            }
            else if (IsType(obj, "Grasshopper.Kernel.Special.GH_Panel"))
                controls.Add(new(id, name, GhParameterKind.Panel, JsonSerializer.SerializeToElement(budget.Text(Get<string>(obj, "UserText"),
                    GhParameterPatchPlanner.MaximumPanelCharacters)), Locked: locked, HasSources: hasSources));
            else if (IsType(obj, "Grasshopper.Kernel.Special.GH_BooleanToggle"))
                controls.Add(new(id, name, GhParameterKind.BooleanToggle, JsonSerializer.SerializeToElement(Get<bool>(obj, "Value")), Locked: locked, HasSources: hasSources));
            var messages = obj.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(method => method.Name == "RuntimeMessages" && method.GetParameters() is [{ ParameterType.IsEnum: true }]);
            if (messages is not null)
                foreach (var level in new[] { GhDiagnosticLevel.Warning, GhDiagnosticLevel.Error })
                    foreach (var message in Enumerate(messages.Invoke(obj, [Enum.Parse(messages.GetParameters()[0].ParameterType, level.ToString())])))
                        diagnostics.Add(new(id, level, budget.Text(message.ToString() ?? "", 8192)));
        }
        if (ports.Count > 100000 || diagnostics.Count > 2000) throw Error("gh.graphTooLarge");
        var owners = ports.ToDictionary(item => Get<Guid>(item.Port, "InstanceGuid"), item => item.Owner);
        var wires = ports.SelectMany(item => Enumerate(GetOptional(item.Port, "Sources")).Select(source =>
        {
            var sourceId = Get<Guid>(source, "InstanceGuid");
            var modifier = GetOptional(item.Port, "DataMapping")?.ToString() switch
            {
                "Flatten" => GhTreeModifier.Flatten, "Graft" => GhTreeModifier.Graft,
                _ => GetOptional(item.Port, "Simplify") is true ? GhTreeModifier.Simplify : GhTreeModifier.None
            };
            return new GhWire(sourceId, Get<Guid>(item.Port, "InstanceGuid"), owners.TryGetValue(sourceId, out var owner) ? owner : null, item.Owner, modifier, budget.Text(Get<string>(item.Port, "Name"), 1024));
        })).Distinct().OrderBy(item => item.TargetParameterGuid).ThenBy(item => item.SourceParameterGuid).ToArray();
        var upstream = wires.Where(w => w.SourceComponentGuid.HasValue).ToLookup(w => w.TargetComponentGuid, w => w.SourceComponentGuid!.Value);
        var nodeNames = plan?.Nodes.ToDictionary(n => n.InstanceGuid, n => n.Node.Id);
        return new(budget.Text(plan?.Recipe.Name ?? Get<string>(document, "DisplayName"), 4096), components.OrderBy(item => item.InstanceGuid)
            .Select(item => item with { UpstreamNodeIds = upstream[item.InstanceGuid].Distinct().Order()
                .Select(id => nodeNames?.GetValueOrDefault(id) ?? id.ToString("D")).ToArray() }).ToArray(), wires,
            controls.OrderBy(item => item.InstanceGuid).ToArray(), diagnostics.ToArray(), Get<Guid>(document, "DocumentID"),
            RuntimeId(document), GetOptional(document, "FilePath") is string path ? budget.Text(path, 4096) : null, RuntimeDiagnosticsAvailable: true,
            Groups: groups.OrderBy(g => g.InstanceGuid).ToArray());
    }

    private object[] Objects(object document)
    {
        var objects = Enumerate(Get<object>(document, "Objects")).Take(GhxGraphParser.MaximumComponents + 1).ToArray();
        return objects.Length <= GhxGraphParser.MaximumComponents ? objects : throw Error("gh.graphTooLarge");
    }
    private object FindObject(object document, Guid id) => Objects(document).SingleOrDefault(obj => Get<Guid>(obj, "InstanceGuid") == id) ?? throw Error("gh.patch.missing");
    private Dictionary<Guid, (uint RuntimeSerial, uint Geometry)> RhinoState() => RhinoCadHost.Objects(host.BoundDocument())
        .ToDictionary(obj => obj.Id, obj => (obj.RuntimeSerialNumber, obj.Geometry.DataCRC(0)));
    private string RuntimeId(object document) => Get<ulong>(document, "RuntimeID").ToString(CultureInfo.InvariantCulture);
    private static bool IsType(object value, string fullName)
    { for (var type = value.GetType(); type is not null; type = type.BaseType) if (type.FullName == fullName) return true; return false; }
    private static IEnumerable<object> Enumerate(object? value) => value is IEnumerable items ? items.Cast<object>() : [];
    private static bool SameValue(JsonElement first, JsonElement second) => first.ValueKind == second.ValueKind &&
        (first.ValueKind == JsonValueKind.Number ? first.GetDecimal() == second.GetDecimal() : first.ToString() == second.ToString());
    private T Get<T>(object value, string name) => GetOptional(value, name) is T result ? result : throw Error("gh.unsupportedApi");
    private static object? GetOptional(object value, string name) => value.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)?.GetValue(value);
    private void Set(object value, string name, object replacement)
    {
        var property = value.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
        if (property?.SetMethod?.IsPublic != true || !property.PropertyType.IsInstanceOfType(replacement)) throw Error("gh.unsupportedApi");
        property.SetValue(value, replacement);
    }
    private MethodInfo Method(object target, string name, object[] args) => target.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
        .SingleOrDefault(method => method.Name == name && !method.IsGenericMethod && method.GetParameters().Length == args.Length &&
            method.GetParameters().Select((parameter, index) => parameter.ParameterType.IsInstanceOfType(args[index])).All(match => match))
        ?? throw Error("gh.unsupportedApi");
    private object? Call(object target, string name, params object[] args) => Method(target, name, args).Invoke(target, args);
    private void RequireFields(JsonElement arguments, string[] required, string[] optional)
    {
        if (arguments.ValueKind != JsonValueKind.Object) throw Error("gh.invalidArguments");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in arguments.EnumerateObject())
            if (!seen.Add(field.Name) || !required.Contains(field.Name, StringComparer.Ordinal) && !optional.Contains(field.Name, StringComparer.Ordinal))
                throw Error("gh.invalidArguments");
        if (required.Any(field => !seen.Contains(field))) throw Error("gh.invalidArguments");
    }
    private string Text(JsonElement arguments, string name, int maximum) => arguments.GetProperty(name) is { ValueKind: JsonValueKind.String } value &&
        !string.IsNullOrWhiteSpace(value.GetString()) && value.GetString()!.Length <= maximum ? value.GetString()! : throw Error("gh.invalidArguments");
    private InvalidOperationException Error(string key) => GhI18n.Error(key, locale);
    private ToolCallResult Result(bool success, object value) => new(success, GhOutputBudget.Serialize(value, JsonOptions, locale));
}
