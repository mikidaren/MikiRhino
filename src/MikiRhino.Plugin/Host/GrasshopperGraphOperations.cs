using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Tools.Grasshopper.Models;
using Rhino;
using Rhino.DocObjects;

namespace MikiRhino.Plugin.Host;

internal sealed partial class GrasshopperToolsAdapter
{
    private sealed record ManagedGraph(uint RhinoSerial, GhLiveBuildPlan Plan, string Revision);
    private static readonly ConditionalWeakTable<object, ManagedGraph> ManagedGraphs = new();

    private T GraphInput<T>(JsonElement json) where T : class
    {
        try { return GhRecipeJson.Read<T>(json); }
        catch (JsonException) { throw Error("gh.invalidArguments"); }
    }

    private GrasshopperGraphFile GraphFile(string path)
    {
        var root = Path.GetDirectoryName(host.BoundDocument().Path);
        return string.IsNullOrEmpty(root) ? throw Error("gh.recipePath") : new(root, path, locale);
    }

    private ToolCallResult BuildGraph(JsonElement args, CancellationToken token)
    {
        RequireFields(args, ["recipe"], ["exportPath", "openInLiveGh"]);
        var recipe = GraphInput<GhGraphRecipe>(args.GetProperty("recipe"));
        var validation = new GhRecipeValidator().Validate(recipe, locale);
        if (!validation.IsValid) return Result(false, validation);
        var path = args.TryGetProperty("exportPath", out _) ? Text(args, "exportPath", 2048) : null;
        var file = path is null ? null : GraphFile(path);
        file?.RequireNew();
        var requested = args.TryGetProperty("openInLiveGh", out var flag)
            ? flag.ValueKind is JsonValueKind.True or JsonValueKind.False ? flag.GetBoolean() : throw Error("gh.invalidArguments")
            : (bool?)null;
        var builder = Builder();
        var canvas = builder?.Canvas;
        if (requested != false && canvas is null)
        {
            token.ThrowIfCancellationRequested();
            RhinoApp.RunScript("_Grasshopper", false);
            host.BoundDocument();
            token.ThrowIfCancellationRequested();
            builder = Builder();
            canvas = builder?.Canvas;
            if (canvas is null) throw Error("gh.liveUnavailable");
        }
        var live = requested != false;
        recipe = ResolveBindings(recipe);
        var compiler = new GhGraphCompiler();
        var layout = new GhAutoLayoutEngine().Layout(recipe);
        var xml = !live || file is not null ? compiler.CompileToGhx(recipe, layout) : null;
        if (!live)
        {
            var result = Result(true, new { compiled = true, liveApplied = false, liveAvailable = canvas is not null,
                ghDocumentId = (string?)null, exportPath = path, nodeCount = recipe.Nodes.Count, wireCount = recipe.Wires.Count,
                validation.Warnings, ghx = file is null ? xml : null });
            token.ThrowIfCancellationRequested();
            file?.Publish(xml!, null);
            return result;
        }
        var previous = GetOptional(canvas!, "Document");
        // This graph is only the canvas to restore on failure. The new graph owns the edit and solve.
        if (previous is not null) { RequireCanvasIdentity(previous, RuntimeId(previous)); RequireIdle(previous); }
        var plan = compiler.CompileToLivePlan(recipe, layout);
        return CommitLiveGraph(builder!, canvas!, previous, null, plan, validation.Warnings, file, path, xml, token);
    }

    private ToolCallResult PatchGraph(JsonElement args, CancellationToken token)
    {
        RequireFields(args, ["operations"], ["ghDocumentId", "ghxPath"]);
        var ops = args.GetProperty("operations");
        if (ops.ValueKind != JsonValueKind.Array || ops.GetArrayLength() is < 1 or > GhRecipeValidator.MaximumWires)
            throw Error("gh.invalidArguments");
        var patch = new GhPatchPlan(GraphInput<GhPatchOperation[]>(ops));
        if (args.TryGetProperty("ghxPath", out _) == args.TryGetProperty("ghDocumentId", out _)) throw Error("gh.invalidArguments");
        var compiler = new GhGraphCompiler();
        if (args.TryGetProperty("ghxPath", out _))
        {
            var path = Text(args, "ghxPath", 2048);
            var file = GraphFile(path);
            var original = file.Read();
            var recipe = compiler.ReadRecipe(new UTF8Encoding(false, true).GetString(original), locale);
            var updated = ResolveBindings(patch.Apply(recipe, locale));
            var validation = new GhRecipeValidator().Validate(updated, locale);
            if (!validation.IsValid) return Result(false, validation);
            var xml = compiler.CompileToGhx(updated, new GhAutoLayoutEngine().Layout(updated));
            ToolCallResult Report(bool finalized) => Result(true, new { patched = true, filePublished = true,
                liveApplied = false, ghDocumentId = (string?)null, ghxPath = path, nodeCount = updated.Nodes.Count,
                wireCount = updated.Wires.Count, validation.Warnings, recoveryPath = finalized ? null : file.RecoveryPath,
                finalizationDiagnostic = finalized ? null : "gh.fileFinalizationFailed" });
            var result = Report(true);
            var recovery = Report(false);
            token.ThrowIfCancellationRequested();
            return file.Publish(xml, original) ? result : recovery;
        }
        var document = ActiveDocument();
        RequireIdentity(document, Text(args, "ghDocumentId", 20));
        RequireIdle(document);
        var state = Managed(document);
        var current = CurrentRecipe(document, state);
        var next = ResolveBindings(patch.Apply(current, locale));
        var issues = new GhRecipeValidator().Validate(next, locale);
        if (!issues.IsValid) return Result(false, issues);
        var builder = Builder() ?? throw Error("gh.liveUnavailable");
        return CommitLiveGraph(builder, builder.Canvas!, document, state, compiler.CompileToLivePlan(next, new GhAutoLayoutEngine().Layout(next)),
            issues.Warnings, null, null, null, token);
    }

    private ManagedGraph Managed(object document) =>
        ManagedGraphs.TryGetValue(document, out var state) && state.RhinoSerial == host.DocumentSerial
            ? state : throw Error("gh.graphUnmanaged");

    private string GraphRevision(object document, bool ignoreControlValues = true)
    {
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var item in PersistentRevisions(Objects(document), ignoreControlValues, ignoreLayout: ignoreControlValues).OrderBy(x => x.ComponentId))
        {
            digest.AppendData(item.ComponentId.ToByteArray());
            digest.AppendData(Convert.FromHexString(item.StateHash));
        }
        return Convert.ToHexString(digest.GetHashAndReset());
    }

    private GhGraphRecipe CurrentRecipe(object document, ManagedGraph state)
    {
        if (GraphRevision(document) != state.Revision) throw Error("gh.documentChanged");
        var graph = ReadGraph(document, state.Plan);
        var values = graph.Parameters.ToDictionary(p => p.InstanceGuid);
        return state.Plan.Recipe with { Nodes = state.Plan.Nodes.Select(n =>
            !values.TryGetValue(n.InstanceGuid, out var p) ? n.Node : p.Kind switch
            {
                GhParameterKind.Slider => n.Node with { Slider = n.Node.Slider! with { Value = p.CurrentValue.GetDouble() } },
                GhParameterKind.Panel => n.Node with { PanelText = p.CurrentValue.GetString() },
                GhParameterKind.BooleanToggle => n.Node with { ToggleValue = p.CurrentValue.GetBoolean() }, _ => n.Node
            }).ToArray() };
    }

    private ToolCallResult CommitLiveGraph(GrasshopperGraphBuilder builder, object canvas, object? previous, ManagedGraph? old,
        GhLiveBuildPlan plan, IReadOnlyList<GhRecipeIssue> warnings, GrasshopperGraphFile? file, string? path, string? xml,
        CancellationToken token)
    {
        var document = old is null ? builder.NewDocument() : previous!;
        var runtime = RuntimeId(document);
        var modifiedBefore = Get<bool>(document, "IsModified");
        var server = builder.Server;
        var previousEnabled = previous is not null && Get<bool>(previous, "Enabled");
        var beforeCad = RhinoState();
        object? backup = null;
        object? candidate = null;
        object? checkpoint = null;
        string? originalRevision = null;
        object? undo = null;
        var published = false;
        var transfer = new GrasshopperGraphTransfer();
        var attached = false;
        var touched = new HashSet<Guid>();
        void AttributesChanged(object? sender, RhinoModifyObjectAttributesEventArgs e)
        {
            if (e.Document.RuntimeSerialNumber == host.DocumentSerial) touched.Add(e.RhinoObject.Id);
        }
        ManagedGraph? next = null;
        var title = GhI18n.Text("gh.transactionTitle", locale);
        ToolCallResult? committed = null;
        ToolCallResult? finalizationReceipt = null;
        Exception? primaryFailure = null;
        RhinoDoc.ModifyObjectAttributes += AttributesChanged;
        try
        {
            var transaction = host.BeginTransaction(title);
            committed = GrasshopperBatchTransaction.Execute(transaction, action => WhileDisabled(document, action, true),
                () =>
                {
                    host.BoundDocument();
                    if (old is null && !attached)
                    {
                        if (!ReferenceEquals(GetOptional(canvas, "Document"), previous)) throw Error("gh.documentChanged");
                        return;
                    }
                    RequireIdentity(document, runtime);
                    RequireIdle(document);
                },
                () =>
                {
                    if (old is null)
                    {
                        // Selecting a GH_Document calls NewSolution. Attach it while still empty.
                        Call(server, "AddDocument", document);
                        Set(canvas, "Document", document);
                        attached = true;
                        Set(document, "Enabled", false);
                        var props = Get<object>(document, "Properties");
                        Set(props, "ProjectFileName", plan.Recipe.Name);
                        Set(props, "Description", plan.Recipe.Description);
                    }
                    else
                    {
                        // Keep the original, solved GH objects (including their volatile caches) intact until commit.
                        if (GraphRevision(document) != old.Revision) throw Error("gh.documentChanged");
                        backup = builder.NewDocument();
                        Set(backup, "Enabled", false);
                        candidate = builder.NewDocument();
                        Set(candidate, "Enabled", false);
                        builder.Populate(candidate, plan, token);
                        undo = Call(Get<object>(document, "UndoUtil"), "CreateRemoveObjectEvent", title, Get<object>(document, "Objects"));
                        transfer.Replace(() =>
                        {
                            originalRevision = GraphRevision(document, ignoreControlValues: false);
                            checkpoint = builder.NewDocument();
                            Set(checkpoint, "Enabled", false);
                            CopyCheckpoint(document, checkpoint);
                            if (GraphRevision(checkpoint, ignoreControlValues: false) != originalRevision) throw Error("gh.readbackFailed");
                        }, () => MoveObjects(backup, document), () => MoveObjects(document, candidate));
                    }
                    if (old is null) builder.Populate(document, plan, token);
                    var addition = Call(Get<object>(document, "UndoUtil"), "CreateAddObjectEvent", title, Get<object>(document, "Objects"))!;
                    if (undo is null) undo = addition;
                    else foreach (var action in Enumerate(Get<object>(addition, "Actions"))) Call(undo, "AddAction", action);
                },
                () => SolveSilently(document, true),
                () =>
                {
                    var graph = ReadGraph(document, plan);
                    if (graph.Diagnostics.Any(d => d.Level == GhDiagnosticLevel.Error) || Get<object>(document, "SolutionState").ToString() != "PostProcess")
                        throw Error("gh.solveFailed");
                    builder.Verify(document, plan, graph);
                    Set(document, "IsModified", true);
                    next = new(host.DocumentSerial, plan, GraphRevision(document));
                    var afterCad = RhinoState();
                    var ids = afterCad.Keys.Except(beforeCad.Keys).Order().ToArray();
                    var changed = afterCad.Keys.Intersect(beforeCad.Keys).Where(id => touched.Contains(id) || afterCad[id] != beforeCad[id]).Order().ToArray();
                    var removed = beforeCad.Keys.Except(afterCad.Keys).Order().ToArray();
                    ToolCallResult Report(string? diagnostic) => Result(true, new { liveApplied = true, compiled = true,
                        patched = old is not null, ghDocumentId = runtime, exportPath = path, nodeCount = plan.Nodes.Count,
                        wireCount = plan.Wires.Count, warnings, graph, bakeTargets = plan.Recipe.BakeTargets ?? [],
                        contracts = plan.Recipe.Contracts ?? [], finalizationDiagnostic = diagnostic })
                        with { CreatedIds = ids, ModifiedIds = changed, DeletedIds = removed };
                    finalizationReceipt = Report("gh.finalizationFailed");
                    return (Report(null), finalizationReceipt);
                },
                () =>
                {
                    if (file is not null) { file.Publish(xml!, null); published = true; }
                    ManagedGraphs.AddOrUpdate(document, next!);
                },
                () =>
                {
                    var errors = new List<Exception>();
                    void Restore(Action action) { try { action(); } catch (Exception e) { errors.Add(e); } }
                    if (published) Restore(() => file!.UndoCreate(xml!));
                    if (old is null)
                    {
                        ManagedGraphs.Remove(document);
                        if (ReferenceEquals(GetOptional(canvas, "Document"), document))
                        {
                            Restore(() => RestoreCanvas(canvas, document, previous));
                        }
                    }
                    else
                    {
                        ManagedGraphs.AddOrUpdate(document, old);
                        transfer.Restore(
                            () => { foreach (var obj in Objects(document)) Call(document, "RemoveObject", obj, false); },
                            () => MoveObjects(document, backup!), () => MoveObjects(document, checkpoint!),
                            () => { if (GraphRevision(document, ignoreControlValues: false) != originalRevision) throw Error("gh.rollbackFailed"); });
                        Set(document, "IsModified", modifiedBefore);
                    }
                    if (errors.Count > 0) throw new AggregateException(errors);
                },
                () =>
                {
                    if (old is null && previous is not null && ReferenceEquals(previous, GetOptional(canvas, "Document")))
                        Set(previous, "Enabled", previousEnabled);
                    if (old is null && !ReferenceEquals(GetOptional(canvas, "Document"), previous) ||
                        old is not null && GraphRevision(document) != old.Revision) throw Error("gh.rollbackFailed");
                }, token, locale);
        }
        catch (Exception error)
        {
            primaryFailure = error;
            throw;
        }
        finally
        {
            var discard = old is null && !ManagedGraphs.TryGetValue(document, out _);
            committed = GrasshopperGraphFinalization.Finish(committed, finalizationReceipt, primaryFailure, locale,
                () =>
                {
                    // GH_UndoUtil.RecordEvent clears the existing redo stack. Only publish after Rhino commit.
                    if (committed is not null && (Call(Get<object>(document, "UndoUtil"), "RecordEvent", undo!) is not Guid guid ||
                        guid != Get<Guid>(undo!, "Guid"))) throw Error("gh.unsupportedApi");
                },
                () => RhinoDoc.ModifyObjectAttributes -= AttributesChanged,
                () => (candidate as IDisposable)?.Dispose(),
                () => (backup as IDisposable)?.Dispose(),
                () => (checkpoint as IDisposable)?.Dispose(),
                () => { if (discard) Call(server, "RemoveDocument", document); },
                () => { if (discard) (document as IDisposable)?.Dispose(); });
        }
        return committed!;
    }

    private void MoveObjects(object destination, object source)
    {
        if (Call(destination, "MergeDocument", source, false, false) is not true) throw Error("gh.readbackFailed");
    }

    private void CopyCheckpoint(object source, object copy)
    {
        // Read only into a new document. GH_Document.Read clears its destination's undo history.
        var chunk = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "GH_IO")?
            .GetType("GH_IO.Serialization.GH_LooseChunk")?.GetConstructor([typeof(string)])?.Invoke(["GraphRollback"])
            ?? throw Error("gh.unsupportedApi");
        try
        {
            if (Call(source, "Write", chunk) is not true || Call(copy, "Read", chunk) is not true) throw Error("gh.readbackFailed");
            var pairs = Objects(source).Select(obj => (Source: obj, Copy: FindObject(copy, Get<Guid>(obj, "InstanceGuid")))).ToArray();
            foreach (var (original, restored) in pairs)
            {
                if (IsType(original, "Grasshopper.Kernel.Special.GH_Panel")) GrasshopperGraphCheckpoint.RestorePanel(original, restored, locale);
                var copies = CheckpointParts(restored).ToDictionary(p => Get<Guid>(p, "InstanceGuid"));
                foreach (var part in CheckpointParts(original))
                {
                    var other = copies[Get<Guid>(part, "InstanceGuid")];
                    if (GetOptional(part, "VolatileData") is { } data)
                    {
                        var cached = Get<object>(other, "VolatileData");
                        Call(cached, "Clear");
                        Call(cached, "MergeStructure", Call(data, "ShallowDuplicate") ?? throw Error("gh.readbackFailed"));
                        if (Get<int>(data, "DataCount") != Get<int>(cached, "DataCount")) throw Error("gh.readbackFailed");
                    }
                    if (GetOptional(part, "Phase") is { } phase) Set(other, "Phase", phase);
                }
            }
            foreach (var (original, restored) in pairs)
            {
                if (original.GetType().FullName == "Grasshopper.Kernel.Components.GH_CustomPreviewComponent" &&
                    Get<object>(original, "Phase").ToString() == "Computed")
                {
                    // Compute only this stock component over the already collected input trees.
                    // Avoid CollectData, which can traverse sources and run a script component.
                    var phaseType = Get<object>(restored, "Phase").GetType();
                    Set(restored, "Phase", Enum.Parse(phaseType, "Collected"));
                    Call(restored, "ComputeData");
                    if (Get<object>(restored, "Phase").ToString() != "Computed" ||
                        !Equals(GetOptional(original, "ClippingBox"), GetOptional(restored, "ClippingBox")) ||
                        !PreviewColors(original).SequenceEqual(PreviewColors(restored))) throw Error("gh.readbackFailed");
                }
                RestoreMessages(original, restored);
            }
        }
        finally { (chunk as IDisposable)?.Dispose(); }
    }

    private static IEnumerable<object?> PreviewColors(object preview) => Enumerate(GetOptional(preview, "DisplayItems"))
        .Select(item => item.GetType().GetField("Colour")?.GetValue(item));

    private static object[] CheckpointParts(object obj) => GetOptional(obj, "Params") is { } parameters
        ? [obj, .. Enumerate(parameters)] : [obj];

    private void RestoreMessages(object source, object copy)
    {
        if (GetOptional(source, "RuntimeMessageLevel") is not { } level) return;
        var sources = CheckpointParts(source);
        var copies = CheckpointParts(copy).ToDictionary(p => Get<Guid>(p, "InstanceGuid"));
        foreach (var target in copies.Values) Call(target, "ClearRuntimeMessages");
        foreach (var severity in new[] { "Remark", "Warning", "Error" })
        {
            var flag = Enum.Parse(level.GetType(), severity);
            string[] Messages(object part) => Enumerate(Call(part, "RuntimeMessages", flag)).Cast<string>().ToArray();
            var aggregate = Messages(source);
            var children = sources.Skip(1).SelectMany(Messages).ToArray();
            foreach (var message in GrasshopperGraphCheckpoint.OwnMessages(aggregate, children, locale))
                Call(copy, "AddRuntimeMessage", flag, message);
            foreach (var child in sources.Skip(1))
                foreach (var message in Messages(child)) Call(copies[Get<Guid>(child, "InstanceGuid")], "AddRuntimeMessage", flag, message);
            if (!aggregate.SequenceEqual(Messages(copy), StringComparer.Ordinal)) throw Error("gh.readbackFailed");
        }
    }

    // GH_Canvas.Document enables the previous document and calls NewSolution itself. Simply setting
    // previous.Enabled=false before assigning would be undone by the setter. Restore the global switch
    // while the previous definition is disabled, then allow the caller to re-enable it after CAD rollback.
    private void RestoreCanvas(object canvas, object document, object? previous)
    {
        var property = canvas.GetType().GetProperty("Document") ?? throw Error("gh.unsupportedApi");
        if (previous is null) { property.SetValue(canvas, null); return; }
        var solutions = document.GetType().GetProperty("EnableSolutions", BindingFlags.Public | BindingFlags.Static)
            ?? throw Error("gh.unsupportedApi");
        var enabled = (bool)solutions.GetValue(null)!;
        try
        {
            solutions.SetValue(null, false);
            property.SetValue(canvas, previous);
        }
        finally
        {
            try { Set(previous, "Enabled", false); }
            finally { solutions.SetValue(null, enabled); }
        }
    }
}
