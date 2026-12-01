using System.Collections.ObjectModel;
using MikiRhino.Host.Abstractions.Localization;

namespace MikiRhino.Host.Abstractions.Bridge;

public sealed record ParameterControlItem(string Name, string Label, double Min, double Max, double Step, double Value, string? Unit = null, string? Kind = null);
public sealed record ParameterControlsEvent(string CardId, string Title, string TargetKind, string TargetId,
    IReadOnlyList<ParameterControlItem> Controls, string? DocumentId = null) : HostToUiEvent;
public sealed record ApplyParametersRequest(string CardId, string TargetKind, string TargetId,
    IReadOnlyDictionary<string, double> Values, bool Commit) : UiToHostRequest;

/// <summary>Only host-issued controls can be applied, to their original document, target and evaluated revision.</summary>
public sealed class ParameterCardRegistry
{
    private sealed record Entry(uint DocumentSerial, string Revision, ParameterControlsEvent Card);
    private readonly Dictionary<string, Entry> _cards = new(StringComparer.Ordinal);

    public ParameterControlsEvent Issue(uint documentSerial, string revision, string title, string targetKind, string targetId,
        IReadOnlyList<ParameterControlItem> controls)
    {
        if (documentSerial == 0 || string.IsNullOrEmpty(revision) || string.IsNullOrWhiteSpace(title) || title.Length > 256 ||
            targetKind is not ("Grasshopper" or "PythonSkill") || string.IsNullOrWhiteSpace(targetId) || targetId.Length > 128 ||
            !ValidControls(controls)) throw Invalid();
        var card = new ParameterControlsEvent(Guid.NewGuid().ToString("N"), title, targetKind, targetId,
            new ReadOnlyCollection<ParameterControlItem>(controls.ToArray()), documentSerial.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (_cards.Count >= 16) _cards.Remove(_cards.Keys.First());
        _cards.Add(card.CardId, new(documentSerial, revision, card));
        return card;
    }

    public ParameterControlsEvent Require(ApplyParametersRequest request, uint documentSerial, string revision)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.CardId) || !_cards.TryGetValue(request.CardId, out var entry) || entry.DocumentSerial != documentSerial ||
            entry.Revision != revision || request.TargetId != entry.Card.TargetId || request.TargetKind != entry.Card.TargetKind ||
            request.Values is null || request.Values.Count != entry.Card.Controls.Count) throw Invalid();
        foreach (var control in entry.Card.Controls)
            if (!request.Values.TryGetValue(control.Name, out var value) || !Allowed(control, value)) throw Invalid();
        return entry.Card;
    }

    public void Clear() => _cards.Clear();

    public static bool ValidControls(IReadOnlyList<ParameterControlItem>? controls) => controls is { Count: > 0 and <= 32 } &&
        controls.All(control => control is not null && !string.IsNullOrWhiteSpace(control.Name) && control.Name.Length <= 128 &&
            !string.IsNullOrWhiteSpace(control.Label) && control.Label.Length <= 256 && control.Unit?.Length is not > 32 &&
            double.IsFinite(control.Min) && double.IsFinite(control.Max) && control.Min < control.Max &&
            double.IsFinite(control.Step) && control.Step > 0 && control.Step <= control.Max - control.Min && control.Min + control.Step != control.Min &&
            double.IsFinite((control.Max - control.Min) / control.Step) && (control.Max - control.Min) / control.Step <= 9007199254740991d &&
            Allowed(control, control.Value) && control.Kind is null or "slider" or "toggle" &&
            (control.Kind != "toggle" || control.Min == 0 && control.Max == 1 && control.Step == 1 && control.Value is 0 or 1)) &&
        controls.Select(control => control.Name).Distinct(StringComparer.Ordinal).Count() == controls.Count;

    private static bool Allowed(ParameterControlItem control, double value)
    {
        if (!double.IsFinite(value) || value < control.Min || value > control.Max) return false;
        var ticks = (value - control.Min) / control.Step;
        return double.IsFinite(ticks) && Math.Abs(ticks - Math.Round(ticks)) <= 1e-6;
    }
    private static InvalidOperationException Invalid() => HostI18n.Error("host.bridge.invalid");
}
