using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MikiRhino.Host.Abstractions;
using MikiRhino.Host.Abstractions.Diagnostics;
using MikiRhino.OpenBim;
using MikiRhino.Plugin.Host;
using MikiRhino.Plugin.UI;
using MikiRhino.Tools.Drawing;
using MikiRhino.Tools.Sync;
using Rhino;
using Rhino.Commands;
using Rhino.DocObjects;
using Rhino.Geometry;
using Rhino.Input;
using Rhino.Input.Custom;

namespace MikiRhino.Plugin.Commands;

[Guid("cdbb0414-852b-4c67-b252-b5dc12abb947")]
[CommandStyle(Style.DoNotRepeat | Style.NotUndoable)]
public sealed class MikiRhinoSelfTestCommand : Command
{
    private static bool _pending;
    public override string EnglishName => "MikiRhinoSelfTest";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        var locale = CultureInfo.CurrentUICulture.Name == "zh-CN" ? "zh-CN" : "en";
        if (_pending) { Say("selfTest.busy", locale); return Result.Failure; }
        var allow = new OptionToggle(false, SelfTestI18n.Text("selfTest.no", locale), SelfTestI18n.Text("selfTest.yes", locale));
        var reportPath = "";
        if (mode == RunMode.Scripted)
        {
            using var options = new GetOption();
            options.SetCommandPrompt(SelfTestI18n.Text("selfTest.options", locale));
            options.AcceptNothing(true);
            options.AddOptionToggle("AllowNonEmpty", ref allow);
            var pathOption = options.AddOption("ReportPath");
            while (true)
            {
                var result = options.Get();
                if (result == GetResult.Nothing) break;
                if (result != GetResult.Option) return options.CommandResult();
                if (options.OptionIndex() == pathOption && RhinoGet.GetString(SelfTestI18n.Text("selfTest.reportPath", locale), true, ref reportPath) != Result.Success)
                    return Result.Cancel;
            }
        }
        if (RhinoDoc.ActiveDoc?.RuntimeSerialNumber != doc.RuntimeSerialNumber ||
            !SelfTestGuard.CanRun(doc.Modified, Objects(doc).Length, allow.CurrentValue))
        { Say("selfTest.refused", locale); return Result.Failure; }
        if (reportPath.Length != 0 && (!Path.IsPathFullyQualified(reportPath) ||
                Path.GetExtension(reportPath).ToLowerInvariant() is not (".json" or ".md") || File.Exists(reportPath)))
        { Say("selfTest.invalidPath", locale); return Result.Failure; }

        var serial = doc.RuntimeSerialNumber;
        var allowNonEmpty = allow.CurrentValue;
        // Rhino commands own an implicit Undo record. Run only once that record has closed;
        // never close someone else's record or pump messages inside a native transaction.
        _pending = true;
        void OnIdle(object? sender, EventArgs args)
        {
            if (InCommand()) return;
            RhinoApp.Idle -= OnIdle;
            try
            {
                var bound = RhinoCadHost.RequireDocument(serial, locale);
                if (!SelfTestGuard.CanRun(bound.Modified, Objects(bound).Length, allowNonEmpty))
                { Say("selfTest.refused", locale); return; }
                var report = RunSuite(bound, locale);
                RhinoApp.WriteLine(report.ToMarkdown(locale));
                if (reportPath.Length != 0)
                {
                    try { report.WriteTo(reportPath, locale); Say("selfTest.saved", locale); }
                    catch (Exception) { Say("selfTest.reportFailed", locale); }
                }
            }
            catch (Exception) { Say("selfTest.failed", locale); }
            finally { _pending = false; }
        }
        RhinoApp.Idle += OnIdle;
        Say("selfTest.queued", locale);
        return Result.Success; // The printed/report result, not this scheduling receipt, is the UAT result.
    }

    private static SelfTestSuiteReport RunSuite(RhinoDoc doc, string locale)
    {
        var clock = Stopwatch.StartNew();
        var initial = Objects(doc);
        var fingerprint = Fingerprint(doc);
        var wasModified = doc.Modified;
        var steps = new List<SelfTestStepResult>();
        using var host = new RhinoCadHost(doc.RuntimeSerialNumber, locale);
        using var preview = new RhinoPreviewConduit(doc.RuntimeSerialNumber, locale);
        var tools = new InProcessCadTools(host, preview, locale);
        var context = new ToolExecutionContext(doc.RuntimeSerialNumber);
        ITransactionScope? geometryScope = null;
        var boxId = Guid.Empty;
        SelfTestHostInfo? info = null;
        bool Check(int number, string failureKey, Action action, bool prerequisite = true)
        {
            if (!prerequisite)
            { steps.Add(new(number, SelfTestStepStatus.Skipped, 0, "selfTest.prerequisiteFailed")); return false; }
            var elapsed = Stopwatch.StartNew();
            try { action(); steps.Add(new(number, SelfTestStepStatus.Passed, elapsed.ElapsedMilliseconds)); return true; }
            catch (Exception) { steps.Add(new(number, SelfTestStepStatus.Failed, elapsed.ElapsedMilliseconds, failureKey)); return false; }
        }

        var hostOk = Check(1, "selfTest.hostFailed", () =>
        {
            Require(doc.CurrentUndoRecordSerialNumber == 0 && doc.UndoRecordingEnabled);
            Require(RhinoApp.Version.Major is 8 or 9 && (RhinoApp.Version.Major > 8 || RhinoApp.Version.Minor >= 20));
            Require(System.Environment.Version.Major >= 8 && doc.ModelAbsoluteTolerance > 0 && double.IsFinite(doc.ModelAbsoluteTolerance));
            Require(doc.ModelUnitSystem != UnitSystem.None && doc.Views.ActiveView is not null);
            info = new(RhinoApp.Version.ToString(), RuntimeInformation.FrameworkDescription,
                typeof(RhinoDoc).Assembly.GetName().Version?.ToString() ?? "unknown",
#if RHINO9
                "rh9",
#else
                "rh8",
#endif
                doc.ModelUnitSystem.ToString(), doc.ModelAbsoluteTolerance, doc.RuntimeSerialNumber);
        });

        var geometryOk = Check(2, "selfTest.geometryFailed", () =>
        {
            var side = Math.Max(1, doc.ModelAbsoluteTolerance * 100);
            Require(double.IsFinite(side * side * side));
            geometryScope = host.BeginTransaction("MikiRhinoSelfTest");
            using var brep = new Box(Plane.WorldXY, new Interval(0, side), new Interval(0, side), new Interval(0, side)).ToBrep();
            Require(brep is { IsValid: true, IsSolid: true });
            boxId = doc.Objects.AddBrep(brep);
            Require(boxId != Guid.Empty);
            var result = tools.InvokeAsync("inspect_geometry", JsonSerializer.SerializeToElement(new { objectId = boxId }), context).GetAwaiter().GetResult();
            Require(result.Success);
            using var readback = JsonDocument.Parse(result.ContentText);
            var data = readback.RootElement;
            Require(data.GetProperty("isValid").GetBoolean() && data.GetProperty("isSolid").GetBoolean() && data.GetProperty("isClosed").GetBoolean());
            Require(data.GetProperty("geometryType").GetString() == "Brep");
            var measured = data.GetProperty("volume").GetDouble();
            Require(double.IsFinite(measured) && Math.Abs(measured - side * side * side) <= side * side * side * 1e-8);
        }, hostOk);

        Check(3, "selfTest.previewFailed", () =>
        {
            preview.SetPreview([new(boxId, PreviewKind.Add)]);
            Require(preview.Enabled && preview.Items.Count == 1);
            preview.Highlight(boxId);
            Require(preview.Items.Any(item => item.Kind == PreviewKind.Highlight && item.ObjectId == boxId));
            preview.Clear();
            Require(!preview.Enabled && preview.Items.Count == 0);
        }, geometryOk);

        // Always attempt the owned scope's rollback, including after failed geometry/preview checks.
        var rollbackOk = Check(4, "selfTest.rollbackFailed", () =>
        {
            try { geometryScope?.Dispose(); }
            finally { geometryScope = null; preview.Clear(); }
            Require(geometryOk && doc.CurrentUndoRecordSerialNumber == 0 && Objects(doc).Length == initial.Length && Fingerprint(doc) == fingerprint);
            Require(boxId != Guid.Empty && doc.Objects.FindId(boxId) is not { IsDeleted: false });
        }, hostOk);

        Check(5, "selfTest.pythonFailed", () =>
        {
            uint completedRecord = 0;
            void OnUndo(object? sender, UndoRedoEventArgs args)
            {
                if (RhinoDoc.ActiveDoc?.RuntimeSerialNumber == doc.RuntimeSerialNumber && args.IsEndRecording)
                    completedRecord = args.UndoSerialNumber;
            }
            UndoRedo += OnUndo;
            var before = doc.NextUndoRecordSerialNumber;
            try
            {
                var sentinel = "MIKI_SELFTEST_BOUND_" + doc.RuntimeSerialNumber.ToString(CultureInfo.InvariantCulture);
                var code = $"assert __rhino_doc__.RuntimeSerialNumber == {doc.RuntimeSerialNumber}\nprint('{sentinel}')";
                var result = new RhinoPythonRunner(host, locale).Execute(code);
                // Only undo the record just observed closing in our synchronous Python invocation,
                // then close the modelessly opened Undo record cleanly so the document remains unmodified.
                Require(completedRecord == before && doc.CurrentUndoRecordSerialNumber == 0 && doc.NextUndoRecordSerialNumber == before + 1);
                RhinoTransactionScope.UndoModeless(doc, doc.RuntimeSerialNumber, discardRedo: true, locale);
                Require(result.Success && result.CreatedIds?.Count == 0 && result.ModifiedIds?.Count == 0 && result.DeletedIds?.Count == 0);
                using var output = JsonDocument.Parse(result.ContentText);
                Require(output.RootElement.GetProperty("output").GetString()?.Contains(sentinel, StringComparison.Ordinal) == true);
                Require(Fingerprint(doc) == fingerprint);
            }
            finally { UndoRedo -= OnUndo; }
        }, rollbackOk);

        Check(6, "selfTest.adaptersFailed", () =>
        {
            var beforeUndo = doc.NextUndoRecordSerialNumber;
            // No optional IFC runtime scan or cloud/provider initialization is needed for these probes.
            var catalog = OpenBimToolDefinitions.ForLocale(locale).Concat(SyncToolDefinitions.ForLocale(locale))
                .Concat(DrawingToolDefinitions.ForLocale(locale)).ToArray();
            foreach (var name in new[] { "openbim_catalog", "sync_audit_scene", "drawing_create_section_cut" })
                Require(catalog.Single(tool => tool.Name == name).Parameters.GetProperty("type").GetString() == "object");
            using var openbim = JsonDocument.Parse(Invoke("openbim_catalog", new { topic = "tools" }).ContentText);
            Require(openbim.RootElement.GetProperty("topics").GetArrayLength() > 0);
            using var sync = JsonDocument.Parse(Invoke("sync_audit_scene", new { }).ContentText);
            Require(sync.RootElement.GetProperty("invalidObjects").ValueKind == JsonValueKind.Array);
            // Both positions satisfy the JSON shape but are mutually exclusive in the native adapter.
            // This exercises DrawingToolsAdapter's dry rejection before it can write a clipping plane.
            var drawing = tools.InvokeAsync("drawing_create_section_cut", JsonSerializer.SerializeToElement(new
            { name = "MikiRhinoSelfTest", plane = "xy", direction = "positive", widthM = 1, heightM = 1, elevationM = 0, offsetM = 0 }), context).GetAwaiter().GetResult();
            using var rejection = JsonDocument.Parse(drawing.ContentText);
            Require(!drawing.Success && rejection.RootElement.GetProperty("i18nKey").GetString() == "host.invalidArguments");
            Require(doc.NextUndoRecordSerialNumber == beforeUndo && Fingerprint(doc) == fingerprint);
        }, rollbackOk);

        Check(7, "selfTest.panelFailed", () =>
        {
            using var resource = typeof(MikiRhinoPanel).Assembly.GetManifestResourceStream("MikiRhino.Plugin.Panel.html");
            Require(resource is { Length: > 0 });
            var html = MikiRhinoPanel.EmbeddedHtml();
            var tags = Regex.Matches(html, "<meta\\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            var policies = tags.Cast<Match>().Where(tag => tag.Value.Contains("Content-Security-Policy", StringComparison.OrdinalIgnoreCase)).ToArray();
            Require(policies.Length == 1 && policies[0].Index < html.IndexOf("<script", StringComparison.OrdinalIgnoreCase));
            var policy = XElement.Parse(policies[0].Value[..^1] + "/>").Attribute("content")?.Value ?? "";
            var directives = policy.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(value => value.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries)).ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);
            var expected = new Dictionary<string, string> { ["default-src"] = "'none'", ["script-src"] = "'unsafe-inline'",
                ["style-src"] = "'unsafe-inline'", ["img-src"] = "data: blob:", ["connect-src"] = "'none'", ["frame-src"] = "'none'",
                ["object-src"] = "'none'", ["base-uri"] = "'none'", ["form-action"] = "'none'" };
            Require(directives.Count == expected.Count && expected.All(entry => directives.GetValueOrDefault(entry.Key) == entry.Value));
        });

        var unchanged = Fingerprint(doc) == fingerprint && doc.CurrentUndoRecordSerialNumber == 0;
        if (unchanged) doc.Modified = wasModified;
        return new(steps, clock.ElapsedMilliseconds, initial.Length, Objects(doc).Length, unchanged, info);

        ToolCallResult Invoke(string name, object arguments)
        {
            var result = tools.InvokeAsync(name, JsonSerializer.SerializeToElement(arguments), context).GetAwaiter().GetResult();
            Require(result.Success);
            return result;
        }
    }

    private static RhinoObject[] Objects(RhinoDoc doc) => doc.Objects.GetObjectList(new ObjectEnumeratorSettings
    {
        NormalObjects = true, LockedObjects = true, HiddenObjects = true, ReferenceObjects = true,
        IdefObjects = true, IncludeLights = true, IncludeGrips = false, DeletedObjects = false
    }).ToArray();

    private static string Fingerprint(RhinoDoc doc)
    {
        var values = new List<string> { doc.ModelUnitSystem.ToString(), doc.ModelAbsoluteTolerance.ToString("R", CultureInfo.InvariantCulture),
            doc.ModelRelativeTolerance.ToString("R", CultureInfo.InvariantCulture), doc.ModelAngleToleranceRadians.ToString("R", CultureInfo.InvariantCulture) };
        values.AddRange(Objects(doc).OrderBy(obj => obj.Id).Select(obj => $"{obj.Id}:{obj.Geometry.DataCRC(0)}:{obj.Attributes.ToJSON(new Rhino.FileIO.SerializationOptions())}:{obj.IsSelected(false)}"));
        values.AddRange(doc.Layers.Where(layer => !layer.IsDeleted).OrderBy(layer => layer.Id).Select(layer => $"{layer.Id}:{layer.DataCRC(0)}"));
        for (var i = 0; i < doc.Strings.Count; i++) values.Add(doc.Strings.GetKey(i) + "=" + doc.Strings.GetValue(i));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(values))));
    }

    private static void Require(bool condition)
    {
        if (!condition) throw new InvalidOperationException(SelfTestI18n.Text("selfTest.failed"));
    }
    private static void Say(string key, string locale) => RhinoApp.WriteLine(SelfTestI18n.Text(key, locale));
}
