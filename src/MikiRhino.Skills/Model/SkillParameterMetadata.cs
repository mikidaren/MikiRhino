namespace MikiRhino.Skills.Model;

/// <summary>Author-facing slider metadata, kept separate from the executable JSON schema.</summary>
public sealed record SkillParameterMetadata(string Name, string Label, string LabelZh,
    decimal Min, decimal Max, decimal Step, decimal Default, string Unit);
