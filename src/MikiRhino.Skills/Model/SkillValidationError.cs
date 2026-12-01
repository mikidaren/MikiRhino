using MikiRhino.Skills.Localization;

namespace MikiRhino.Skills.Model;

public sealed record SkillValidationError(string Code, string? Field = null, string? SourcePath = null)
{
    public string Message => SkillI18n.Text(Code);
    public string GetMessage(string locale) => SkillI18n.Text(Code, locale);
}

public sealed record SkillParseResult(SkillDefinition? Skill, IReadOnlyList<SkillValidationError> Errors)
{
    public bool IsValid => Skill is not null && Errors.Count == 0;
}

public sealed record SkillValidationResult(SkillDefinition? Skill, IReadOnlyList<SkillValidationError> Errors)
{
    public bool IsValid => Skill is not null && Errors.Count == 0;
}
