using System.Drawing;
using System.Runtime.CompilerServices;
using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Plugin.Host;

internal sealed partial class GrasshopperToolsAdapter
{
    private sealed record TidyOwnership(uint RhinoSerial);
    private static readonly ConditionalWeakTable<object, TidyOwnership> TidyGroups = new();

    private string? ArchivePath(JsonElement args)
    {
        var legacy = args.TryGetProperty("ghxPath", out _);
        if (args.TryGetProperty("ghPath", out _)) return legacy ? throw Error("gh.invalidArguments") : Text(args, "ghPath", 4096);
        return legacy ? Text(args, "ghxPath", 4096) : null;
    }

    internal ToolCallResult TidyCanvas(JsonElement args, CancellationToken token)
    {
        RequireFields(args, [], ["ghDocumentId", "ghPath", "ghxPath", "applyLayout", "renameGenericSliders", "expectedRevision"]);
        bool Flag(string key, bool fallback) => !args.TryGetProperty(key, out var v) ? fallback :
            v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : throw Error("gh.invalidArguments");
        var apply = Flag("applyLayout", false);
        var path = ArchivePath(args);
        if ((path is null) != args.TryGetProperty("ghDocumentId", out _) || path is not null && apply) throw Error("gh.invalidArguments");
        token.ThrowIfCancellationRequested();
        var document = path is null ? ActiveDocument() : null;
        if (document is not null)
        {
            RequireIdentity(document, Text(args, "ghDocumentId", 20));
            RequireIdle(document);
        }
        var revision = document is null ? null : ParameterRevision(document);
        if (apply) GhTidyRevision.Require(args, revision!, locale);
        var graph = document is null ? new GhxGraphParser().ParseFile(path!, locale) : ReadGraph(document);
        var plan = new GhCanvasTidyEngine().Plan(graph, Flag("renameGenericSliders", true), locale);
        var explanation = new GhGraphExplainer().Explain(graph, plan, locale);
        ToolCallResult Receipt(bool applied, string? finalizationDiagnostic = null) => Result(true, new
        {
            ghDocumentId = graph.RuntimeId, revision, applied, plan, explanation, explanation.MarkdownSummary,
            movedCount = plan.NodeMoves.Count, renamedCount = plan.NicknameSuggestions.Count, groupCount = plan.Groups.Count, finalizationDiagnostic
        });
        if (!apply) return Receipt(false);
        var committed = Receipt(true);
        var diagnostic = Receipt(true, "gh.finalizationFailed");
        return ApplyCanvasLayout(document!, graph, plan, revision!, committed, diagnostic, token);
    }

    private ToolCallResult ApplyCanvasLayout(object document, GhGraphSnapshot graph, GhTidyPlan plan, string approvedRevision, ToolCallResult result,
        ToolCallResult diagnostic, CancellationToken token)
    {
        var undoServer = Get<object>(document, "UndoServer");
        var publication = new GrasshopperTidyUndoPublication(() => Get<int>(undoServer, "RedoCount"), locale);
        publication.RequireEmptyRedo();
        var title = GhI18n.Text("gh.tidy.title", locale);
        var objects = Objects(document).ToDictionary(o => Get<Guid>(o, "InstanceGuid"));
        var revision = GraphRevision(document, ignoreControlValues: false);
        var modified = Get<bool>(document, "IsModified");
        var cad = RhinoState();
        bool CadUnchanged() => cad.OrderBy(pair => pair.Key).SequenceEqual(RhinoState().OrderBy(pair => pair.Key));
        void RequireOwner()
        {
            if (ManagedGraphs.TryGetValue(document, out var managed) && managed.RhinoSerial != host.DocumentSerial ||
                TidyGroups.TryGetValue(document, out var owned) && owned.RhinoSerial != host.DocumentSerial)
                throw Error("gh.documentChanged");
        }
        RequireOwner();
        ManagedGraphs.TryGetValue(document, out var oldManaged);
        if (oldManaged is not null && oldManaged.Revision != GraphRevision(document))
            throw Error("gh.documentChanged");
        TidyGroups.TryGetValue(document, out var prior);
        var documentId = Get<Guid>(document, "DocumentID");
        var oldGroups = GrasshopperTidyGroupOwnership.Recover(documentId, plan.Groups, objects,
            oldManaged?.Plan.Groups.Select(g => objects[g.InstanceGuid]) ?? [], obj => Get<Guid>(obj, "ComponentGuid"),
            obj => Get<string>(obj, "Description"), locale);
        var names = plan.NicknameSuggestions.ToDictionary(s => s.InstanceGuid);
        var expected = CanvasPersistentState(objects.Values.Except(oldGroups), names.Keys.ToHashSet());
        var newGroups = new List<object>();
        var undo = Get<object>(document, "UndoUtil");
        _ = Method(undoServer, "RemoveRecord", [Guid.Empty]);
        object? record = null;
        void Append(object next)
        {
            if (record is null) record = next;
            else foreach (var action in Enumerate(Get<object>(next, "Actions"))) Call(record, "AddAction", action);
        }
        // Serialize every original object while the canvas is intact. Unsupported third-party serialization fails before writes.
        var backups = objects.Values.ToDictionary(o => Get<Guid>(o, "InstanceGuid"), o =>
            Call(undo, "CreateGenericObjectEvent", title, o) ?? throw Error("gh.unsupportedApi"));
        foreach (var move in plan.NodeMoves) Append(Call(undo, "CreateGenericObjectEvent", title, objects[move.InstanceGuid]) ?? throw Error("gh.unsupportedApi"));
        foreach (var old in oldGroups) Append(Call(undo, "CreateRemoveObjectEvent", title, old) ?? throw Error("gh.unsupportedApi"));
        var originalPivots = plan.NodeMoves.ToDictionary(m => m.InstanceGuid,
            m => Get<PointF>(Get<object>(objects[m.InstanceGuid], "Attributes"), "Pivot"));
        var groupType = document.GetType().Assembly.GetType("Grasshopper.Kernel.Special.GH_Group") ?? throw Error("gh.unsupportedApi");
        foreach (var group in plan.Groups)
        {
            var native = Activator.CreateInstance(groupType) ?? throw Error("gh.unsupportedApi");
            Call(native, "NewInstanceGuid", group.InstanceGuid);
            Set(native, "NickName", group.Title);
            Set(native, "Description", GrasshopperTidyGroupOwnership.Marker(documentId, group.StageId));
            Set(native, "Colour", Color.FromArgb(96, ColorTranslator.FromHtml(group.ColorHex)));
            foreach (var id in group.NodeIds) Call(native, "AddObject", Guid.Parse(id));
            newGroups.Add(native);
        }
        var touched = false;
        var receipt = GrasshopperBatchTransaction.Execute(host.BeginTransaction(title), action => WhileDisabled(document, action, true),
            () => { RequireIdentity(document, graph.RuntimeId!); RequireIdle(document); RequireOwner(); },
            () =>
            {
                RequireRevision(document, approvedRevision);
                if (GraphRevision(document, false) != revision) throw Error("gh.documentChanged");
                publication.RequireEmptyRedo();
                touched = true;
                foreach (var old in oldGroups)
                    if (Call(document, "RemoveObject", old, false) is not true) throw Error("gh.readbackFailed");
                foreach (var move in plan.NodeMoves)
                {
                    token.ThrowIfCancellationRequested();
                    var obj = objects[move.InstanceGuid];
                    if (names.TryGetValue(move.InstanceGuid, out var suggestion)) Set(obj, "NickName", suggestion.SuggestedNickName);
                    var attributes = Get<object>(obj, "Attributes");
                    Call(attributes, "ExpireLayout"); Call(attributes, "PerformLayout");
                    var rect = Get<RectangleF>(attributes, "Bounds"); var pivot = Get<PointF>(attributes, "Pivot");
                    Place(attributes, new(pivot.X + (float)move.Bounds.X - rect.Left, pivot.Y + (float)move.Bounds.Y - rect.Top));
                }
                foreach (var native in newGroups)
                {
                    if (Call(document, "AddObject", native, false, int.MaxValue) is not true) throw Error("gh.readbackFailed");
                    Append(Call(undo, "CreateAddObjectEvent", title, native) ?? throw Error("gh.unsupportedApi"));
                }
                Set(document, "IsModified", true);
            }, () => { }, // Canvas changes never schedule or run a solution.
            () =>
            {
                var actual = Objects(document);
                if (!expected.SequenceEqual(CanvasPersistentState(actual.Except(newGroups), names.Keys.ToHashSet())) ||
                    !ReadGraph(document).Wires.SequenceEqual(graph.Wires) || !CadUnchanged()) throw Error("gh.readbackFailed");
                var bounds = new List<RectangleF>();
                foreach (var move in plan.NodeMoves)
                {
                    var obj = objects[move.InstanceGuid];
                    var rect = Get<RectangleF>(Get<object>(obj, "Attributes"), "Bounds");
                    if (rect.IsEmpty || Math.Abs(rect.Left - move.Bounds.X) > 1 || Math.Abs(rect.Top - move.Bounds.Y) > 1 ||
                        bounds.Any(rect.IntersectsWith) || names.TryGetValue(move.InstanceGuid, out var suggestion) &&
                        Get<string>(obj, "NickName") != suggestion.SuggestedNickName) throw Error("gh.readbackFailed");
                    bounds.Add(rect);
                }
                foreach (var (native, group) in newGroups.Zip(plan.Groups))
                    if (!actual.Contains(native) || !GrasshopperTidyGroupOwnership.Matches(documentId, group, Get<Guid>(native, "InstanceGuid"),
                        Get<Guid>(native, "ComponentGuid"), Get<string>(native, "Description")) ||
                        !Enumerate(Get<object>(native, "ObjectIDs")).Cast<Guid>().ToHashSet().SetEquals(group.NodeIds.Select(Guid.Parse)))
                        throw Error("gh.readbackFailed");
                return (result, diagnostic);
            }, () =>
            {
                publication.Publish(Get<Guid>(record!, "Guid"), () => Call(undo, "RecordEvent", record!) as Guid?);
                TidyGroups.AddOrUpdate(document, new(host.DocumentSerial));
                if (oldManaged is not null)
                {
                    var moves = plan.NodeMoves.ToDictionary(m => m.InstanceGuid);
                    var nodes = oldManaged.Plan.Nodes.Select(n => n with { Bounds = moves[n.InstanceGuid].Bounds,
                        Node = n.Node with { StageId = moves[n.InstanceGuid].StageId, NickName = Get<string>(objects[n.InstanceGuid], "NickName") } }).ToArray();
                    var nodeIds = nodes.ToDictionary(n => n.InstanceGuid, n => n.Node.Id);
                    var groups = plan.Groups.Select(g => g with { NodeIds = g.NodeIds.Select(id => nodeIds[Guid.Parse(id)]).ToArray() }).ToArray();
                    var recipe = oldManaged.Plan.Recipe with { Nodes = nodes.Select(n => n.Node).ToArray(), Stages = GhRecipeStage.Canonical };
                    ManagedGraphs.AddOrUpdate(document, oldManaged with { Revision = GraphRevision(document),
                        Plan = oldManaged.Plan with { Nodes = nodes, Groups = groups, Recipe = recipe } });
                }
            }, () => publication.Rollback(() =>
            {
                if (!touched) return;
                var current = Objects(document).ToHashSet();
                foreach (var native in newGroups.Where(current.Contains)) Call(document, "RemoveObject", native, false);
                foreach (var old in oldGroups.Where(o => !current.Contains(o))) Call(document, "AddObject", old, false, int.MaxValue);
                foreach (var move in plan.NodeMoves)
                {
                    var obj = objects[move.InstanceGuid];
                    if (names.TryGetValue(move.InstanceGuid, out var suggestion)) Set(obj, "NickName", suggestion.OldNickName);
                    Place(Get<object>(obj, "Attributes"), originalPivots[move.InstanceGuid]);
                }
                if (GraphRevision(document, false) != revision)
                    foreach (var backup in backups.Values) Call(backup, "Undo", document);
                Set(document, "IsModified", modified);
                if (oldManaged is not null) ManagedGraphs.AddOrUpdate(document, oldManaged);
                if (prior is null) TidyGroups.Remove(document); else TidyGroups.AddOrUpdate(document, prior);
            }, id => Call(undoServer, "RemoveRecord", id)), () => { if (GraphRevision(document, false) != revision || !CadUnchanged()) throw Error("gh.rollbackFailed"); }, token, locale);
        try
        {
            if (Builder()?.Canvas is { } canvas) Call(canvas, "Invalidate");
        }
        catch (Exception) { return diagnostic; }
        return receipt;
    }

    private void Place(object attributes, PointF pivot)
    {
        Set(attributes, "Pivot", pivot); Call(attributes, "ExpireLayout"); Call(attributes, "PerformLayout");
    }

    private GrasshopperPersistentRevision[] CanvasPersistentState(IEnumerable<object> objects, HashSet<Guid> renamed)
        => PersistentRevisions(objects, canvasRenameIds: renamed).OrderBy(r => r.ComponentId).ToArray();
}
