using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Grasshopper.Localization;

namespace MikiRhino.Plugin.Host;

internal static class GrasshopperGraphFinalization
{
    // GH disposal can call third-party document callbacks. Every owned resource must have its
    // own cleanup attempt even after another callback fails, including during an earlier rollback.
    internal static ToolCallResult? Finish(ToolCallResult? committed, ToolCallResult? finalizationReceipt,
        Exception? primaryFailure, string locale, params Action[] releases)
    {
        var failures = new List<Exception>();
        foreach (var release in releases)
        {
            try { release(); }
            catch (Exception error) { failures.Add(error); }
        }
        if (failures.Count == 0) return committed;
        if (committed is not null) return finalizationReceipt ?? committed;
        if (primaryFailure is not null) failures.Insert(0, primaryFailure);
        var combined = new AggregateException(GhI18n.Text("gh.rollbackFailed", locale), failures);
        combined.Data["i18nKey"] = "gh.rollbackFailed";
        throw combined;
    }
}
