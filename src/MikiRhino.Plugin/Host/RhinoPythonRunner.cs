using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MikiRhino.Host.Abstractions;
using Rhino;
using Rhino.DocObjects;
using Rhino.DocObjects.Tables;
using Rhino.Runtime;
using Rhino.Geometry;

namespace MikiRhino.Plugin.Host;

/// <summary>Executes explicitly approved Python with a bound document. This is not an arbitrary-code sandbox.</summary>
public sealed partial class RhinoPythonRunner(RhinoCadHost host, string locale = "en", RhinoPreviewConduit? preview = null)
{
    private const int MaximumOutputCharacters = 65536;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public ToolCallResult Execute(string code, CancellationToken cancellationToken = default) =>
        ExecuteCore(code, "{}", readOnly: false, cancellationToken);

    public ToolCallResult ExecuteSkill(PythonSkillDispatch skill, JsonElement arguments, CancellationToken cancellationToken = default,
        bool previewOnly = false, IReadOnlyList<Guid>? replacementIds = null, string? expectedScriptHash = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var prepared = PythonParameterInvocation.Prepare(skill, arguments, replacementIds, expectedScriptHash, locale);
        return ExecuteCore(prepared.Code, prepared.ArgumentJson, skill.ReadOnly, cancellationToken,
            previewOnly, prepared.ReplacementIds, prepared.ScriptHash);
    }

    private ToolCallResult ExecuteCore(string code, string argumentJson, bool readOnly, CancellationToken cancellationToken,
        bool previewOnly = false, IReadOnlyList<Guid>? replacementIds = null, string? scriptHash = null)
    {
        var document = host.BoundDocument();
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(code) || code.Length > PythonSkillDispatch.MaximumScriptCharacters)
            throw HostMessages.Error("host.invalidArguments", locale);
        if (ImplicitDocumentOrUndoApi().IsMatch(code) || RebindDocument().IsMatch(code))
            throw HostMessages.Error("host.explicitDocumentRequired", locale);
        var replacements = replacementIds?.ToArray() ?? [];
        if (previewOnly && preview is null)
            throw HostMessages.Error("host.invalidArguments", locale);
        foreach (var id in replacements)
        {
            var obj = host.FindObject(id);
            if (obj.IsLocked || obj.IsReference || obj.IsInstanceDefinitionGeometry || document.Layers[obj.Attributes.LayerIndex].IsLocked)
                throw HostMessages.Error("host.invalidArguments", locale);
        }
        var python = PythonScript.Create() ?? throw HostMessages.Error("host.pythonUnavailable", locale);
        var previousScriptContext = python.ScriptContextDoc;
        var beforeGeometry = previewOnly ? ParameterPreviewGeometry.Snapshot(document) : null;
        using var transaction = previewOnly
            ? RhinoTransactionScope.BeginPreview(host, HostMessages.Text("host.transactionTitle", locale))
            : host.BeginTransaction(HostMessages.Text("host.transactionTitle", locale));
        using var previewGeometry = new ParameterPreviewGeometry(locale);
        var before = RhinoCadHost.Objects(document).ToDictionary(obj => obj.Id, obj => obj.RuntimeSerialNumber);
        var modified = new HashSet<Guid>();
        var deletedGeometry = new Dictionary<Guid, GeometryBase>();
        var output = new StringBuilder();
        var outputTruncated = false;
        var mutationObserved = false;
        void Observe(RhinoDoc? changedDocument)
        {
            if (changedDocument?.RuntimeSerialNumber == host.DocumentSerial) mutationObserved = true;
        }
        void OnObject(object? sender, RhinoObjectEventArgs args) => Observe(args.TheObject.Document);
        void OnDocument(object? sender, DocumentEventArgs args) => Observe(args.Document);
        void OnTable(object? sender, EventArgs args) => Observe(args switch
        {
            LayerTableEventArgs table => table.Document, LinetypeTableEventArgs table => table.Document,
            HatchPatternTableEventArgs table => table.Document, DimStyleTableEventArgs table => table.Document,
            InstanceDefinitionTableEventArgs table => table.Document, LightTableEventArgs table => table.Document,
            MaterialTableEventArgs table => table.Document, GroupTableEventArgs table => table.Document,
            _ => null
        });
        void OnReplace(object? sender, RhinoReplaceObjectEventArgs args)
        {
            Observe(args.Document);
            if (args.Document.RuntimeSerialNumber == host.DocumentSerial) modified.Add(args.ObjectId);
        }
        void OnAttributes(object? sender, RhinoModifyObjectAttributesEventArgs args)
        {
            Observe(args.Document);
            if (args.Document.RuntimeSerialNumber == host.DocumentSerial) modified.Add(args.RhinoObject.Id);
        }
        void OnDelete(object? sender, RhinoObjectEventArgs args)
        {
            Observe(args.TheObject.Document);
            if (args.TheObject.Document?.RuntimeSerialNumber != host.DocumentSerial) return;
            var copy = args.TheObject.Geometry.Duplicate();
            if (deletedGeometry.Remove(args.ObjectId, out var previous)) previous.Dispose();
            deletedGeometry[args.ObjectId] = copy;
        }
        RhinoDoc.AddRhinoObject += OnObject;
        RhinoDoc.UndeleteRhinoObject += OnObject;
        RhinoDoc.DocumentPropertiesChanged += OnDocument;
        RhinoDoc.LayerTableEvent += OnTable;
        RhinoDoc.LinetypeTableEvent += OnTable;
        RhinoDoc.HatchPatternTableEvent += OnTable;
        RhinoDoc.DimensionStyleTableEvent += OnTable;
        RhinoDoc.InstanceDefinitionTableEvent += OnTable;
        RhinoDoc.LightTableEvent += OnTable;
        RhinoDoc.MaterialTableEvent += OnTable;
        RhinoDoc.GroupTableEvent += OnTable;
        RhinoDoc.DeleteRhinoObject += OnDelete;
        RhinoDoc.ReplaceRhinoObject += OnReplace;
        RhinoDoc.ModifyObjectAttributes += OnAttributes;
        ToolCallResult result;
        Exception? primaryFailure = null;
        try
        {
            // The host-issued card owns these outputs. Delete and rebuild them within this same undo record.
            foreach (var id in replacements)
            {
                cancellationToken.ThrowIfCancellationRequested();
                host.BoundDocument();
                if (!document.Objects.Delete(id, quiet: true)) throw HostMessages.Error("host.objectMissing", locale);
            }
            python.SetVariable("__rhino_doc__", document);
            // Bind even incidental interpreter internals explicitly; user scripts cannot use implicit document APIs.
            python.ScriptContextDoc = document;
            python.SetVariable("__miki_args_json__", argumentJson);
            var started = Stopwatch.GetTimestamp();
            python.SetVariable("__miki_check__", (Action)(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                host.BoundDocument();
                PythonSkillDispatch.RequireReadOnlyUnchanged(readOnly, mutationObserved, locale);
                // Never pump UI messages inside an undo batch: manual edits must not join this transaction.
                // The trace bounds Python loops; native Rhino calls remain cancellable when they return.
                if (Stopwatch.GetElapsedTime(started).TotalSeconds > 30)
                    throw HostMessages.Error("host.pythonSkill.timeLimit", locale);
            }));
            python.Output = text =>
            {
                var available = MaximumOutputCharacters - output.Length;
                if (text.Length > available) outputTruncated = true;
                if (available > 0) output.Append(text.AsSpan(0, Math.Min(text.Length, available)));
            };
            var script = PythonSkillDispatch.ArgumentsInitialization + "import sys as __miki_sys\n" +
                "def __miki_trace(frame, event, arg):\n    __miki_check__()\n    return __miki_trace\n" +
                "__miki_previous_trace = __miki_sys.gettrace()\n" +
                "def __miki_run():\n" +
                string.Join("\n", code.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n')
                    .Split('\n').Select(line => "    " + line)) +
                "\n__miki_sys.settrace(__miki_trace)\ntry:\n    __miki_run()\nfinally:\n    __miki_sys.settrace(__miki_previous_trace)\n";
            var executed = python.ExecuteScript(script);
            cancellationToken.ThrowIfCancellationRequested();
            PythonSkillDispatch.RequireReadOnlyUnchanged(readOnly, mutationObserved, locale);
            if (Stopwatch.GetElapsedTime(started).TotalSeconds > 30)
                throw HostMessages.Error("host.pythonSkill.timeLimit", locale);
            if (!executed) throw HostMessages.Error("host.pythonFailed", locale);
            host.BoundDocument();
            var after = RhinoCadHost.Objects(document).ToDictionary(obj => obj.Id, obj => obj.RuntimeSerialNumber);
            var createdIds = after.Keys.Except(before.Keys).Order().ToArray();
            var deletedIds = before.Keys.Except(after.Keys).Order().ToArray();
            var modifiedIds = after.Keys.Intersect(before.Keys)
                .Where(id => modified.Contains(id) || before[id] != after[id]).Order().ToArray();
            PythonSkillDispatch.RequireReadOnlyUnchanged(readOnly,
                mutationObserved || createdIds.Length != 0 || deletedIds.Length != 0 || modifiedIds.Length != 0, locale);
            if (previewOnly)
            {
                foreach (var id in createdIds) previewGeometry.Add(id, PreviewKind.Add, host.FindObject(id).Geometry);
                foreach (var id in modifiedIds) previewGeometry.Add(id, PreviewKind.Modify, host.FindObject(id).Geometry);
                foreach (var id in deletedIds)
                    previewGeometry.Add(id, PreviewKind.Delete, deletedGeometry.GetValueOrDefault(id) ?? throw HostMessages.Error("host.previewGeometry", locale));
            }
            else foreach (var id in deletedIds)
                if (deletedGeometry.TryGetValue(id, out var geometry)) preview?.RememberDeleted(id, geometry);
            var content = new Dictionary<string, object?>
            {
                ["message"] = HostMessages.Text("host.pythonCompleted", locale),
                ["output"] = output.ToString(), ["outputTruncated"] = outputTruncated
            };
            if (scriptHash is not null) content["scriptHash"] = scriptHash;
            if (previewOnly) { content["preview"] = true; content["applied"] = false; content["capturedGeometryCount"] = previewGeometry.Count; }
            result = new(true, JsonSerializer.Serialize(content, JsonOptions),
                CreatedIds: previewOnly ? null : createdIds, ModifiedIds: previewOnly ? null : modifiedIds, DeletedIds: previewOnly ? null : deletedIds);
        }
        catch (OperationCanceledException exception) { primaryFailure = exception; throw; }
        catch (Exception exception)
        {
            // Python stack traces can contain complete generated scripts and paths. Do not forward or log them.
            primaryFailure = cancellationToken.IsCancellationRequested ? new OperationCanceledException(cancellationToken)
                : exception.Data["i18nKey"] is not null ? exception : HostMessages.Error("host.pythonFailed", locale);
            throw primaryFailure;
        }
        finally
        {
            var cleanupFailed = false;
            void Cleanup(Action action)
            {
                try { action(); }
                catch (Exception) { cleanupFailed = true; }
            }
            Cleanup(() => RhinoDoc.AddRhinoObject -= OnObject);
            Cleanup(() => RhinoDoc.UndeleteRhinoObject -= OnObject);
            Cleanup(() => RhinoDoc.DocumentPropertiesChanged -= OnDocument);
            Cleanup(() => RhinoDoc.LayerTableEvent -= OnTable);
            Cleanup(() => RhinoDoc.LinetypeTableEvent -= OnTable);
            Cleanup(() => RhinoDoc.HatchPatternTableEvent -= OnTable);
            Cleanup(() => RhinoDoc.DimensionStyleTableEvent -= OnTable);
            Cleanup(() => RhinoDoc.InstanceDefinitionTableEvent -= OnTable);
            Cleanup(() => RhinoDoc.LightTableEvent -= OnTable);
            Cleanup(() => RhinoDoc.MaterialTableEvent -= OnTable);
            Cleanup(() => RhinoDoc.GroupTableEvent -= OnTable);
            Cleanup(() => RhinoDoc.DeleteRhinoObject -= OnDelete);
            Cleanup(() => RhinoDoc.ReplaceRhinoObject -= OnReplace);
            Cleanup(() => RhinoDoc.ModifyObjectAttributes -= OnAttributes);
            foreach (var geometry in deletedGeometry.Values) Cleanup(geometry.Dispose);
            Cleanup(() => python.Output = static _ => { });
            Cleanup(() => python.RemoveVariable("__rhino_doc__"));
            foreach (var name in new[] { "__miki_check__", "__miki_args_json__", "__miki_args__", "__miki_json",
                "__miki_sys", "__miki_trace", "__miki_previous_trace", "__miki_run" })
                Cleanup(() => python.RemoveVariable(name));
            Cleanup(() => python.ScriptContextDoc = previousScriptContext);
            if (cleanupFailed)
            {
                var cleanup = HostMessages.Error("host.pythonCleanupFailed", locale);
                if (primaryFailure is null) throw cleanup;
                var failure = new AggregateException(cleanup.Message, primaryFailure, cleanup);
                failure.Data["i18nKey"] = "host.pythonCleanupFailed";
                throw failure;
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        host.BoundDocument();
        if (previewOnly)
            ParameterPreviewFinalization.Finish(transaction,
                () => { host.BoundDocument(); ParameterPreviewGeometry.VerifyRestored(document, beforeGeometry!, locale); },
                () => previewGeometry.Publish(preview!), cancellationToken);
        else { document.Views.Redraw(); transaction.Complete(); }
        return result;
    }

    [GeneratedRegex(@"\b(?:scriptcontext|rhinoscriptsyntax|RhinoDoc|ActiveDoc|RunScript|BeginUndoRecord|EndUndoRecord|UndoRecordingEnabled|Undo|Redo)\b|__miki_(?!args__\b)", RegexOptions.CultureInvariant)]
    private static partial Regex ImplicitDocumentOrUndoApi();

    [GeneratedRegex(@"(?m)(?:^|[;\s])(?:del\s+__rhino_doc__\b|__rhino_doc__\s*(?:[+*/%-]?=(?!=)|:=))", RegexOptions.CultureInvariant)]
    private static partial Regex RebindDocument();
}
