namespace MikiRhino.Host.Abstractions;

public sealed record DocumentSnapshot(
    uint DocumentSerial,
    string DocumentName,
    string Units,
    double Tolerance,
    string ActiveViewport,
    int LayerCount,
    int SelectionCount);
