using MikiRhino.Skills.Model;

namespace MikiRhino.Skills.Loading;

/// <summary>Parses portable metadata and validates its catalog and relative-entry contracts without executing it.</summary>
public sealed class SkillParser
{
    public SkillParseResult Parse(string markdown, string rootDirectory, SkillScope scope = SkillScope.BuiltIn)
    {
        var parsed = new SkillFrontmatterParser().Parse(markdown, rootDirectory, scope);
        if (!parsed.IsValid) return parsed;
        var validated = new SkillValidator().Validate(parsed.Skill!);
        return new(validated.Skill, validated.Errors);
    }
}
