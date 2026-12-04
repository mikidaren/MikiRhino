using System.Text.Json.Serialization;

namespace MikiRhino.Tools.Project.Models;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ProjectNumericConstraint(string Metric, string Op, double Threshold);

public sealed record ProjectContractCheck(Guid Id, string Key, string Status,
    ProjectNumericConstraint Spec, double? Actual, string FixHint, string MeasurementSource);

public sealed record ProjectBrainVerification(Guid ProjectId, int Revision, string Status, bool CanAccept,
    ProjectContractCheck[] ContractChecks, string[] ConflictKeys, bool Available = true);
