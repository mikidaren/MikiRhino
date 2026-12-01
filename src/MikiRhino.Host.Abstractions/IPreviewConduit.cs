using MikiRhino.Host.Abstractions.Localization;

namespace MikiRhino.Host.Abstractions;

public enum PreviewKind { Add, Modify, Delete, Highlight }

/// <summary>Geometry is an opaque host value. The caller owns it; rendering adapters clone values they retain.</summary>
public sealed record PreviewItem(Guid ObjectId, PreviewKind Kind, object? Geometry = null);

public interface IPreviewConduit
{
    IReadOnlyList<PreviewItem> Items { get; }
    void SetPreview(IEnumerable<PreviewItem> items);
    void Highlight(Guid objectId);
    void Clear();
}

public sealed class PreviewState : IPreviewConduit
{
    private IReadOnlyList<PreviewItem> _items = Array.Empty<PreviewItem>();
    public IReadOnlyList<PreviewItem> Items => _items;

    public void SetPreview(IEnumerable<PreviewItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var next = items.ToArray();
        if (next.Any(x => x is null || x.ObjectId == Guid.Empty || !Enum.IsDefined(x.Kind)))
            throw HostI18n.Error("host.preview.invalid");
        _items = Array.AsReadOnly(next);
    }

    public void Highlight(Guid objectId)
    {
        if (objectId == Guid.Empty) throw HostI18n.Error("host.preview.invalid");
        SetPreview(_items.Where(x => x.Kind != PreviewKind.Highlight).Append(new PreviewItem(objectId, PreviewKind.Highlight)));
    }

    public void Clear() => _items = Array.Empty<PreviewItem>();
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
