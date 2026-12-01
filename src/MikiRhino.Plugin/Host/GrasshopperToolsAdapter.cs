using System.Collections;
using System.Globalization;
using System.Reflection;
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

namespace MikiRhino.Plugin.Host;

/// <summary>Optional, public-API-only GH integration. All entry points run in the bound Rhino UI thread.</summary>
internal sealed class GrasshopperToolsAdapter(RhinoCadHost host, string locale)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    { Converters = { new JsonStringEnumConverter() } };

    public ToolCallResult Invoke(string name, JsonElement arguments, CancellationToken cancellationToken)
    {
        host.BoundDocument();
        cancellationToken.ThrowIfCancellationRequested();
        switch (name)
        {
            case "gh_inspect_graph":
                RequireFields(arguments, [], ["ghxPath"]);
                return Result(true, arguments.TryGetProperty("ghxPath", out _)
                    ? new GhxGraphParser().ParseFile(Text(arguments, "ghxPath", 4096), locale) : ReadGraph(ActiveDocument()));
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
                return ApplyParameters(document, new GhParameterPatchPlanner().Plan(ReadGraph(document), requests, clamp, locale), cancellationToken);
            case "gh_patch_script_component": return Script(arguments, cancellationToken);
            default: throw Error("gh.invalidArguments");
        }
    }

    public ToolCallResult InvokeSkill(SkillDefinition skill, JsonElement arguments, CancellationToken cancellationToken)
    {
        host.BoundDocument();
        cancellationToken.ThrowIfCancellationRequested();
        var document = ActiveDocument();
        var graph = ReadGraph(document);
        var binding = new GhSkillParameterBinder().Bind(skill, arguments, graph, locale);
        if (binding.Patches.Any(patch => !patch.ClampedOrValid)) return Result(false, new { applied = false, patches = binding.Patches });
        if (binding.ReadOnly || binding.Patches.Count == 0)
            return Result(true, new { applied = false, graph, proposedPatches = binding.Patches });
        // Revalidate the path association immediately before the first write; no definition is loaded here.
        _ = new GhSkillParameterBinder().Bind(skill, arguments, ReadGraph(document), locale);
        return ApplyParameters(document, binding.Patches, cancellationToken);
    }

    private ToolCallResult ApplyParameters(object document, IReadOnlyList<GhParameterPatch> patches, CancellationToken cancellationToken)
    {
        if (patches.Any(patch => !patch.ClampedOrValid)) return Result(false, new { applied = false, patches });
        var before = ReadGraph(document);
        var targets = patches.Select(patch => FindObject(document, patch.InstanceGuid!.Value)).ToArray();
        return Mutate(document, before, targets, () =>
        {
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
        }, graph => patches.All(patch => graph.Parameters.Any(control => control.InstanceGuid == patch.InstanceGuid && SameValue(control.CurrentValue, patch.Value!.Value))),
            () => true, new { patches }, cancellationToken);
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
        Func<GhGraphSnapshot, bool> verify, Func<bool> verifySourceRollback, object changes, CancellationToken cancellationToken)
    {
        RequireIdentity(document, before.RuntimeId!);
        RequireIdle(document);
        var previousEnabled = Get<bool>(document, "Enabled");
        var previousModified = Get<bool>(document, "IsModified");
        var undoUtil = Get<object>(document, "UndoUtil");
        var undoServer = Get<object>(document, "UndoServer");
        // Each generic record is built before editing. Combine their public actions into one private batch record.
        var records = targets.Select(obj => Call(undoUtil, "CreateGenericObjectEvent", GhI18n.Text("gh.transactionTitle", locale), obj)!).ToArray();
        var record = records[0];
        foreach (var extra in records.Skip(1))
            foreach (var action in Enumerate(Get<object>(extra, "Actions"))) Call(record, "AddAction", action);
        var recordId = Get<Guid>(record, "Guid");
        _ = Method(record, "Undo", [document]);
        _ = Method(undoServer, "RemoveRecord", [recordId]);
        _ = Method(undoUtil, "RecordEvent", [record]);
        GhGraphSnapshot? after = null;
        var beforeCad = RhinoState();
        var modifiedComponentIds = targets.Select(obj => Get<Guid>(obj, "InstanceGuid")).ToArray();
        var changedAttributes = new HashSet<Guid>();
        void AttributesChanged(object? sender, RhinoModifyObjectAttributesEventArgs args)
        {
            if (args.Document.RuntimeSerialNumber == host.DocumentSerial) changedAttributes.Add(args.RhinoObject.Id);
        }
        ITransactionScope? transaction = null;
        ToolCallResult? committedResult = null;
        ToolCallResult? finalizationResult = null;
        RhinoDoc.ModifyObjectAttributes += AttributesChanged;
        try
        {
            transaction = host.BeginTransaction(GhI18n.Text("gh.transactionTitle", locale));
            committedResult = GrasshopperBatchTransaction.Execute(
                transaction, action => WhileDisabled(document, action, previousEnabled),
                () => { RequireIdentity(document, before.RuntimeId!); RequireIdle(document); }, apply,
                () => Call(document, "NewSolution", false),
                () =>
                {
                    after = ReadGraph(document);
                    if (!verify(after)) throw Error("gh.readbackFailed");
                    var oldErrors = before.Diagnostics.Where(item => item.Level == GhDiagnosticLevel.Error).ToHashSet();
                    if (after.Diagnostics.Any(item => item.Level == GhDiagnosticLevel.Error && !oldErrors.Contains(item))) throw Error("gh.solveFailed");
                    Set(document, "IsModified", true);
                    var afterCad = RhinoState();
                    var result = new ToolCallResult(true, GhOutputBudget.Serialize(new { applied = true, changes, modifiedComponentIds, graph = after }, JsonOptions, locale),
                        CreatedIds: afterCad.Keys.Except(beforeCad.Keys).Order().ToArray(),
                        ModifiedIds: afterCad.Keys.Intersect(beforeCad.Keys).Where(id => changedAttributes.Contains(id) || afterCad[id] != beforeCad[id]).Order().ToArray(),
                        DeletedIds: beforeCad.Keys.Except(afterCad.Keys).Order().ToArray());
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
                }, cancellationToken, locale);
        }
        catch (Exception failure) when (transaction is not null && failure is not OperationCanceledException && failure.Data["i18nKey"] as string != "gh.rollbackFailed")
        {
            var key = failure.Data["i18nKey"] as string ?? "gh.solveFailed";
            return Result(false, new { applied = false, rolledBack = true, i18nKey = key,
                error = key.StartsWith("gh.", StringComparison.Ordinal) ? GhI18n.Text(key, locale) : HostMessages.Text(key, locale), attemptedDiagnostics = after?.Diagnostics });
        }
        finally
        {
            try { RhinoDoc.ModifyObjectAttributes -= AttributesChanged; }
            catch (Exception) when (committedResult is not null) { committedResult = finalizationResult!; }
        }
        return committedResult!;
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

    private void RequireIdentity(object document, string expected)
    {
        var rhino = host.BoundDocument();
        if (!ReferenceEquals(document, ActiveDocument()) || RuntimeId(document) != expected ||
            GetOptional(document, "RhinoDocument") is RhinoDoc bound && bound.RuntimeSerialNumber != rhino.RuntimeSerialNumber)
            throw Error("gh.documentChanged");
    }

    private void RequireIdle(object document)
    {
        if (!Get<bool>(document, "Enabled") || Get<int>(document, "SolutionDepth") != 0 || Get<int>(document, "ScheduleDelay") >= 0 ||
            Get<bool>(document, "AbortRequested") || Get<bool>(document, "Nested") ||
            Get<object>(document, "SolutionState").ToString() is not ("PreProcess" or "PostProcess") ||
            document.GetType().GetProperty("EnableSolutions", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is not true)
            throw Error("gh.busy");
    }

    private GhGraphSnapshot ReadGraph(object document)
    {
        var budget = new GhOutputBudget(locale);
        var objects = Objects(document);
        var components = new List<GhComponent>();
        var controls = new List<GhParameterControl>();
        var ports = new List<(object Port, Guid Owner)>();
        var diagnostics = new List<GhDiagnostic>();
        foreach (var obj in objects)
        {
            var id = Get<Guid>(obj, "InstanceGuid");
            var name = budget.Text(Get<string>(obj, "NickName"), 256);
            var locked = GetOptional(obj, "Locked") is true;
            components.Add(new(id, Get<Guid>(obj, "ComponentGuid"), budget.Text(Get<string>(obj, "Name"), 1024), name, locked));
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
            return new GhWire(sourceId, Get<Guid>(item.Port, "InstanceGuid"), owners.TryGetValue(sourceId, out var owner) ? owner : null, item.Owner);
        })).Distinct().OrderBy(item => item.TargetParameterGuid).ThenBy(item => item.SourceParameterGuid).ToArray();
        return new(budget.Text(Get<string>(document, "DisplayName"), 4096), components.OrderBy(item => item.InstanceGuid).ToArray(), wires,
            controls.OrderBy(item => item.InstanceGuid).ToArray(), diagnostics.ToArray(), Get<Guid>(document, "DocumentID"),
            RuntimeId(document), GetOptional(document, "FilePath") is string path ? budget.Text(path, 4096) : null, RuntimeDiagnosticsAvailable: true);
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
