using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MikiRhino.Host.Abstractions;
using Rhino;
using Rhino.DocObjects;
using Rhino.Runtime;
using Rhino.Geometry;

namespace MikiRhino.Plugin.Host;

/// <summary>Executes explicitly approved Python with a bound document. This is not an arbitrary-code sandbox.</summary>
public sealed partial class RhinoPythonRunner(RhinoCadHost host, string locale = "en", RhinoPreviewConduit? preview = null)
{
    private const int MaximumOutputCharacters = 65536;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public ToolCallResult Execute(string code, CancellationToken cancellationToken = default)
    {
        var document = host.BoundDocument();
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(code) || code.Length > 262144)
            throw HostMessages.Error("host.invalidArguments", locale);
        if (ImplicitDocumentOrUndoApi().IsMatch(code) || RebindDocument().IsMatch(code))
            throw HostMessages.Error("host.explicitDocumentRequired", locale);
        var python = PythonScript.Create() ?? throw HostMessages.Error("host.pythonUnavailable", locale);
        var previousScriptContext = python.ScriptContextDoc;
        using var transaction = host.BeginTransaction(HostMessages.Text("host.transactionTitle", locale));
        var before = RhinoCadHost.Objects(document).ToDictionary(obj => obj.Id, obj => obj.RuntimeSerialNumber);
        var modified = new HashSet<Guid>();
        var deletedGeometry = new Dictionary<Guid, GeometryBase>();
        var output = new StringBuilder();
        var outputTruncated = false;
        void OnReplace(object? sender, RhinoReplaceObjectEventArgs args)
        {
            if (args.Document.RuntimeSerialNumber == host.DocumentSerial) modified.Add(args.ObjectId);
        }
        void OnAttributes(object? sender, RhinoModifyObjectAttributesEventArgs args)
        {
            if (args.Document.RuntimeSerialNumber == host.DocumentSerial) modified.Add(args.RhinoObject.Id);
        }
        void OnDelete(object? sender, RhinoObjectEventArgs args)
        {
            if (args.TheObject.Document?.RuntimeSerialNumber != host.DocumentSerial) return;
            var copy = args.TheObject.Geometry.Duplicate();
            if (deletedGeometry.Remove(args.ObjectId, out var previous)) previous.Dispose();
            deletedGeometry[args.ObjectId] = copy;
        }
        RhinoDoc.DeleteRhinoObject += OnDelete;
        RhinoDoc.ReplaceRhinoObject += OnReplace;
        RhinoDoc.ModifyObjectAttributes += OnAttributes;
        ToolCallResult result;
        Exception? primaryFailure = null;
        try
        {
            python.SetVariable("__rhino_doc__", document);
            // Bind even incidental interpreter internals explicitly; user scripts cannot use implicit document APIs.
            python.ScriptContextDoc = document;
            var lastPump = Stopwatch.GetTimestamp();
            python.SetVariable("__miki_check__", (Action)(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                host.BoundDocument();
                if (Stopwatch.GetElapsedTime(lastPump).TotalMilliseconds >= 50)
                {
                    lastPump = Stopwatch.GetTimestamp();
                    // The owned modal panel isolates document editing while Stop/approval messages are pumped.
                    RhinoApp.Wait();
                    cancellationToken.ThrowIfCancellationRequested();
                    host.BoundDocument();
                }
            }));
            python.Output = text =>
            {
                var available = MaximumOutputCharacters - output.Length;
                if (text.Length > available) outputTruncated = true;
                if (available > 0) output.Append(text.AsSpan(0, Math.Min(text.Length, available)));
            };
            var script = "import sys as __miki_sys\n" +
                "def __miki_trace(frame, event, arg):\n    __miki_check__()\n    return __miki_trace\n" +
                "__miki_previous_trace = __miki_sys.gettrace()\n" +
                "def __miki_run():\n" +
                string.Join("\n", code.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n')
                    .Split('\n').Select(line => "    " + line)) +
                "\n__miki_sys.settrace(__miki_trace)\ntry:\n    __miki_run()\nfinally:\n    __miki_sys.settrace(__miki_previous_trace)\n";
            var executed = python.ExecuteScript(script);
            cancellationToken.ThrowIfCancellationRequested();
            if (!executed) throw HostMessages.Error("host.pythonFailed", locale);
            host.BoundDocument();
            var after = RhinoCadHost.Objects(document).ToDictionary(obj => obj.Id, obj => obj.RuntimeSerialNumber);
            var createdIds = after.Keys.Except(before.Keys).Order().ToArray();
            var deletedIds = before.Keys.Except(after.Keys).Order().ToArray();
            var modifiedIds = after.Keys.Intersect(before.Keys)
                .Where(id => modified.Contains(id) || before[id] != after[id]).Order().ToArray();
            foreach (var id in deletedIds)
                if (deletedGeometry.TryGetValue(id, out var geometry)) preview?.RememberDeleted(id, geometry);
            result = new(true, JsonSerializer.Serialize(new
            {
                message = HostMessages.Text("host.pythonCompleted", locale),
                output = output.ToString(), outputTruncated
            }, JsonOptions), CreatedIds: createdIds, ModifiedIds: modifiedIds, DeletedIds: deletedIds);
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
            Cleanup(() => RhinoDoc.DeleteRhinoObject -= OnDelete);
            Cleanup(() => RhinoDoc.ReplaceRhinoObject -= OnReplace);
            Cleanup(() => RhinoDoc.ModifyObjectAttributes -= OnAttributes);
            foreach (var geometry in deletedGeometry.Values) Cleanup(geometry.Dispose);
            Cleanup(() => python.Output = static _ => { });
            Cleanup(() => python.RemoveVariable("__rhino_doc__"));
            Cleanup(() => python.RemoveVariable("__miki_check__"));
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
        document.Views.Redraw();
        transaction.Complete();
        return result;
    }

    [GeneratedRegex(@"\b(?:scriptcontext|rhinoscriptsyntax|RhinoDoc|ActiveDoc|RunScript|BeginUndoRecord|EndUndoRecord|UndoRecordingEnabled|Undo|Redo)\b|__miki_", RegexOptions.CultureInvariant)]
    private static partial Regex ImplicitDocumentOrUndoApi();

    [GeneratedRegex(@"(?m)(?:^|[;\s])(?:del\s+__rhino_doc__\b|__rhino_doc__\s*(?:[+*/%-]?=(?!=)|:=))", RegexOptions.CultureInvariant)]
    private static partial Regex RebindDocument();
}
