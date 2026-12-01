namespace MikiRhino.Skills.Localization;

public static class SkillI18n
{
    private static readonly IReadOnlyDictionary<string, (string En, string Zh)> Messages =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["skill.invalidMetadata"] = ("A skill metadata field has an invalid type or value.", "技能元数据字段的类型或值无效。"),
            ["skill.frontmatterMissing"] = ("SKILL.md must start with a YAML frontmatter delimiter.", "SKILL.md 必须以 YAML 元数据分隔符开头。"),
            ["skill.frontmatterUnclosed"] = ("The YAML frontmatter closing delimiter is missing.", "缺少 YAML 元数据结束分隔符。"),
            ["skill.invalidYaml"] = ("The skill frontmatter is not valid YAML.", "技能元数据不是有效的 YAML。"),
            ["skill.duplicateField"] = ("Duplicate YAML mapping keys are not allowed.", "不允许重复的 YAML 映射键。"),
            ["skill.unsupportedYaml"] = ("YAML aliases, anchors, tags, and complex mapping keys are not supported.", "不支持 YAML 别名、锚点、标签与复杂映射键。"),
            ["skill.tooLarge"] = ("The skill document or frontmatter exceeds the size limit.", "技能文档或元数据超过大小限制。"),
            ["skill.tooDeep"] = ("The skill frontmatter exceeds the nesting or node limit.", "技能元数据超过嵌套深度或节点数量限制。"),
            ["skill.invalidId"] = ("The skill ID must be a lowercase kebab-case identifier.", "技能编号必须使用小写字母及连字符格式。"),
            ["skill.invalidName"] = ("The skill name is required.", "需要提供技能名称。"),
            ["skill.invalidVersion"] = ("The skill version must be a valid semantic version.", "技能版本必须符合语义化版本格式。"),
            ["skill.invalidSlash"] = ("The slash command must match the supported lowercase command syntax.", "斜杠命令必须符合规定的小写命令语法。"),
            ["skill.invalidDescription"] = ("The skill description is required.", "需要提供技能说明。"),
            ["skill.invalidMode"] = ("The skill execution mode is invalid.", "技能执行模式无效。"),
            ["skill.invalidScope"] = ("The skill scope is invalid.", "技能作用域无效。"),
            ["skill.invalidRhinoVersions"] = ("Supported Rhino versions must be specified as 8 or 9.", "支持的 Rhino 版本必须指定为 8 或 9。"),
            ["skill.invalidTags"] = ("Skill tags must be non-empty and unique.", "技能标签不得为空或重复。"),
            ["skill.invalidParameters"] = ("Skill parameters must contain a valid JSON object schema.", "技能参数必须包含有效的 JSON 对象架构。"),
            ["skill.invalidRoot"] = ("The skill root directory is invalid.", "技能根目录无效。"),
            ["skill.unsafePath"] = ("The entry script must be a safe relative file path within the skill directory.", "入口脚本必须使用技能目录内的安全相对文件路径。"),
            ["skill.readFailed"] = ("The skill file could not be read.", "无法读取技能文件。"),
            ["skill.scopeConflict"] = ("A skill in this scope conflicts with an earlier skill ID or slash command.", "此作用域内的技能与先前技能的编号或斜杠命令冲突。"),
            ["skill.invalidCatalog"] = ("The skill catalog contains invalid or conflicting entries.", "技能目录包含无效或相互冲突的条目。"),
            ["skill.invalidInvocation"] = ("The slash-command arguments are invalid.", "斜杠命令参数无效。"),
        };

    public static string Text(string key, string locale = "en")
    {
        var value = Messages.TryGetValue(key, out var found) ? found : Messages["skill.invalidMetadata"];
        return locale == "zh-CN" ? value.Zh : value.En;
    }

    public static InvalidOperationException Error(string key, string locale = "en")
    {
        var error = new InvalidOperationException(Text(key, locale));
        error.Data["i18nKey"] = key;
        return error;
    }
}
