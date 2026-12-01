namespace MikiRhino.Tools.Options.Engines;

/// <summary>A source revision alone does not prove the shared viewport still displays this option.</summary>
public sealed class DesignOptionPreviewOwnership
{
    private (string SetId, string OptionId, long Revision)? _owner;
    public void Capture(string setId, string optionId, long revision) => _owner = (setId, optionId, revision);
    public bool Matches(string setId, string optionId, long revision, bool visible) =>
        visible && _owner is { } owner && owner == (setId, optionId, revision);
    public void Clear() => _owner = null;
}
