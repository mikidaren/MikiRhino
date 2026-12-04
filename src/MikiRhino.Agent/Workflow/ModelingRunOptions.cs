using MikiRhino.Agent.Localization;
using MikiRhino.Core.Configuration;

namespace MikiRhino.Agent.Workflow;

public sealed record ModelingRunOptions(
    bool ArchitecturalMode = true,
    bool EnablePromptCaching = false,
    int MaxModelCalls = 36,
    int MaxOutputTokens = 4096,
    string Locale = "en",
    bool ParametricMode = false,
    IReadOnlyList<DesignConstraint>? Constraints = null,
    bool ProgressiveSkillDiscovery = false,
    bool YoloMode = false)
{
    public void Validate()
    {
        if (MaxModelCalls is < 1 or > 100 || MaxOutputTokens is < 1 or > 1_000_000 || Locale is not ("en" or "zh-CN"))
            throw AgentI18n.Error("run.invalidOptions");
    }
}
