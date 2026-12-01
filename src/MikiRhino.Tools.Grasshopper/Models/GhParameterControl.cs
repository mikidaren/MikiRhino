using System.Text.Json;

namespace MikiRhino.Tools.Grasshopper.Models;

public enum GhParameterKind { Slider, Panel, BooleanToggle }
public enum GhSliderAccuracy { Float, Integer, Even, Odd }

public sealed record GhParameterControl(
    Guid InstanceGuid,
    string NickName,
    GhParameterKind Kind,
    JsonElement CurrentValue,
    decimal? Min = null,
    decimal? Max = null,
    int? Decimals = null,
    bool Locked = false,
    bool HasSources = false,
    bool HasExpression = false,
    GhSliderAccuracy Accuracy = GhSliderAccuracy.Float);
