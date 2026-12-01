using System.Globalization;
using System.Runtime.CompilerServices;
using MikiRhino.Tools.Analysis.Engines;
using MikiRhino.Tools.Analysis.Localization;
using MikiRhino.Tools.Analysis.Models;
using MikiRhino.Tools.Grasshopper.Localization;

namespace MikiRhino.Plugin.Host;

// GH_Document.RhinoDocument reflects process-wide state. Retain the association on the
// actual GH document object, so two open instances of the same saved definition stay distinct.
internal sealed class GoalGraphOwnership
{
    internal sealed record Source(string RuntimeId, Guid DocumentId, uint RhinoSerial, bool RequiresManagedOwner)
    {
        internal void Require(string runtime, Guid id, uint serial, uint? managedOwner, string locale)
        {
            if (RuntimeId != runtime || DocumentId != id || RhinoSerial != serial ||
                managedOwner.HasValue && managedOwner != serial || RequiresManagedOwner && managedOwner is null)
                throw GhI18n.Error("gh.documentChanged", locale);
        }
    }

    private readonly ConditionalWeakTable<object, Source> _sources = new();

    internal Source? For(object document) => _sources.TryGetValue(document, out var source) ? source : null;

    internal static void RequireActiveCanvas(object expectedDocument, object activeDocument, string expectedRuntime,
        string runtime, string locale)
    {
        if (!ReferenceEquals(expectedDocument, activeDocument) || expectedRuntime != runtime)
            throw GhI18n.Error("gh.documentChanged", locale);
    }

    internal T CaptureAndBind<T>(object document, GoalSeekRequest request, string runtime, Guid id, uint serial,
        Func<uint?> managedOwner, string? verifiedSkillId, string locale, Func<T> capture)
    {
        new GoalSeekOptimizer(locale).Validate(request);
        var owner = managedOwner();
        var matchesTarget = request.TargetId == runtime || Guid.TryParse(request.TargetId, out var targetGuid) && targetGuid == id ||
            owner.HasValue && request.TargetId == verifiedSkillId;
        var matchesExplicitSerial = request.RhinoDocumentSerial is null || request.RhinoDocumentSerial == serial.ToString(CultureInfo.InvariantCulture);
        if (!matchesTarget || !matchesExplicitSerial || serial == 0 || id == Guid.Empty || owner.HasValue && owner != serial)
            throw GhI18n.Error("gh.documentChanged", locale);
        var existing = For(document);
        if (owner is null && request.RhinoDocumentSerial is null && existing is null)
            throw AnalysisI18n.Error("analysis.goalBinding", locale);
        var source = existing ?? new Source(runtime, id, serial, owner.HasValue);
        source.Require(runtime, id, serial, owner, locale);

        // Snapshot capture can fail, cancel or cause a GH callback. Publish only after successful readback.
        var snapshot = capture();
        owner = managedOwner();
        source.Require(runtime, id, serial, owner, locale);
        _sources.GetValue(document, _ => source).Require(runtime, id, serial, owner, locale);
        return snapshot;
    }
}
