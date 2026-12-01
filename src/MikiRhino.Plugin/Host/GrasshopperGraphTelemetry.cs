using System.Collections;
using System.Drawing;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Models;
using MikiRhino.Tools.Grasshopper.Serialization;

namespace MikiRhino.Plugin.Host;

internal sealed partial class GrasshopperToolsAdapter
{
    private static Dictionary<Guid, (string? Id, string Title)> ReadGroups(object[] objects, GhLiveBuildPlan? plan, Guid documentId)
    {
        var known = plan?.Groups.ToDictionary(group => group.InstanceGuid);
        var members = new Dictionary<Guid, (string?, string)>();
        var stageIds = GhCanvasTidyEngine.StageGroupIds(documentId);
        var groups = objects.Where(obj => IsType(obj, "Grasshopper.Kernel.Special.GH_Group"));
        // Membership can overlap a user group. Prioritize verified stage groups, including after reopening the file.
        foreach (var group in groups.OrderByDescending(obj => stageIds.TryGetValue((Guid)GetOptional(obj, "InstanceGuid")!, out var stage) &&
            GetOptional(obj, "Description") as string == GrasshopperTidyGroupOwnership.Marker(documentId, stage)))
        {
            var title = GetOptional(group, "NickName") as string ?? "";
            var stage = known?.GetValueOrDefault((Guid)GetOptional(group, "InstanceGuid")!)?.StageId
                ?? GhRecipeStage.Canonical.FirstOrDefault(s => s.Title == title || s.Id == title)?.Id;
            foreach (var id in Enumerate(GetOptional(group, "ObjectIDs")).OfType<Guid>())
                members.TryAdd(id, (stage, title));
        }
        return members;
    }

    private static IReadOnlyList<string>? TreeBadges(object obj, GhOutputBudget budget)
    {
        var parameters = GetOptional(obj, "Params");
        var outputs = parameters is null ? [obj] : Enumerate(GetOptional(parameters, "Output"));
        var badges = new List<string>();
        foreach (var output in outputs)
        {
            var data = GetOptional(output, "VolatileData");
            if (data is null) continue;
            var paths = Enumerate(GetOptional(data, "Paths"));
            var branches = Enumerate(GetOptional(data, "Branches"));
            foreach (var (path, branch) in paths.Zip(branches))
            {
                if (branch is not IList entries || entries.Count == 0) continue;
                var type = entries[0] is { } item ? GetOptional(item, "TypeName") as string : null;
                badges.Add(budget.Text(FormattableString.Invariant($"{path} x {entries.Count} {type}").TrimEnd(), 512));
                if (badges.Count == 8) return badges;
            }
        }
        return badges.Count == 0 ? null : badges;
    }

    private GhComponent InspectComponent(object obj, Guid id, string name, bool locked, GhOutputBudget budget,
        Dictionary<Guid, (string? Id, string Title)> stages)
    {
        var pivot = GetOptional(obj, "Attributes") is { } attributes ? GetOptional(attributes, "Pivot") as PointF? : null;
        var rect = GetOptional(obj, "Attributes") is { } attr ? GetOptional(attr, "Bounds") as RectangleF? : null;
        var stage = stages.GetValueOrDefault(id);
        var time = GetOptional(obj, "ProcessorTime") as TimeSpan?;
        var health = GetOptional(obj, "RuntimeMessageLevel")?.ToString() switch
        {
            "Error" => GhComponentHealth.Error, "Warning" => GhComponentHealth.Warning, _ => GhComponentHealth.Ok
        };
        return new(id, Get<Guid>(obj, "ComponentGuid"), budget.Text(Get<string>(obj, "Name"), 1024), name,
            locked, StageId: stage.Id, StageTitle: stage.Title is null ? null : budget.Text(stage.Title, 256),
            X: pivot?.X, Y: pivot?.Y, SolveTimeMs: time?.TotalMilliseconds, Health: health, OutputTreeBadges: TreeBadges(obj, budget),
            Width: rect?.Width, Height: rect?.Height, PivotX: pivot?.X, PivotY: pivot?.Y);
    }
}
