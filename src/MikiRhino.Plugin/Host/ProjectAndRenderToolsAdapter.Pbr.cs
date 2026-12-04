using System.Drawing;
using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Project.Engines;
using MikiRhino.Tools.Project.Localization;
using MikiRhino.Tools.Project.Models;
using Rhino;
using Rhino.Display;
using Rhino.DocObjects;

namespace MikiRhino.Plugin.Host;

internal sealed partial class ProjectAndRenderToolsAdapter
{
    private ToolCallResult AssignPbr(RhinoDoc doc, JsonElement args, CancellationToken token)
    {
        var spec = RenderMaterialSpec.Read(args);
        var layers = new HashSet<int>();
        var explicitIds = new HashSet<Guid>();
        if (args.TryGetProperty("layerNames", out var layerNames))
            foreach (var name in layerNames.EnumerateArray())
            {
                var index = doc.Layers.FindByFullPath(name.GetString()!, -1);
                if (index < 0 || doc.Layers[index] is not { IsDeleted: false, IsLocked: false, IsReference: false, IsReferenceParentLayer: false })
                    throw InvalidMaterial();
                layers.Add(index);
            }
        if (args.TryGetProperty("objectIds", out var objectIds))
            foreach (var id in objectIds.EnumerateArray())
            {
                var guid = Guid.Parse(id.GetString()!);
                if (doc.Objects.FindId(guid) is not { IsDeleted: false, IsLocked: false, IsReference: false } obj ||
                    doc.Layers[obj.Attributes.LayerIndex] is not { IsLocked: false, IsReference: false, IsReferenceParentLayer: false })
                    throw InvalidMaterial();
                explicitIds.Add(guid);
            }
        if (layers.Count + explicitIds.Count == 0 || !ModelComponent.IsValidComponentName(spec.Name)) throw InvalidMaterial();
        var inheritedIds = RhinoCadHost.Objects(doc).Where(obj => layers.Contains(obj.Attributes.LayerIndex) &&
            obj.Attributes.MaterialSource == ObjectMaterialSource.MaterialFromLayer).Select(obj => obj.Id).ToHashSet();
        var affected = inheritedIds.Union(explicitIds).Order().ToArray();
        token.ThrowIfCancellationRequested();

        // Use Rhino's native document MaterialTable and assignment indices. The PBR payload
        // is persisted in the 3dm and participates in the document's own Undo record.
        using var transaction = host.BeginTransaction(ProjectRenderI18n.Text("render_assign_pbr_material", locale));
        var color = ColorTranslator.FromHtml(spec.BaseColorHex);
        bool Matches(Material material)
        {
            if (material.IsDeleted || material.IsReference || !material.IsPhysicallyBased) return false;
            var pbr = material.PhysicallyBased;
            return pbr.BaseColor.AsSystemColor().ToArgb() == color.ToArgb() &&
                Near(pbr.Roughness, spec.Roughness) && Near(pbr.Metallic, spec.Metallic) &&
                Near(pbr.Opacity, spec.Opacity) && Near(pbr.OpacityIOR, spec.Ior);
        }
        var existing = doc.Materials.Where(m => !m.IsDeleted && string.Equals(m.Name, spec.Name, StringComparison.OrdinalIgnoreCase)).ToArray();
        var match = existing.FirstOrDefault(Matches);
        int materialIndex;
        if (match is not null) materialIndex = match.Index;
        else
        {
            // Never modify a pre-existing material that could affect unrelated objects.
            var name = spec.Name;
            if (existing.Length != 0)
            {
                var names = doc.Materials.Where(m => !m.IsDeleted).Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var stem = spec.Name.Length <= 90 ? spec.Name : spec.Name[..90];
                for (var suffix = 2; ; suffix++)
                {
                    name = stem + "-" + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    if (!names.Contains(name)) break;
                }
            }
            using var material = new Material { Name = name };
            material.ToPhysicallyBased();
            var pbr = material.PhysicallyBased;
            pbr.BaseColor = new Color4f(color);
            pbr.Roughness = spec.Roughness;
            pbr.Metallic = spec.Metallic;
            pbr.Opacity = spec.Opacity;
            pbr.OpacityIOR = spec.Ior;
            materialIndex = doc.Materials.Add(material);
            if (materialIndex < 0) throw InvalidMaterial();
        }
        var stored = doc.Materials[materialIndex];
        if (!Matches(stored)) throw InvalidMaterial();
        var render = stored.RenderMaterial ?? throw InvalidMaterial();
        bool MatchesRender(Rhino.Render.RenderMaterial? value)
        {
            if (value is null || value.Id != render.Id) return false;
            using var simulated = value.ToMaterial(Rhino.Render.RenderTexture.TextureGeneration.Disallow);
            return Matches(simulated);
        }
        foreach (var index in layers.Order())
        {
            token.ThrowIfCancellationRequested();
            doc.Layers[index].RenderMaterial = render;
            if (!MatchesRender(doc.Layers[index].RenderMaterial)) throw InvalidMaterial();
        }
        foreach (var id in explicitIds.Order())
        {
            token.ThrowIfCancellationRequested();
            if (!doc.Objects.ModifyRenderMaterial(id, render)) throw InvalidMaterial();
        }
        foreach (var id in affected)
        {
            token.ThrowIfCancellationRequested();
            var observed = doc.Objects.FindId(id) ?? throw InvalidMaterial();
            var attributes = observed.Attributes;
            if (explicitIds.Contains(id))
            {
                if (attributes.MaterialSource != ObjectMaterialSource.MaterialFromObject) throw InvalidMaterial();
            }
            else if (attributes.MaterialSource != ObjectMaterialSource.MaterialFromLayer) throw InvalidMaterial();
            if (!MatchesRender(observed.GetRenderMaterial(true))) throw InvalidMaterial();
        }
        using var effective = render.ToMaterial(Rhino.Render.RenderTexture.TextureGeneration.Disallow);
        if (!Matches(effective)) throw InvalidMaterial();
        var actual = effective.PhysicallyBased;
        var rgb = actual.BaseColor.AsSystemColor();
        var payload = JsonSerializer.Serialize(new { materialName = stored.Name, materialIndex,
            baseColorHex = $"#{rgb.R:X2}{rgb.G:X2}{rgb.B:X2}", roughness = actual.Roughness, metallic = actual.Metallic,
            opacity = actual.Opacity, ior = actual.OpacityIOR, layerCount = layers.Count, objectCount = affected.Length,
            explicitObjectCount = explicitIds.Count, inheritedObjectCount = affected.Length - explicitIds.Count }, LinkedContextBudgeter.Json);
        token.ThrowIfCancellationRequested();
        transaction.Complete();
        return new(true, payload, ModifiedIds: affected);
    }

    private static bool Near(double a, double b) => double.IsFinite(a) && Math.Abs(a - b) <= 1e-6;
    private static InvalidDataException InvalidMaterial() => new("project.invalidMaterial");
}
