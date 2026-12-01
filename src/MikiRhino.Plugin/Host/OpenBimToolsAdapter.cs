using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.OpenBim;
using MikiRhino.OpenBim.Engines;
using MikiRhino.OpenBim.Localization;
using MikiRhino.OpenBim.Models;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace MikiRhino.Plugin.Host;

internal sealed class OpenBimToolsAdapter(RhinoCadHost host, IPreviewConduit preview, string locale)
{
    private const string Key = "MikiRhino.OpenBIM.v1";
    private sealed record Tracked(Guid Id, string Digest);
    private sealed record State(BuildingProject Project, string Fingerprint, UnitSystem Units,
        Dictionary<string, Tracked> Objects, Dictionary<string, Tracked> Definitions);
    private sealed record Readback(string ElementId, Guid ObjectId, double? VolumeM3, double? AreaM2, string[] ThroughOpenings);
    private static JsonSerializerOptions Json => ProjectEngine.Json;
    private static InvalidOperationException Drift(string? id = null) => OpenBimI18n.Error("openbim.drift", id);
    private static State? Load(RhinoDoc doc)
    {
        var value = doc.Strings.GetValue(Key);
        if (string.IsNullOrEmpty(value)) return null;
        try { return JsonSerializer.Deserialize<State>(value, Json) ?? throw Drift(); }
        catch (JsonException) { throw Drift(); }
    }
    internal static BuildingProject ReadSynchronizedProject(RhinoDoc doc, string locale = "en")
    {
        RhinoCadHost.RequireDocument(doc.RuntimeSerialNumber, locale);
        var state = Load(doc) ?? throw OpenBimI18n.Error("openbim.missing");
        Inspect(doc, state, CancellationToken.None);
        return state.Project;
    }

    internal ToolCallResult Invoke(string name, JsonElement args, CancellationToken token)
    {
        var doc = host.BoundDocument();
        var state = Load(doc);
        object payload;
        if (name == "openbim_apply") payload = Apply(doc, state, args, token);
        else if (name == "openbim_catalog")
        {
            var topic = args.TryGetProperty("topic", out var t) ? t.GetString() : "tools";
            var property = topic == "types" ? "componentTypes" : topic!;
            if (state != null) Inspect(doc, state, token);
            if (topic == "tools") payload = new { topics = OpenBimToolDefinitions.Topics, tools = OpenBimToolDefinitions.ForLocale(locale), revision = state?.Project.Revision };
            else if (state == null)
            {
                var schema = OpenBimToolDefinitions.ProjectSchema;
                payload = new { synchronized = false, schema = topic == "project" ? schema : schema.GetProperty("properties").GetProperty(property) };
            }
            else
            {
                var element = JsonSerializer.SerializeToElement(state.Project, Json);
                payload = topic == "project" ? element : element.GetProperty(property);
            }
        }
        else
        {
            if (state == null) throw OpenBimI18n.Error("openbim.missing");
            var observed = Inspect(doc, state, token);
            if (name == "openbim_inspect") payload = new
            {
                state.Project.ProjectId,
                state.Project.Revision,
                state.Fingerprint,
                synchronized = true,
                total = observed.Length,
                objects = observed.Take(256)
            };
            else
            {
                var report = SpatialReviewEngine.Review(state.Project, locale);
                if (args.TryGetProperty("highlight", out var h) && h.GetBoolean())
                {
                    host.MonitorPreview(preview.Clear);
                    preview.SetPreview(report.FailingElementIds.Where(state.Objects.ContainsKey).Take(256)
                        .Select(id => new PreviewItem(state.Objects[id].Id, PreviewKind.Delete)));
                    preview.SetCallouts(DiagnosticHudProjection.Spatial(report, state.Project,
                        id => state.Objects.TryGetValue(id, out var tracked) && host.ObjectAnchorM(tracked.Id) is { } anchor ? (tracked.Id, anchor) : null, locale));
                    preview.SetBanner(DiagnosticHudProjection.Text("spatialBanner", locale, report.FailingElementIds.Length));
                }
                payload = new
                {
                    report.Passed,
                    report.Fingerprint,
                    areaFindings = report.AreaFindings.Take(128),
                    overlapFindings = report.OverlapFindings.Take(128),
                    openingFindings = report.OpeningFindings.Take(128),
                    circulationFindings = report.CirculationFindings.Take(128),
                    failingElementIds = report.FailingElementIds.Take(256),
                    totalFailing = report.FailingElementIds.Length,
                    report.Disclaimer
                };
            }
        }
        return new(true, JsonSerializer.Serialize(payload, Json));
    }

    private object Apply(RhinoDoc doc, State? old, JsonElement args, CancellationToken token)
    {
        if (old != null) Inspect(doc, old, token);
        var full = args.TryGetProperty("project", out var project);
        if (full == args.TryGetProperty("patch", out var patch)) throw OpenBimI18n.Error();
        BuildingProject next;
        if (full)
        {
            next = ProjectEngine.Parse(project);
            if (next.Revision != (old?.Project.Revision ?? 0) || old != null && (old.Project.ProjectId != next.ProjectId || !project.TryGetProperty("revision", out _)))
                throw OpenBimI18n.Error("openbim.revision");
            if (old != null) next = next with { Revision = checked(next.Revision + 1) };
        }
        else
        {
            if (old == null) throw OpenBimI18n.Error("openbim.missing");
            next = ProjectEngine.ApplyPatch(old.Project, patch.Deserialize<ProjectPatch>(Json) ?? throw OpenBimI18n.Error()).Project;
        }
        var changed = ProjectEngine.Affected(old?.Project, next).ToHashSet();
        var elements = ProjectEngine.Elements(next).ToDictionary(e => e.Id);
        var builder = new OpenBimGeometry(doc, next);
        var objects = new Dictionary<string, Tracked>(old?.Objects ?? []);
        var defs = new Dictionary<string, Tracked>(old?.Definitions ?? []);
        var label = OpenBimI18n.Text("openbim.apply", locale);
        // Updating the shared definition propagates to matching blocks in place. Keep their Rhino GUIDs.
        var reusable = next.Instances.Where(i => changed.Contains(i.Id) && objects.TryGetValue(i.Id, out var tracked) &&
            doc.Objects.FindId(tracked.Id) is InstanceObject block && defs.TryGetValue(i.TypeId, out var definition) &&
            block.InstanceDefinition.Id == definition.Id && block.InstanceXform == builder.Placement(i))
            .Select(i => i.Id).ToHashSet();
        using var tx = host.BeginTransaction(label);
        foreach (var id in changed.Where(id => objects.ContainsKey(id) && !reusable.Contains(id)).ToArray())
        {
            token.ThrowIfCancellationRequested();
            var prior = doc.Objects.FindId(objects[id].Id);
            // Instance references are reinserted using the public instance table API.
            if (!elements.ContainsKey(id) || elements[id] is ComponentType or ComponentInstance || prior is InstanceObject)
            {
                if (!doc.Objects.Delete(objects[id].Id, true)) throw Drift(id);
                objects.Remove(id);
            }
        }
        foreach (var id in changed.Where(defs.ContainsKey).Where(id => !elements.TryGetValue(id, out var e) || e is not ComponentType).ToArray())
        {
            var def = doc.InstanceDefinitions.Find(defs[id].Id, true);
            if (def == null || !doc.InstanceDefinitions.Delete(def.Index, false, true)) throw Drift(id);
            defs.Remove(id);
        }
        foreach (var type in next.ComponentTypes.Where(t => changed.Contains(t.Id)))
        {
            token.ThrowIfCancellationRequested();
            using var geom = builder.Build(type);
            using var attr = Attributes(next, type);
            int index;
            if (defs.TryGetValue(type.Id, out var existing))
            {
                index = doc.InstanceDefinitions.Find(existing.Id, true).Index;
                if (!doc.InstanceDefinitions.ModifyGeometry(index, geom, attr)) throw Drift(type.Id);
            }
            else
            {
                var name = "MikiBIM_" + Guid.NewGuid().ToString("N");
                index = doc.InstanceDefinitions.Add(name, type.Name, Point3d.Origin, geom, attr);
                if (index < 0) throw OpenBimI18n.Error("openbim.geometry", type.Id);
            }
            var def = doc.InstanceDefinitions[index];
            defs[type.Id] = new(def.Id, DefinitionDigest(def));
        }
        foreach (var element in elements.Values.Where(e => e is not ComponentType && changed.Contains(e.Id)))
        {
            token.ThrowIfCancellationRequested();
            using var attr = Attributes(next, element);
            Guid id;
            if (element is ComponentInstance i)
            {
                var def = doc.InstanceDefinitions.Find(defs[i.TypeId].Id, true);
                id = reusable.Contains(i.Id) ? objects[i.Id].Id : doc.Objects.AddInstanceObject(def.Index, builder.Placement(i), attr);
            }
            else
            {
                using var geometry = builder.Build(element);
                if (!geometry.IsValid) throw OpenBimI18n.Error("openbim.geometry", element.Id);
                if (objects.TryGetValue(element.Id, out var tracked))
                {
                    id = tracked.Id;
                    if (!doc.Objects.Replace(id, geometry, false) || !doc.Objects.ModifyAttributes(id, attr, true)) throw Drift(element.Id);
                }
                else id = doc.Objects.Add(geometry, attr);
            }
            var obj = doc.Objects.FindId(id) ?? throw OpenBimI18n.Error("openbim.geometry", element.Id);
            objects[element.Id] = new(id, Digest(obj));
        }
        var state = new State(next, ProjectEngine.ComputeCanonicalFingerprint(next), doc.ModelUnitSystem, objects, defs);
        Inspect(doc, state, token);
        var priorText = doc.Strings.GetValue(Key);
        RegisterTextUndo(doc, label, priorText);
        var json = JsonSerializer.Serialize(state, Json);
        doc.Strings.SetString(Key, json);
        if (doc.Strings.GetValue(Key) != json) throw Drift();
        token.ThrowIfCancellationRequested();
        tx.Complete();
        return new { next.ProjectId, next.Revision, state.Fingerprint, affectedIds = changed.Order(StringComparer.Ordinal) };
    }

    private static void RegisterTextUndo(RhinoDoc doc, string label, string? value)
    {
        if (!doc.AddCustomUndoEvent(label, (_, e) =>
        {
            var target = e.Document;
            RegisterTextUndo(target, label, target.Strings.GetValue(Key));
            if (value == null) target.Strings.Delete(Key);
            else target.Strings.SetString(Key, value);
        })) throw Drift();
    }
    private static ObjectAttributes Attributes(BuildingProject p, IElement e)
    {
        var attr = new ObjectAttributes { Name = e.Id };
        attr.SetUserString("MikiRhino.OpenBIM.Project", p.ProjectId);
        attr.SetUserString("MikiRhino.OpenBIM.Element", e.Id);
        return attr;
    }

    private static string Digest(RhinoObject obj)
    {
        var options = new Rhino.FileIO.SerializationOptions { WriteRenderMeshes = false, WriteAnalysisMeshes = false };
        var data = obj.Geometry.ToJSON(options) + "\n" + obj.Attributes.ToJSON(options);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data)));
    }
    private static string DefinitionDigest(InstanceDefinition def) =>
        def.Name + "|" + string.Join("|", def.GetObjects().OrderBy(o => o.Id).Select(Digest));

    private static Readback[] Inspect(RhinoDoc doc, State state, CancellationToken token)
    {
        var p = state.Project;
        ProjectEngine.Validate(p);
        if (doc.ModelUnitSystem != state.Units || ProjectEngine.ComputeCanonicalFingerprint(p) != state.Fingerprint) throw Drift();
        var builder = new OpenBimGeometry(doc, p);
        var readback = new List<Readback>();
        var elements = ProjectEngine.Elements(p).ToArray();
        if (state.Definitions.Count != p.ComponentTypes.Length || state.Objects.Count != elements.Length - p.ComponentTypes.Length) throw Drift();
        foreach (var element in elements)
        {
            token.ThrowIfCancellationRequested();
            if (element is ComponentType type)
            {
                if (!state.Definitions.TryGetValue(type.Id, out var d)) throw Drift(type.Id);
                var def = doc.InstanceDefinitions.Find(d.Id, true);
                if (def == null || DefinitionDigest(def) != d.Digest || def.GetObjects() is not [var child] ||
                    child.Geometry is not Brep solid || !solid.IsSolid || !solid.IsValid) throw Drift(type.Id);
                CheckVolume(type.Id, builder.Units.VolumeM3(Math.Abs(solid.GetVolume())), type.WidthM * type.DepthM * type.HeightM);
                continue;
            }
            if (!state.Objects.TryGetValue(element.Id, out var tracked)) throw Drift(element.Id);
            var obj = doc.Objects.FindId(tracked.Id);
            if (obj == null || !obj.Geometry.IsValid || Digest(obj) != tracked.Digest ||
                obj.Attributes.GetUserString("MikiRhino.OpenBIM.Element") != element.Id ||
                obj.Attributes.GetUserString("MikiRhino.OpenBIM.Project") != p.ProjectId) throw Drift(element.Id);
            var through = new List<string>();
            double? volume = null;
            double? area = null;
            if (element is ComponentInstance instance)
            {
                if (obj is not InstanceObject block || block.InstanceDefinition.Id != state.Definitions[instance.TypeId].Id ||
                    block.InstanceDefinition.GetObjects() is not [var child] || child.Geometry is not Brep solid) throw Drift(element.Id);
                volume = builder.Units.VolumeM3(Math.Abs(solid.GetVolume() * block.InstanceXform.Determinant));
            }
            else if (element is WallSegment or SlabElement or StairLink)
            {
                if (obj.Geometry is not Brep brep || !brep.IsSolid) throw Drift(element.Id);
                volume = builder.Units.VolumeM3(Math.Abs(brep.GetVolume()));
                if (element is WallSegment w)
                {
                    var apertures = p.Openings.Where(o => o.HostWallId == w.Id).ToArray();
                    foreach (var o in apertures)
                    {
                        if (!builder.Through(brep, w, o)) throw Drift(o.Id);
                        through.Add(o.Id);
                    }
                    CheckVolume(w.Id, volume.Value, (w.Start.Distance(w.End) * w.HeightM - apertures.Sum(o => o.ClearWidthM * o.ClearHeightM)) * w.ThicknessM);
                }
                if (element is SlabElement slab) CheckVolume(slab.Id, volume.Value, PolygonGeometry2D.Area(slab.Vertices) * slab.ThicknessM);
            }
            else if (obj.Geometry is Curve curve) area = builder.InspectCurve(element, curve);
            else throw Drift(element.Id);
            if (volume.HasValue && (!double.IsFinite(volume.Value) || volume <= 0)) throw Drift(element.Id);
            readback.Add(new(element.Id, obj.Id, volume, area, through.ToArray()));
        }
        return readback.ToArray();
    }
    private static void CheckVolume(string id, double actual, double expected)
    {
        if (expected <= 0 || Math.Abs(actual - expected) > expected * 1e-6) throw Drift(id);
    }
}
