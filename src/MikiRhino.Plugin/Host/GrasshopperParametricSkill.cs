using System.Text;
using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Skills.Model;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Plugin.Host;

internal sealed partial class GrasshopperToolsAdapter
{
    private ToolCallResult InvokeAssociatedParametricSkill(SkillDefinition skill, object document, GhGraphSnapshot graph,
        GhSkillBinding binding, JsonElement arguments, CancellationToken token)
    {
        if (ManagedGraphs.TryGetValue(document, out var managed) && managed.RhinoSerial != host.DocumentSerial)
            throw Error("gh.documentChanged");
        var source = managed is null && !binding.ReadOnly ? GrasshopperParametricSkillSource.Read(skill,
            Path.GetDirectoryName(typeof(GrasshopperToolsAdapter).Assembly.Location)!, locale) : null;
        if (source is null)
        {
            if (binding.ReadOnly || binding.Patches.Count == 0)
                return Result(true, new { applied = false, graph, proposedPatches = binding.Patches });
            _ = new GhSkillParameterBinder().Bind(skill, arguments, ReadGraph(document), locale);
            return ApplyParameters(document, binding.Patches, token);
        }

        var runtime = graph.RuntimeId ?? throw Error("gh.documentChanged");
        RequireIdentity(document, runtime); RequireIdle(document); host.RequirePreviewUnchanged();
        NormalizeParametricLayout(document);
        var revision = ParameterRevision(document);
        string RhinoRevision() => SyncSceneSnapshot.Hash(JsonSerializer.Serialize(SyncSceneSnapshot.Capture(host.BoundDocument(), token), JsonOptions));
        var rhinoRevision = RhinoRevision();
        var builder = Builder() ?? throw Error("gh.liveUnavailable");
        IReadOnlyList<GrasshopperParametricObject> expected;
        var reference = builder.NewDocument();
        try
        {
            Set(reference, "Enabled", false);
            var archiveType = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly => assembly.GetName().Name == "GH_IO")?
                .GetType("GH_IO.Serialization.GH_Archive") ?? throw Error("gh.unsupportedApi");
            var archive = Activator.CreateInstance(archiveType) ?? throw Error("gh.unsupportedApi");
            try
            {
                // GH_Document.Read does not solve or alter Enabled. Never add this reference to a canvas/server.
                if (Call(archive, "Deserialize_Xml", source.Archive) is not true || Call(archive, "ExtractObject", reference, "Definition") is not true ||
                    Get<bool>(reference, "Enabled") || Get<int>(reference, "SolutionDepth") != 0 || Get<int>(reference, "ScheduleDelay") >= 0 ||
                    Get<Guid>(reference, "DocumentID") != source.Plan.DocumentId) throw Error("gh.graphUnmanaged");
                expected = ParametricObjects(reference, source.Plan);
            }
            finally { (archive as IDisposable)?.Dispose(); }
        }
        finally { (reference as IDisposable)?.Dispose(); }

        ManagedGraph? adoption = null;
        void Verify(bool solved)
        {
            token.ThrowIfCancellationRequested(); RequireIdentity(document, runtime); RequireIdle(document);
            source.RequireUnchanged(locale);
            if (Get<Guid>(document, "DocumentID") != source.Plan.DocumentId || RhinoRevision() != rhinoRevision)
                throw Error("gh.documentChanged");
            GrasshopperParametricSkillState.RequireSame(expected, ParametricObjects(document, source.Plan), locale);
            var current = ReadGraph(document, source.Plan);
            var sliders = current.Parameters.Where(control => control.Kind == GhParameterKind.Slider).ToArray();
            if (new GhParameterPatchPlanner().Plan(current, sliders.Select(control =>
                new GhParameterRequest(control.InstanceGuid.ToString("D"), control.CurrentValue)).ToArray(), locale: locale).Any(patch => !patch.ClampedOrValid))
                throw Error("gh.graphUnmanaged");
            if (skill.Id == "twisted-tower")
            {
                // Typed choices are checked against the actual live values as well as
                // the patch request. Adoption cannot bless an out-of-contract panel.
                var optionNames = new[] { "footprint_shape", "twist_profile", "include_balustrades", "include_core_podium_crown" };
                var observedOptions = current.Parameters.Where(control => optionNames.Contains(control.NickName, StringComparer.Ordinal))
                    .ToDictionary(control => control.NickName, control => control.CurrentValue, StringComparer.Ordinal);
                if (observedOptions.Count != optionNames.Length ||
                    new GhSkillParameterBinder().Bind(skill, JsonSerializer.SerializeToElement(observedOptions), current, locale)
                        .Patches.Any(patch => !patch.ClampedOrValid)) throw Error("gh.graphUnmanaged");
            }
            if (solved)
            {
                if (current.Diagnostics.Any(diagnostic => diagnostic.Level == GhDiagnosticLevel.Error)) throw Error("gh.solveFailed");
                builder.Verify(document, source.Plan, current);
                adoption = new(host.DocumentSerial, source.Plan, GraphRevision(document));
            }
        }
        Verify(solved: binding.Patches.Count == 0);
        RequireRevision(document, revision);
        _ = new GhSkillParameterBinder().Bind(skill, arguments, ReadGraph(document), locale);
        var result = binding.Patches.Count == 0
            ? Result(true, new { applied = false, graph = ReadGraph(document, source.Plan), proposedPatches = binding.Patches })
            : ApplyParameters(document, binding.Patches, token, expectedRevision: revision, readbackGuard: () => Verify(solved: true));
        // Guard/readback runs before the existing transaction commits. Failed or cancelled solves confer no ownership.
        if (result.Success) ManagedGraphs.AddOrUpdate(document, adoption ?? throw Error("gh.readbackFailed"));
        return result;
    }

    private void NormalizeParametricLayout(object document) => GrasshopperParametricSkillState.NormalizeLayout(Objects(document),
        obj => Get<Guid>(obj, "ComponentGuid") == GhComponentCatalog.GroupType, obj =>
        {
            var attributes = Get<object>(obj, "Attributes");
            // Components lay out their own linked ports. Groups must follow their members.
            Call(attributes, "ExpireLayout");
            Call(attributes, "PerformLayout");
        });

    private IReadOnlyList<GrasshopperParametricObject> ParametricObjects(object document, GhLiveBuildPlan plan)
    {
        var expected = plan.Nodes.ToDictionary(node => node.InstanceGuid, node => node.TypeGuid);
        foreach (var group in plan.Groups) expected.Add(group.InstanceGuid, GhComponentCatalog.GroupType);
        var objects = Objects(document);
        if (objects.Length != expected.Count) throw Error("gh.graphUnmanaged");
        NormalizeParametricLayout(document);
        var type = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly => assembly.GetName().Name == "GH_IO")?
            .GetType("GH_IO.Serialization.GH_LooseChunk") ?? throw Error("gh.unsupportedApi");
        var constructor = type.GetConstructor([typeof(string)]) ?? throw Error("gh.unsupportedApi");
        var result = new List<GrasshopperParametricObject>();
        var bytes = 0;
        foreach (var obj in objects)
        {
            var id = Get<Guid>(obj, "InstanceGuid"); var component = Get<Guid>(obj, "ComponentGuid");
            if (!expected.TryGetValue(id, out var expectedType) || component != expectedType ||
                obj.GetType().GetInterfaces().Any(contract => contract.Name == "IGH_PlaceholderObject")) throw Error("gh.graphUnmanaged");
            var chunk = constructor.Invoke(["ParametricSkill"]);
            try
            {
                if (Call(obj, "Write", chunk) is not true || Call(chunk, "Serialize_Xml") is not string xml) throw Error("gh.unsupportedApi");
                bytes = checked(bytes + Encoding.UTF8.GetByteCount(xml));
                if (bytes > 8 * 1024 * 1024) throw Error("gh.graphTooLarge");
                var script = component == GhComponentCatalog.Standard.Components["Python3Script"].TypeGuid
                    ? GrasshopperScriptSource.Open(obj, locale).SourceHash : null;
                var node = plan.Nodes.FirstOrDefault(n => n.InstanceGuid == id)?.Node;
                var mutableOption = plan.Recipe.Name == "Twisted Tower" ? node switch
                {
                    { Id: "input_footprint_shape" or "input_twist_profile", Component: "Panel" } => "UserText",
                    { Id: "input_include_balustrades" or "input_include_core_podium_crown", Component: "BooleanToggle" } => "ToggleValue",
                    _ => null
                } : null;
                result.Add(new(id, component, obj.GetType().FullName!, GrasshopperParametricSkillState.Fingerprint(xml,
                    component == GhComponentCatalog.Standard.Components["NumberSlider"].TypeGuid, mutableOption), script));
            }
            finally { (chunk as IDisposable)?.Dispose(); }
        }
        return result;
    }
}
