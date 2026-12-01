using MikiRhino.Tools.Grasshopper.Localization;

namespace MikiRhino.Plugin.Host;

internal static class GrasshopperGraphCheckpoint
{
    // GH_Panel.Read clears the "Panel"/"Post-It™" nicknames and fixes line endings. Use the
    // non-solving public UserText setter, not SetUserText, to preserve the exact live values.
    internal static void RestorePanel(object source, object copy, string locale)
    {
        foreach (var name in new[] { "NickName", "UserText" })
        {
            var property = source.GetType().GetProperty(name);
            if (property?.GetMethod?.IsPublic != true || property.SetMethod?.IsPublic != true ||
                property.GetValue(source) is not string value) throw GhI18n.Error("gh.unsupportedApi", locale);
            property.SetValue(copy, value);
            if (!Equals(property.GetValue(copy), value)) throw GhI18n.Error("gh.readbackFailed", locale);
        }
    }

    // GH_Component.RuntimeMessages appends its parameter messages to its own messages.
    // Remove that suffix exactly, including duplicates, before restoring the component itself.
    internal static IEnumerable<string> OwnMessages(string[] aggregate, string[] parameterMessages, string locale)
    {
        var count = aggregate.Length - parameterMessages.Length;
        if (count < 0 || !aggregate.AsSpan(count).SequenceEqual(parameterMessages)) throw GhI18n.Error("gh.readbackFailed", locale);
        return aggregate.Take(count);
    }
}
