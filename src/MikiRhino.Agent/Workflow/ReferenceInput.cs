using MikiRhino.Agent.Localization;

namespace MikiRhino.Agent.Workflow;

public sealed record ReferenceInput(string Units, double? Width = null)
{
    public ReferenceInput InUnits(string units)
    {
        if (string.IsNullOrWhiteSpace(units)) throw AgentI18n.Error("workflow.invalidUnits");
        return this with { Units = units, Width = string.Equals(Units, units, StringComparison.Ordinal) ? Width : null };
    }
}
