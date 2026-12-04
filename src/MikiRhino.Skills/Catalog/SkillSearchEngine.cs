using MikiRhino.Skills.Model;

namespace MikiRhino.Skills.Catalog;

public sealed record SkillSearchMatch(SkillDefinition Skill, int Score);

/// <summary>Deterministic weighted token matching. Names and commands outrank prose; CJK matches substrings.</summary>
public sealed class SkillSearchEngine(SkillCatalog catalog)
{
    public IReadOnlyList<SkillSearchMatch> Search(string? query, string? category = null, int limit = 10)
    {
        if (limit < 1) return [];
        var tokens = (query ?? "").Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return catalog.EnabledSkills.Where(skill => string.IsNullOrWhiteSpace(category) ||
                string.Equals(category, skill.Category, StringComparison.OrdinalIgnoreCase))
            .Select(skill => new SkillSearchMatch(skill, Score(skill, tokens)))
            .Where(match => tokens.Length == 0 || match.Score > 0)
            .OrderByDescending(match => match.Score).ThenBy(match => match.Skill.Id, StringComparer.Ordinal)
            .Take(limit).ToArray();
    }

    private static int Score(SkillDefinition skill, string[] tokens)
    {
        var fields = new[] { (skill.Id, 100), (skill.SlashCommand, 100), (skill.Name, 70), (skill.NameZh, 70),
            (skill.Category, 35), (skill.Description, 10), (skill.DescriptionZh, 10) }
            .Concat(skill.Tags.Select(tag => (tag, 50))).ToArray();
        long total = 0;
        var matched = 0;
        foreach (var token in tokens)
        {
            var score = fields.Where(field => field.Item1.Contains(token, StringComparison.OrdinalIgnoreCase))
                .Select(field => field.Item2 * (string.Equals(field.Item1, token, StringComparison.OrdinalIgnoreCase) ? 2 : 1))
                .DefaultIfEmpty(0).Max();
            if (score == 0) continue;
            matched++;
            total += score;
        }
        // Reward coverage without discarding useful partial matches.
        return tokens.Length == 0 ? 0 : (int)Math.Min(int.MaxValue, total + total * matched / tokens.Length);
    }
}
