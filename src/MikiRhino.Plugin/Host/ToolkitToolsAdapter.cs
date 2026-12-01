using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Toolkit.Engines;
using MikiRhino.Tools.Toolkit.Localization;
using MikiRhino.Tools.Toolkit.Models;
using Rhino;
using Rhino.DocObjects;
using Rhino.FileIO;
using Rhino.Geometry;
using Rhino.Runtime;

namespace MikiRhino.Plugin.Host;

/// <summary>Bound UI-thread adapter. Every geometry write owns one synchronous atomic undo scope.</summary>
internal sealed class ToolkitToolsAdapter(RhinoCadHost host, RhinoPreviewConduit preview, string locale)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { Converters = { new JsonStringEnumConverter() }, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private static readonly SerializationOptions Serialization = new() { RhinoVersion = 8, WriteUserData = true, WriteRenderMeshes = false, WriteAnalysisMeshes = false };
    private sealed record RestoreObject(Guid Id, string OriginalJson, string ExpectedGeometry, string ExpectedAttributes);
    private sealed record RestoreState(string Units, IReadOnlyList<RestoreObject> Objects, IReadOnlyDictionary<Guid, string> Leaders);
    private RestoreState? _restore;
    private string? _previewOwner;
    private long _previewRevision;
    private RhinoDoc Document => host.BoundDocument();
    private double Scale => RhinoCadHost.MetresPerUnit(Document) ?? throw Error("toolkit.invalid");
    private InvalidOperationException Error(string key) => ToolkitI18n.Error(key, locale);
    private static bool Flag(JsonElement args, string name) => args.TryGetProperty(name, out var value) && value.GetBoolean();
    private static double Number(JsonElement args, string name, double fallback) => args.TryGetProperty(name, out var value) ? value.GetDouble() : fallback;
    private static T Choice<T>(JsonElement args, string name, T fallback) where T : struct, Enum => args.TryGetProperty(name, out var value) ? Enum.Parse<T>(value.GetString()!) : fallback;
    private static Point3d Native(PointM point, double scale) => new(point.X / scale, point.Y / scale, point.Z / scale);
    private static PointM Metric(Point3d point, double scale) => new(point.X * scale, point.Y * scale, point.Z * scale);
    private static ToolCallResult Result(object payload, IReadOnlyList<Guid>? created = null, IReadOnlyList<Guid>? modified = null, IReadOnlyList<Guid>? deleted = null) =>
        new(true, JsonSerializer.Serialize(payload, Json), CreatedIds: created, ModifiedIds: modified, DeletedIds: deleted);

    internal ToolCallResult Invoke(string name, JsonElement args, CancellationToken token)
    {
        host.BoundDocument(); token.ThrowIfCancellationRequested();
        return name switch
        {
            "toolkit_panelize_surface" => Panelize(args, token), "toolkit_audit_panel_planarity" => Audit(args),
            "toolkit_exploded_axon" => Explode(args, token), "toolkit_set_axon_camera" => Camera(args),
            "toolkit_clean_cad_curves" => Clean(args, token), "toolkit_deduplicate_blocks" => Blocks(args, token),
            "toolkit_export_bom" => Bom(args, token), "toolkit_build_terrain_mesh" => Terrain(args, token),
            "toolkit_slice_laser_contours" => Slice(args, token), _ => throw Error("toolkit.invalid")
        };
    }

    private RhinoObject[] Objects(JsonElement args, bool write = false)
    {
        if (!args.TryGetProperty("objectIds", out var ids)) throw Error("toolkit.invalid");
        var values = ids.EnumerateArray().Select(id => Guid.Parse(id.GetString()!)).ToArray();
        if (values.Distinct().Count() != values.Length) throw Error("toolkit.invalid");
        var objects = values.Select(host.FindObject).ToArray();
        foreach (var obj in objects)
            if (!obj.Geometry.IsValid || obj.IsInstanceDefinitionGeometry || write && (obj.IsLocked || obj.IsReference || Document.Layers[obj.Attributes.LayerIndex].IsLocked)) throw Error("toolkit.unsupported");
        return objects;
    }
    private void Check(bool condition) { if (!condition) throw Error("toolkit.failed"); }
    private Guid Add(GeometryBase geometry, ObjectAttributes? attributes = null)
    {
        Check(geometry.IsValid);
        var id = Document.Objects.Add(geometry, attributes);
        Check(id != Guid.Empty && host.InspectGeometry(id).IsValid);
        return id;
    }
    private ToolCallResult Commit(Func<ToolCallResult> mutate, CancellationToken token)
    {
        host.RequirePreviewUnchanged(); token.ThrowIfCancellationRequested();
        var transaction = host.BeginTransaction(ToolkitI18n.Text("toolkit.transaction", locale));
        ToolCallResult? result = null; var committed = false;
        try
        {
            result = mutate(); token.ThrowIfCancellationRequested(); transaction.Complete(); committed = true;
        }
        finally
        {
            try { transaction.Dispose(); }
            catch (Exception) when (committed) { result = Finalization(result!); }
        }
        return result!;
    }
    private ToolCallResult Finalization(ToolCallResult result) => result with { ContentText = JsonSerializer.Serialize(new { committed = true,
        nativeResult = JsonSerializer.Deserialize<JsonElement>(result.ContentText), finalizationDiagnostic = new { i18nKey = "toolkit.finalization", message = ToolkitI18n.Text("toolkit.finalization", locale) } }, Json) };
    private void Show(string owner, IEnumerable<PreviewItem> items, IEnumerable<HudCallout>? callouts = null)
    {
        host.RequirePreviewUnchanged(); preview.SetPreview(items);
        _previewOwner = owner; _previewRevision = preview.GeometryRevision;
        preview.SetCallouts((callouts ?? []).Take(PreviewState.MaximumCallouts));
    }
    private ToolCallResult ClearAfterCommit(ToolCallResult result)
    {
        try { preview.Clear(); _previewOwner = null; }
        catch (Exception) { result = Finalization(result); }
        return result;
    }
    private static PolylineCurve Polygon(IReadOnlyList<PointM> points, double scale, bool closed = true)
    {
        var native = points.Select(p => Native(p, scale)).ToList();
        if (closed && native[0] != native[^1]) native.Add(native[0]);
        return new(native);
    }

    private ToolCallResult Panelize(JsonElement args, CancellationToken token)
    {
        var obj = host.FindObject(Guid.Parse(args.GetProperty("objectId").GetString()!));
        var surface = obj.Geometry switch
        {
            Brep brep when brep.Faces.Count == 1 && brep.Faces[0].IsSurface => brep.Faces[0],
            Surface s => s, _ => throw Error("toolkit.unsupported")
        };
        if (!surface.IsValid || surface.IsClosed(0) || surface.IsClosed(1)) throw Error("toolkit.unsupported");
        var scale = Scale; var u = surface.Domain(0); var v = surface.Domain(1);
        var request = new PanelizationRequest(args.GetProperty("uCount").GetInt32(), args.GetProperty("vCount").GetInt32(),
            Choice(args,"pattern",PanelPattern.Quad), Number(args,"frameOffsetM",0), Number(args,"trussDepthM",.5), Number(args,"maxDeviationMm",5));
        if (request.FrameOffsetM > 0 && request.FrameOffsetM < Document.ModelAbsoluteTolerance * scale ||
            request.Pattern == PanelPattern.SpaceTruss && request.TrussDepthM < Document.ModelAbsoluteTolerance * scale) throw Error("toolkit.invalid");
        var report = SurfacePanelizationEngine.Generate(request,(x,y) => Metric(surface.PointAt(u.ParameterAt(x),v.ParameterAt(y)),scale),locale,token);
        var geometry = new List<GeometryBase>();
        try
        {
            foreach (var panel in report.Panels)
            {
                token.ThrowIfCancellationRequested();
                if(Enumerable.Range(0,panel.VerticesM.Count).Any(i=>(panel.VerticesM[(i+1)%panel.VerticesM.Count]-panel.VerticesM[i]).Length<Document.ModelAbsoluteTolerance*scale)) throw Error("toolkit.degenerate");
                geometry.Add(PanelSurface(panel.VerticesM,scale));
                if (panel.FrameVerticesM.Count > 0)
                {
                    geometry.Add(Polygon(panel.FrameVerticesM,scale));
                    for(var i=0;i<panel.VerticesM.Count;i++)
                    {
                        var next=(i+1)%panel.VerticesM.Count;
                        geometry.Add(PanelSurface([panel.VerticesM[i],panel.VerticesM[next],panel.FrameVerticesM[next],panel.FrameVerticesM[i]],scale));
                    }
                }
                geometry.AddRange(panel.Struts.Select(s => new LineCurve(Native(s.StartM,scale),Native(s.EndM,scale))));
            }
            if (geometry.Any(g => !g.IsValid || g is Curve curve && curve.GetLength() <= Document.ModelAbsoluteTolerance)) throw Error("toolkit.degenerate");
            if (!Flag(args,"commit"))
            {
                Show("panelize",geometry.Select(g => new PreviewItem(Guid.NewGuid(),PreviewKind.Add,g)),report.Audit.HudCallouts);
                return Result(new { committed=false, representation="unthickenedPanelAndMullionSurfaces", report, previewGeometryCount=geometry.Count });
            }
            var result=Commit(() =>
            {
                var ids=new List<Guid>();
                foreach(var g in geometry) { token.ThrowIfCancellationRequested(); using var attributes=new ObjectAttributes(); attributes.SetUserString("miki:toolkit","panelize"); ids.Add(Add(g,attributes)); }
                return Result(new { committed=true, representation="unthickenedPanelAndMullionSurfaces", report, objects=ids.Select(host.InspectGeometry).ToArray() },ids);
            },token);
            result=ClearAfterCommit(result);
            try { preview.SetCallouts(report.Audit.HudCallouts.Take(PreviewState.MaximumCallouts)); } catch(Exception) { result=Finalization(result); }
            return result;
        }
        finally { foreach(var g in geometry) g.Dispose(); }
    }

    private Brep PanelSurface(IReadOnlyList<PointM> points,double scale)
    {
        var p=points.Select(v=>Native(v,scale)).ToArray(); var tolerance=Document.ModelAbsoluteTolerance;
        if(p.Length==3) return Brep.CreateFromCornerPoints(p[0],p[1],p[2],tolerance) ?? throw Error("toolkit.degenerate");
        if(p.Length==4) return Brep.CreateFromCornerPoints(p[0],p[1],p[2],p[3],tolerance) ?? throw Error("toolkit.degenerate");
        using var boundary=Polygon(points,scale);
        if(boundary.IsPlanar(tolerance))
        {
            var planar=Brep.CreatePlanarBreps(boundary,tolerance);
            if(planar is { Length:1 }) return planar[0];
            if(planar is not null) foreach(var brep in planar) brep.Dispose();
            throw Error("toolkit.degenerate");
        }
        var facets=new List<Brep>();
        try
        {
            var center=Native(PointM.Mean(points),scale);
            for(var i=0;i<p.Length;i++) facets.Add(Brep.CreateFromCornerPoints(center,p[i],p[(i+1)%p.Length],tolerance) ?? throw Error("toolkit.degenerate"));
            var joined=Brep.JoinBreps(facets,tolerance);
            if(joined is { Length:1 }) return joined[0];
            if(joined is not null) foreach(var brep in joined) brep.Dispose();
            throw Error("toolkit.degenerate");
        }
        finally { foreach(var facet in facets) facet.Dispose(); }
    }
    private IReadOnlyList<PointM> PanelVertices(RhinoObject obj,double scale)
    {
        if(obj.Geometry is Curve) return Polyline(obj,scale).VerticesM;
        if(obj.Geometry is not Brep brep) throw Error("toolkit.unsupported");
        var edges=brep.DuplicateNakedEdgeCurves(true,false); Curve[] joined=[];
        try
        {
            joined=Curve.JoinCurves(edges,Document.ModelAbsoluteTolerance);
            if(joined.Length!=1 || !joined[0].IsClosed || !joined[0].TryGetPolyline(out var polyline)) throw Error("toolkit.unsupported");
            var points=polyline.Select(p=>Metric(p,scale)).ToList(); if(points.Count>1 && points[0]==points[^1]) points.RemoveAt(points.Count-1);
            return points;
        }
        finally { foreach(var edge in edges.Concat(joined)) edge.Dispose(); }
    }

    private ToolCallResult Audit(JsonElement args)
    {
        var scale=Scale; var panels=Objects(args).Select(obj => (obj.Id.ToString("D"),(IReadOnlyList<PointM>)PanelVertices(obj,scale))).ToArray();
        var audit=SurfacePanelizationEngine.Audit(panels,Number(args,"maxDeviationMm",5),locale);
        preview.SetCallouts(audit.HudCallouts.Take(PreviewState.MaximumCallouts));
        return Result(new { audit, visibleHudLimit=PreviewState.MaximumVisibleCallouts });
    }
    private CurvePolyline Polyline(RhinoObject obj, double scale)
    {
        if (obj.Geometry is not Curve curve || !curve.TryGetPolyline(out var polyline)) throw Error("toolkit.unsupported");
        var points=polyline.Select(p=>Metric(p,scale)).ToList();
        if (curve.IsClosed && points.Count>1 && points[0]==points[^1]) points.RemoveAt(points.Count-1);
        return new(obj.Id.ToString("D"),points,curve.IsClosed);
    }

    private ToolCallResult Explode(JsonElement args, CancellationToken token)
    {
        var commit=Flag(args,"commit");
        if (commit && Flag(args,"previewOnly")) throw Error("toolkit.invalid");
        if (Flag(args,"restore")) return RestoreExplosion(commit,token);
        if (_restore is not null && commit) throw Error("toolkit.stale");
        var objects=Objects(args,commit); var scale=Scale;
        var parts=objects.Select(obj => new ExplosionPart(obj.Id.ToString("D"),Metric(obj.Geometry.GetBoundingBox(true).Center,scale),
            Document.Layers[obj.Attributes.LayerIndex].FullPath,obj.Attributes.GetUserString("miki:category") ?? obj.Attributes.GetUserString("category") ?? obj.ObjectType.ToString())).ToArray();
        var request=new ExplosionRequest(Choice(args,"groupBy",ExplosionGrouping.LevelZ),Choice(args,"direction",ExplosionDirection.VerticalZ),
            Number(args,"distanceM",3),Number(args,"levelToleranceM",.1));
        if(request.DistanceM*.55/12<Document.ModelAbsoluteTolerance*scale) throw Error("toolkit.invalid");
        var moves=ExplodedAxonEngine.Explode(parts,request,locale); var transformed=new Dictionary<Guid,GeometryBase>(); var leaders=new List<GeometryBase>();
        try
        {
            foreach(var move in moves)
            {
                token.ThrowIfCancellationRequested(); var id=Guid.Parse(move.Id); var copy=host.FindObject(id).Geometry.Duplicate(); transformed.Add(id,copy);
                Check(copy.Transform(Transform.Translation(move.DisplacementM.X/scale,move.DisplacementM.Y/scale,move.DisplacementM.Z/scale)));
                if(move.DisplacementM.Length<=Document.ModelAbsoluteTolerance*scale) continue;
                // Short separated native curves keep the leaders visibly dashed in both conduit and document.
                for(var dash=0;dash<12;dash++) leaders.Add(new LineCurve(Native(move.Leader.StartM+move.DisplacementM*(dash/12d),scale),Native(move.Leader.StartM+move.DisplacementM*((dash+.55)/12d),scale)));
            }
            if(!commit)
            {
                Show("explode",transformed.Select(p=>new PreviewItem(p.Key,PreviewKind.Modify,p.Value)).Concat(leaders.Select(g=>new PreviewItem(Guid.NewGuid(),PreviewKind.Add,g))));
                return Result(new { committed=false, moves, leaderSegments=leaders.Count, restoreAvailable=true });
            }
            var originals=objects.ToDictionary(obj=>obj.Id,obj=>obj.Geometry.ToJSON(Serialization));
            RestoreState? candidate=null;
            var result=Commit(() =>
            {
                foreach(var (id,g) in transformed) { token.ThrowIfCancellationRequested(); Check(Document.Objects.Replace(id,g,false)); Check(host.InspectGeometry(id).IsValid); }
                var ids=new List<Guid>();
                foreach(var leader in leaders) { token.ThrowIfCancellationRequested(); using var attributes=new ObjectAttributes(); attributes.SetUserString("miki:toolkit","exploded-leader"); ids.Add(Add(leader,attributes)); }
                candidate=new(Document.ModelUnitSystem.ToString(),objects.Select(obj=>new RestoreObject(obj.Id,originals[obj.Id],
                    SyncSceneSnapshot.Fingerprint(host.FindObject(obj.Id).Geometry),SyncSceneSnapshot.AttributesFingerprint(host.FindObject(obj.Id).Attributes))).ToArray(),
                    ids.ToDictionary(id=>id,id=>SyncSceneSnapshot.MemberFingerprint(host.FindObject(id))));
                return Result(new { committed=true, moves, restoreAvailable=true, objects=transformed.Keys.Select(host.InspectGeometry).ToArray(), leaderIds=ids },ids,transformed.Keys.ToArray());
            },token);
            _restore=candidate; return ClearAfterCommit(result);
        }
        finally { foreach(var geometry in transformed.Values.Concat(leaders)) geometry.Dispose(); }
    }

    private ToolCallResult RestoreExplosion(bool commit, CancellationToken token)
    {
        if(!commit)
        {
            if(_previewOwner!="explode" || _previewRevision!=preview.GeometryRevision) throw Error("toolkit.stale");
            preview.Clear(); _previewOwner=null; return Result(new { committed=false, restoredPreview=true });
        }
        var state=_restore ?? throw Error("toolkit.stale");
        if(Document.ModelUnitSystem.ToString()!=state.Units) throw Error("toolkit.stale");
        foreach(var item in state.Objects)
        {
            var obj=Document.Objects.FindId(item.Id);
            if(obj is null || obj.IsDeleted || obj.IsLocked || obj.IsReference || SyncSceneSnapshot.Fingerprint(obj.Geometry)!=item.ExpectedGeometry ||
                SyncSceneSnapshot.AttributesFingerprint(obj.Attributes)!=item.ExpectedAttributes) throw Error("toolkit.stale");
        }
        foreach(var (id,fingerprint) in state.Leaders)
        {
            var obj=Document.Objects.FindId(id);
            if(obj is null || obj.IsDeleted || obj.IsLocked || obj.IsReference || SyncSceneSnapshot.MemberFingerprint(obj)!=fingerprint) throw Error("toolkit.stale");
        }
        var result=Commit(() =>
        {
            foreach(var item in state.Objects)
            {
                token.ThrowIfCancellationRequested(); using var original=CommonObject.FromJSON(item.OriginalJson) as GeometryBase ?? throw Error("toolkit.failed");
                Check(Document.Objects.Replace(item.Id,original,false)); Check(host.InspectGeometry(item.Id).IsValid);
            }
            foreach(var id in state.Leaders.Keys) { token.ThrowIfCancellationRequested(); Check(Document.Objects.Delete(id,true)); }
            return Result(new { committed=true, restored=true, objects=state.Objects.Select(o=>host.InspectGeometry(o.Id)).ToArray() },modified:state.Objects.Select(o=>o.Id).ToArray(),deleted:state.Leaders.Keys.ToArray());
        },token);
        _restore=null; return ClearAfterCommit(result);
    }

    private ToolCallResult Camera(JsonElement args)
    {
        var scale=Scale; var view=Document.Views.ActiveView ?? throw HostMessages.Error("host.viewportUnavailable",locale);
        var target=args.TryGetProperty("targetM",out var point) ? point.Deserialize<PointM>(Json) : Metric(view.ActiveViewport.CameraTarget,scale);
        var camera=ExplodedAxonEngine.Camera(Choice(args,"preset",AxonPreset.Isometric),Choice(args,"quadrant",AxonQuadrant.Northeast),target,
            Number(args,"distanceM",Math.Max(1,view.ActiveViewport.CameraLocation.DistanceTo(view.ActiveViewport.CameraTarget)*scale)),locale);
        var viewport=view.ActiveViewport;
        Check(viewport.ChangeToParallelProjection(true)); viewport.SetCameraLocations(Native(camera.TargetM,scale),Native(camera.EyeM,scale));
        viewport.CameraUp=new(camera.Up.X,camera.Up.Y,camera.Up.Z);
        using var projection=new ViewportInfo(viewport);
        projection.SetViewScale(camera.ViewScale.X,camera.ViewScale.Y,camera.ViewScale.Z);
        Check(viewport.SetViewProjection(projection,false)); view.Redraw();
        return Result(new { camera, parallelProjection=viewport.IsParallelProjection });
    }

    private ToolCallResult Clean(JsonElement args, CancellationToken token)
    {
        var objects=Objects(args,true); var scale=Scale; var tolerance=Number(args,"toleranceM",Document.ModelAbsoluteTolerance*scale);
        if(tolerance<Document.ModelAbsoluteTolerance*scale) throw Error("toolkit.invalid");
        var report=CadCleanupAndBomEngine.Clean(objects.Select(obj=>Polyline(obj,scale)).ToArray(),tolerance,Number(args,"closeToleranceM",tolerance*10),locale,token);
        return Commit(() =>
        {
            var created=new List<Guid>(); var modified=new List<Guid>(); var deleted=new List<Guid>();
            foreach(var obj in objects)
            {
                token.ThrowIfCancellationRequested(); var fragments=report.Curves.Where(c=>c.Id==obj.Id.ToString("D")).ToArray();
                if(fragments.Length==0) { Check(Document.Objects.Delete(obj.Id,true)); deleted.Add(obj.Id); continue; }
                for(var i=0;i<fragments.Length;i++)
                {
                    using var curve=Polygon(fragments[i].VerticesM,scale,fragments[i].Closed);
                    Check(curve.IsValid);
                    if(i==0) { Check(Document.Objects.Replace(obj.Id,curve)); Check(host.InspectGeometry(obj.Id).IsValid); modified.Add(obj.Id); }
                    else { using var attributes=obj.Attributes.Duplicate(); attributes.ObjectId=Guid.Empty; created.Add(Add(curve,attributes)); }
                }
            }
            return Result(new { committed=true, report, objects=modified.Concat(created).Select(host.InspectGeometry).ToArray() },created,modified,deleted);
        },token);
    }

    private ToolCallResult Blocks(JsonElement args, CancellationToken token)
    {
        var objects=Objects(args,true); var scale=Scale; var tolerance=Number(args,"toleranceM",Document.ModelAbsoluteTolerance*scale);
        if(tolerance<Document.ModelAbsoluteTolerance*scale || objects.Any(obj=>obj.Geometry is InstanceReferenceGeometry)) throw Error("toolkit.unsupported");
        var normalized=new Dictionary<Guid,GeometryBase>();
        try
        {
            var parts=new List<BlockPart>();
            foreach(var obj in objects)
            {
                token.ThrowIfCancellationRequested(); var origin=obj.Geometry.GetBoundingBox(true).Min; var copy=obj.Geometry.Duplicate(); normalized[obj.Id]=copy;
                Check(copy.Transform(Transform.Translation(-origin.X,-origin.Y,-origin.Z)));
                // Native geometry must match in full, including curve/surface topology; bounding boxes alone are never signatures.
                var signature=SyncSceneSnapshot.Fingerprint(copy);
                if(!copy.HasUserData && copy is Curve curve && curve.TryGetPolyline(out var polyline)) signature=CadCleanupAndBomEngine.ShapeSignature(polyline.Select(p=>Metric(p,scale)).ToArray(),tolerance,curve.IsClosed,locale);
                parts.Add(new(obj.Id.ToString("D"),signature,Metric(origin,scale)));
            }
            var groups=new List<BlockGroup>();
            foreach(var group in CadCleanupAndBomEngine.GroupBlocks(parts,locale))
            {
                var equivalent=new List<List<BlockPart>>();
                foreach(var part in group.Parts)
                {
                    var subgroup=equivalent.FirstOrDefault(g=>Equivalent(normalized[Guid.Parse(g[0].Id)],normalized[Guid.Parse(part.Id)],Document.ModelAbsoluteTolerance));
                    if(subgroup is null) equivalent.Add([part]); else subgroup.Add(part);
                }
                groups.AddRange(equivalent.Where(g=>g.Count>1).Select(g=>new BlockGroup(group.Signature,g)));
            }
            if(groups.Count==0) return Result(new { committed=false, groups, replacedObjects=0 });
            return Commit(() =>
            {
                var created=new List<Guid>(); var deleted=new List<Guid>(); var definitions=new List<Guid>();
                foreach(var group in groups)
                {
                    token.ThrowIfCancellationRequested(); var first=normalized[Guid.Parse(group.Parts[0].Id)];
                    var definition=Document.InstanceDefinitions.FirstOrDefault(d=>!d.IsDeleted && !d.IsReference &&
                        d.GetUserString("miki:toolkit:signature")==group.Signature && d.GetObjects() is { Length:1 } members && Equivalent(members[0].Geometry,first,Document.ModelAbsoluteTolerance));
                    if(definition is null)
                    {
                        using var attributes=new ObjectAttributes { LayerIndex=0, MaterialSource=ObjectMaterialSource.MaterialFromParent,
                            ColorSource=ObjectColorSource.ColorFromParent, LinetypeSource=ObjectLinetypeSource.LinetypeFromParent };
                        var index=Document.InstanceDefinitions.Add("MikiToolkit_"+Guid.NewGuid().ToString("N")[..12],ToolkitI18n.Text("toolkit.transaction",locale),Point3d.Origin,[first],[attributes]);
                        Check(index>=0); definition=Document.InstanceDefinitions[index]; definition.SetUserString("miki:toolkit:signature",group.Signature);
                    }
                    definitions.Add(definition.Id);
                    foreach(var part in group.Parts)
                    {
                        token.ThrowIfCancellationRequested(); var old=host.FindObject(Guid.Parse(part.Id)); using var attributes=old.Attributes.Duplicate(); attributes.ObjectId=Guid.Empty;
                        var origin=Native(part.OriginM,scale); var transform=Transform.Translation(origin.X,origin.Y,origin.Z);
                        var id=Document.Objects.AddInstanceObject(definition.Index,transform,attributes);
                        Check(id!=Guid.Empty && host.FindObject(id) is InstanceObject instance && instance.InstanceDefinition.Id==definition.Id && host.InspectGeometry(id).IsValid);
                        var before=old.Geometry.GetBoundingBox(true); var after=host.FindObject(id).Geometry.GetBoundingBox(true);
                        Check(before.Min.DistanceTo(after.Min)<=Document.ModelAbsoluteTolerance && before.Max.DistanceTo(after.Max)<=Document.ModelAbsoluteTolerance);
                        Check(Document.Objects.Delete(old.Id,true)); created.Add(id); deleted.Add(old.Id);
                    }
                }
                return Result(new { committed=true, definitions, groups, replacedObjects=created.Count, objects=created.Select(host.InspectGeometry).ToArray() },created,deleted:deleted);
            },token);
        }
        finally { foreach(var geometry in normalized.Values) geometry.Dispose(); }
    }

    private static bool Equivalent(GeometryBase a,GeometryBase b,double tolerance)
    {
        if(GeometryBase.GeometryEquals(a,b)) return true;
        if(a is not Curve ac || b is not Curve bc || ac.IsClosed!=bc.IsClosed || !ac.TryGetPolyline(out var ap) || !bc.TryGetPolyline(out var bp)) return false;
        var av=ap.ToArray(); var bv=bp.ToArray();
        if(av.Length!=bv.Length) return false;
        var count=ac.IsClosed ? av.Length-1 : av.Length;
        // Quantized signatures are only candidates. Verify every vertex for both winding directions and loop origins.
        for(var reverse=0;reverse<2;reverse++) for(var start=0;start<(ac.IsClosed ? count : 1);start++)
        {
            var equal=true;
            for(var i=0;i<count;i++)
            {
                var index=ac.IsClosed ? (start+(reverse==0 ? i : count-i))%count : reverse==0 ? i : count-1-i;
                if(av[i].DistanceTo(bv[index])>tolerance) { equal=false; break; }
            }
            if(equal) return true;
        }
        return false;
    }

    private ToolCallResult Bom(JsonElement args, CancellationToken token)
    {
        var objects=Objects(args); var scale=Scale; var parts=new List<BomPart>();
        foreach(var obj in objects)
        {
            token.ThrowIfCancellationRequested(); var metrics=Measure(obj.Geometry,scale,0); var hints=SyncSceneSnapshot.Hints(Document,obj);
            parts.Add(new(obj.Attributes.Name ?? obj.ObjectType.ToString(),obj.Attributes.GetUserString("miki:category") ?? hints.Role ?? obj.ObjectType.ToString(),
                hints.LayerPath,obj.Attributes.GetUserString("miki:level") ?? obj.Attributes.GetUserString("level") ?? "",hints.Material ?? "",
                metrics.Length,metrics.Area,metrics.Volume));
        }
        var rows=CadCleanupAndBomEngine.Aggregate(parts,locale); token.ThrowIfCancellationRequested();
        var root=Path.GetDirectoryName(Document.Path);
        if(string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root)) throw Error("toolkit.path");
        var path=CadCleanupAndBomEngine.Export(root,args.GetProperty("relativePath").GetString()!,rows,locale);
        return Result(new { path, format=Path.GetExtension(path)[1..], rows, filePublished=true, cadUndoable=false, documentUnits=Document.ModelUnitSystem.ToString() });
    }
    private (double? Length,double? Area,double? Volume) Measure(GeometryBase geometry,double scale,int depth)
    {
        if(depth>16 || !geometry.IsValid) throw Error("toolkit.unsupported");
        if(geometry is InstanceReferenceGeometry instance)
        {
            var definition=Document.InstanceDefinitions.FirstOrDefault(d=>!d.IsDeleted && d.Id==instance.ParentIdefId) ?? throw Error("toolkit.unsupported");
            var metrics=new List<(double? Length,double? Area,double? Volume)>();
            foreach(var member in definition.GetObjects())
            {
                using var copy=member.Geometry.Duplicate(); Check(copy.Transform(instance.Xform)); metrics.Add(Measure(copy,scale,depth+1));
            }
            double? Sum(Func<(double? Length,double? Area,double? Volume),double?> get) => metrics.Any(m=>get(m).HasValue) ? metrics.Sum(m=>get(m) ?? 0) : null;
            return (Sum(m=>m.Length),Sum(m=>m.Area),Sum(m=>m.Volume));
        }
        var length=geometry is Curve curve ? curve.GetLength()*scale : (double?)null;
        using var converted=geometry switch { Extrusion extrusion=>extrusion.ToBrep(),Surface surface=>surface.ToBrep(),_=>null };
        var measurable=converted ?? geometry;
        using var area=measurable switch
        {
            Brep brep=>AreaMassProperties.Compute(brep),Mesh mesh=>AreaMassProperties.Compute(mesh),
            Curve c when c.IsClosed && c.IsPlanar(Document.ModelAbsoluteTolerance)=>AreaMassProperties.Compute(c),_=>null
        };
        using var volume=measurable switch { Brep b when b.IsSolid=>VolumeMassProperties.Compute(b),Mesh m when m.IsClosed=>VolumeMassProperties.Compute(m),_=>null };
        return (length,area?.Area*scale*scale,volume is null ? null : Math.Abs(volume.Volume)*scale*scale*scale);
    }

    private ToolCallResult Terrain(JsonElement args, CancellationToken token)
    {
        var points=new List<PointM>(); var scale=Scale;
        if(args.TryGetProperty("pointsM",out var supplied))
        {
            if(args.TryGetProperty("objectIds",out _)) throw Error("toolkit.invalid");
            points.AddRange(supplied.EnumerateArray().Select(p=>p.Deserialize<PointM>(Json)));
        }
        else foreach(var obj in Objects(args))
        {
            token.ThrowIfCancellationRequested();
            switch(obj.Geometry)
            {
                case Rhino.Geometry.Point point: points.Add(Metric(point.Location,scale)); break;
                case PointCloud cloud: points.AddRange(cloud.GetPoints().Select(p=>Metric(p,scale))); break;
                case Curve curve:
                    if(curve.TryGetPolyline(out var polyline)) points.AddRange(polyline.Select(p=>Metric(p,scale)));
                    else
                    {
                        using var sampled=curve.ToPolyline(Document.ModelAbsoluteTolerance,Document.ModelAngleToleranceRadians,0,0);
                        if(sampled is null || !sampled.TryGetPolyline(out polyline)) throw Error("toolkit.unsupported");
                        points.AddRange(polyline.Select(p=>Metric(p,scale)));
                    }
                    break;
                default: throw Error("toolkit.unsupported");
            }
            if(points.Count>10000) throw Error("toolkit.limit");
        }
        var report=TerrainAndLaserSliceEngine.Triangulate(points,locale,token);
        using var native=new Mesh(); native.Vertices.UseDoublePrecisionVertices=true;
        foreach(var point in report.VerticesM) native.Vertices.Add(Native(point,scale));
        foreach(var triangle in report.Triangles) native.Faces.AddFace(triangle.A,triangle.B,triangle.C);
        native.Normals.ComputeNormals(); native.Compact(); Check(native.IsValid);
        return Commit(() =>
        {
            using var attributes=new ObjectAttributes(); attributes.SetUserString("miki:toolkit","terrain"); var id=Add(native,attributes);
            return Result(new { committed=true, objectId=id, vertices=report.VerticesM.Count, triangles=report.Triangles.Count, report.AreaM2,report.MaxSlopeDegrees,report.DuplicatePointsRemoved,geometry=host.InspectGeometry(id) },[id]);
        },token);
    }

    private ToolCallResult Slice(JsonElement args, CancellationToken token)
    {
        var obj=host.FindObject(Guid.Parse(args.GetProperty("meshObjectId").GetString()!));
        if(obj.Geometry is not Mesh mesh || !mesh.IsValid) throw Error("toolkit.unsupported");
        var scale=Scale; var points=Enumerable.Range(0,mesh.Vertices.Count).Select(i=>Metric(mesh.Vertices.Point3dAt(i),scale)).ToArray(); var triangles=new List<Triangle>();
        foreach(var face in mesh.Faces)
        {
            var triangle=new Triangle(face.A,face.B,face.C);
            if(PointM.Cross(points[triangle.B]-points[triangle.A],points[triangle.C]-points[triangle.A]).Z<0) triangle=new(face.C,face.B,face.A);
            triangles.Add(triangle);
            if(face.IsQuad)
            {
                triangle=new(face.A,face.C,face.D);
                if(PointM.Cross(points[triangle.B]-points[triangle.A],points[triangle.C]-points[triangle.A]).Z<0) triangle=new(face.D,face.C,face.A);
                triangles.Add(triangle);
            }
        }
        var request=new LaserSliceRequest(Number(args,"minElevationM",0),Number(args,"maxElevationM",0),Number(args,"scaleDenominator",500),
            Number(args,"boardThicknessMm",2),Number(args,"sheetWidthMm",600),Number(args,"sheetHeightMm",400),Number(args,"gapMm",2));
        var report=TerrainAndLaserSliceEngine.Slice(new(points,triangles,0,0,0),request,locale,token);
        var geometries=new List<(GeometryBase Geometry,string Role,string Label)>();
        try
        {
            foreach(var contour in report.Contours)
            {
                token.ThrowIfCancellationRequested();
                var shift=(contour.Sheet-1)*(request.SheetWidthMm+10);
                var loops=contour.LoopsM.Select(loop=>loop.Select(p=>new PointM((shift+contour.OffsetXmm+(p.X-contour.SourceMinM.X)*1000/request.ScaleDenominator)/1000,
                    (contour.OffsetYmm+(p.Y-contour.SourceMinM.Y)*1000/request.ScaleDenominator)/1000,0)).ToArray()).ToArray();
                foreach(var loop in loops) geometries.Add((Polygon(loop,scale),"cut",contour.Label));
                foreach(var line in Engraving(contour.Label,loops,scale)) geometries.Add((line,"engrave",contour.Label));
            }
            for(var sheet=0;sheet<report.SheetCount;sheet++)
            {
                var x=sheet*(request.SheetWidthMm+10)/1000; var width=request.SheetWidthMm/1000; var height=request.SheetHeightMm/1000;
                geometries.Add((Polygon([new(x,0),new(x+width,0),new(x+width,height),new(x,height)],scale),"sheet",$"S{sheet+1:D2}"));
            }
            if(geometries.Any(g=>!g.Geometry.IsValid)) throw Error("toolkit.degenerate");
            if(!Flag(args,"commit"))
            {
                Show("slice",geometries.Select(g=>new PreviewItem(Guid.NewGuid(),PreviewKind.Add,g.Geometry)));
                return Result(new { committed=false, physicalDrawingUnits="metres", report });
            }
            return ClearAfterCommit(Commit(() =>
            {
                var ids=new List<Guid>();
                foreach(var (geometry,role,label) in geometries)
                {
                    token.ThrowIfCancellationRequested(); using var attributes=new ObjectAttributes { Name=label+"_"+role };
                    attributes.SetUserString("miki:toolkit","laser-slice"); attributes.SetUserString("miki:laser:role",role); attributes.SetUserString("miki:laser:label",label);
                    ids.Add(Add(geometry,attributes));
                }
                return Result(new { committed=true, physicalDrawingUnits="metres", report, objects=ids.Select(host.InspectGeometry).ToArray() },ids);
            },token));
        }
        finally { foreach(var geometry in geometries) geometry.Geometry.Dispose(); }
    }

    private IEnumerable<LineCurve> Engraving(string label,PointM[][] loops,double scale)
    {
        var all=loops.SelectMany(p=>p).ToArray(); var minX=all.Min(p=>p.X); var maxX=all.Max(p=>p.X); var minY=all.Min(p=>p.Y); var maxY=all.Max(p=>p.Y);
        bool Inside(PointM p)
        {
            var inside=false;
            foreach(var loop in loops) for(var i=1;i<loop.Length;i++)
            {
                var a=loop[i-1]; var b=loop[i];
                if((a.Y>p.Y)!=(b.Y>p.Y) && p.X<(b.X-a.X)*(p.Y-a.Y)/(b.Y-a.Y)+a.X) inside=!inside;
            }
            return inside;
        }
        var best=default(PointM); var clearance=0d;
        for(var x=1;x<20;x++) for(var y=1;y<20;y++)
        {
            var p=new PointM(minX+(maxX-minX)*x/20,minY+(maxY-minY)*y/20); if(!Inside(p)) continue;
            var distance=double.MaxValue;
            foreach(var loop in loops) for(var i=1;i<loop.Length;i++)
            {
                var d=loop[i]-loop[i-1]; var t=Math.Clamp(PointM.Dot(p-loop[i-1],d)/PointM.Dot(d,d),0,1);
                distance=Math.Min(distance,(p-loop[i-1]-d*t).Length);
            }
            if(distance>clearance) { clearance=distance; best=p; }
        }
        var height=Math.Min(.003,clearance/(label.Length*.4+1));
        if(height*.2<Document.ModelAbsoluteTolerance*scale) throw Error("toolkit.degenerate");
        var origin=best-new PointM(label.Length*.4*height,.5*height);
        // Single-stroke seven-segment labels are real engraving curves and have no font/runtime dependency.
        PointM[] nodes=[new(0,1),new(.6,1),new(.6,.5),new(.6,0),new(0,0),new(0,.5)];
        (int A,int B)[] segments=[(0,1),(1,2),(2,3),(3,4),(4,5),(5,0),(5,2)];
        string[] digits=["012345","12","01643","01236","1256","05236","054236","012","0123456","012356"];
        for(var i=0;i<label.Length;i++)
        {
            var strokes=label[i]=='L' ? "543" : digits[label[i]-'0'];
            foreach(var s in strokes)
            {
                var (a,b)=segments[s-'0']; var shift=origin+new PointM(i*.8*height,0);
                yield return new LineCurve(Native(shift+nodes[a]*height,scale),Native(shift+nodes[b]*height,scale));
            }
        }
    }
}
