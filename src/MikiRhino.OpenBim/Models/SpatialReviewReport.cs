namespace MikiRhino.OpenBim.Models;
public sealed record Finding(string Code, string[] ElementIds, double? Measured = null);
public sealed record SpatialReviewReport(bool Passed, string Fingerprint, Finding[] AreaFindings, Finding[] OverlapFindings,
    Finding[] OpeningFindings, Finding[] CirculationFindings, string[] FailingElementIds, string Disclaimer);
