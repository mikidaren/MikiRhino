using MikiRhino.Host.Abstractions.Localization;

namespace MikiRhino.Host.Abstractions;

public enum PreviewKind { Add, Modify, Delete, Highlight }
public enum HudSeverity { Info, Warning, Error, Success }
public sealed record HudPoint3D(double X, double Y, double Z);
public sealed record HudCallout(Guid? ObjectId, HudPoint3D AnchorM, string Label, HudSeverity Severity = HudSeverity.Info);

/// <summary>Geometry is an opaque host value. The caller owns it; rendering adapters clone values they retain.</summary>
public sealed record PreviewItem(Guid ObjectId, PreviewKind Kind, object? Geometry = null);

public interface IPreviewConduit
{
    IReadOnlyList<PreviewItem> Items { get; }
    // HUD is optional for existing third-party conduits; old geometry-only implementations remain valid.
    IReadOnlyList<HudCallout> Callouts => Array.Empty<HudCallout>();
    string? Banner => null;
    void SetPreview(IEnumerable<PreviewItem> items);
    void SetCallouts(IEnumerable<HudCallout> callouts) => new PreviewState().SetCallouts(callouts);
    void SetBanner(string? banner) => new PreviewState().SetBanner(banner);
    void Highlight(Guid objectId);
    void Clear();
}

public sealed class PreviewState : IPreviewConduit
{
    public const int MaximumCallouts = 256;
    public const int MaximumVisibleCallouts = 24;
    public const int MaximumBannerLength = 160;
    private IReadOnlyList<PreviewItem> _items = Array.Empty<PreviewItem>();
    public IReadOnlyList<PreviewItem> Items => _items;
    /// <summary>Changes whenever geometry is replaced or released, before native redraw callbacks can fail.</summary>
    public long GeometryRevision { get; private set; }
    public IReadOnlyList<HudCallout> Callouts { get; private set; } = Array.Empty<HudCallout>();
    public string? Banner { get; private set; }

    public void SetPreview(IEnumerable<PreviewItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var next = items.ToArray();
        if (next.Any(x => x is null || x.ObjectId == Guid.Empty || !Enum.IsDefined(x.Kind)))
            throw HostI18n.Error("host.preview.invalid");
        _items = Array.AsReadOnly(next);
        GeometryRevision++;
    }

    public void Highlight(Guid objectId)
    {
        if (objectId == Guid.Empty) throw HostI18n.Error("host.preview.invalid");
        SetPreview(_items.Where(x => x.Kind != PreviewKind.Highlight).Append(new PreviewItem(objectId, PreviewKind.Highlight)));
    }

    public void SetCallouts(IEnumerable<HudCallout> callouts)
    {
        ArgumentNullException.ThrowIfNull(callouts);
        var next = callouts.Take(MaximumCallouts + 1).ToArray();
        if (next.Length > MaximumCallouts || next.Any(x => x is null || x.AnchorM is null || x.ObjectId == Guid.Empty ||
            !Enum.IsDefined(x.Severity) || !double.IsFinite(x.AnchorM.X) || !double.IsFinite(x.AnchorM.Y) || !double.IsFinite(x.AnchorM.Z) ||
            string.IsNullOrWhiteSpace(x.Label) || x.Label.Length > SelectionSummary.MaximumLabelLength || SelectionSummary.CleanLabel(x.Label).Length == 0))
            throw HostI18n.Error("host.hud.invalid");
        Callouts = Array.AsReadOnly(next.Select(x => x with { Label = SelectionSummary.CleanLabel(x.Label) }).ToArray());
    }

    public void SetBanner(string? banner)
    {
        if (banner?.Length > MaximumBannerLength) throw HostI18n.Error("host.hud.invalid");
        var text = SelectionSummary.CleanLabel(banner, MaximumBannerLength);
        Banner = text.Length == 0 ? null : text;
    }

    public void Clear()
    {
        _items = Array.Empty<PreviewItem>();
        GeometryRevision++;
        Callouts = Array.Empty<HudCallout>();
        Banner = null;
    }
}

/// <summary>Composes sequential tool changes into the net object diff for one modeling turn.</summary>
public sealed class ObjectDiffState
{
    private readonly Dictionary<Guid, PreviewKind> _items = [];
    public IReadOnlyList<PreviewItem> Items => Array.AsReadOnly(_items.OrderBy(item => item.Key)
        .Select(item => new PreviewItem(item.Key, item.Value)).ToArray());

    public void Apply(ToolCallResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var created = result.CreatedIds?.ToArray() ?? [];
        var modified = result.ModifiedIds?.ToArray() ?? [];
        var deleted = result.DeletedIds?.ToArray() ?? [];
        if (created.Concat(modified).Concat(deleted).Any(id => id == Guid.Empty))
            throw HostI18n.Error("host.preview.invalid");
        Merge(created, PreviewKind.Add);
        Merge(modified, PreviewKind.Modify);
        Merge(deleted, PreviewKind.Delete);
    }

    public void Clear() => _items.Clear();

    private void Merge(IEnumerable<Guid> ids, PreviewKind next)
    {
        foreach (var id in ids)
        {
            if (_items.TryGetValue(id, out var previous))
            {
                if (previous == PreviewKind.Add && next == PreviewKind.Delete) { _items.Remove(id); continue; }
                if (previous == PreviewKind.Add && next == PreviewKind.Modify) continue;
                if (previous == PreviewKind.Delete && next == PreviewKind.Add) { _items[id] = PreviewKind.Modify; continue; }
            }
            _items[id] = next;
        }
    }
}
