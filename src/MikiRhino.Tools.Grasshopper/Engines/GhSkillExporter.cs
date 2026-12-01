using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.Skills.Loading;
using MikiRhino.Skills.Model;
using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper.Engines;

public sealed record GhSkillExportRequest(string ProjectRoot, string Slug, string Name, string? NameZh, string Description,
    string Ghx, IReadOnlyList<ParameterControlItem> Controls, string? DescriptionZh = null)
{
    public override string ToString() => nameof(GhSkillExportRequest) + " { Content = [REDACTED] }";
}
public sealed record GhSkillExportResult(string Slug, string SkillPath, string GhxPath);

/// <summary>Publishes a complete, validated skill directory with a single no-overwrite rename.</summary>
public sealed class GhSkillExporter(string locale = "en")
{
    public GhSkillExportResult Export(GhSkillExportRequest request, IEnumerable<string>? secrets = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!GhWorkbenchContractRules.ValidSlug(request.Slug) || !Text(request.Name, 256) || !Text(request.Description, 4096) ||
            request.NameZh?.Length > 256 || request.DescriptionZh?.Length > 4096 || request.Controls is null ||
            request.Controls.Count > 32 || request.Controls.Count > 0 && !ParameterCardRegistry.ValidControls(request.Controls))
            throw Error("gh.export.invalid");
        var known = secrets?.ToArray() ?? [];
        var xml = ScrubArchive(request.Ghx, known);
        var graph = new GhxGraphParser().Parse(xml, locale);
        var schema = Parameters(request.Controls, graph, known);
        var root = Root(request.ProjectRoot);
        var parent = Path.Combine(root, ".miki-rhino", "skills");
        var target = Path.GetFullPath(Path.Combine(parent, request.Slug));
        if (!target.StartsWith(parent + Path.DirectorySeparatorChar, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw Error("gh.export.path");
        RequireSafe(parent); RequireNew(target);
        var staging = Path.Combine(parent, "." + request.Slug + "-" + Guid.NewGuid().ToString("N"));
        var markdown = Markdown(request, schema, known);
        try
        {
            Directory.CreateDirectory(parent); RequireSafe(parent); RequireNew(target); RequireNew(staging);
            Directory.CreateDirectory(staging); RequireSafe(staging);
            Write(Path.Combine(staging, request.Slug + ".ghx"), xml);
            Write(Path.Combine(staging, "SKILL.md"), markdown);
            var parsed = new SkillParser().Parse(markdown, staging, SkillScope.ProjectLocal);
            if (!parsed.IsValid) throw Error("gh.export.invalid");
            _ = new GhSkillParameterBinder().ToToolDescriptor(parsed.Skill!, "export_check", "Export validation", locale);
            _ = new GhxGraphParser().ParseFile(Path.Combine(staging, request.Slug + ".ghx"), locale);
            RequireSafe(parent); RequireSafe(staging); RequireNew(target);
            Directory.Move(staging, target);
            return new(request.Slug, Path.Combine(target, "SKILL.md"), Path.Combine(target, request.Slug + ".ghx"));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { throw Error("gh.export.write"); }
        finally
        {
            // The final target is never deleted: a completed atomic rename is the publication boundary.
            if (Directory.Exists(staging))
            {
                RequireSafe(staging);
                Directory.Delete(staging, recursive: true);
            }
        }
    }

    private string ScrubArchive(string source, IReadOnlyList<string> secrets)
    {
        var archive = GhxGraphParser.LoadArchive(source, locale);
        _ = new GhxGraphParser().Parse(source, locale);
        // Embedded compiler recipes duplicate source and can become stale when strings are redacted.
        var chunks = archive.Root?.Element("chunks");
        chunks?.Elements("chunk").Where(chunk => (string?)chunk.Attribute("name") == "MikiRecipe").Remove();
        if (chunks?.Attribute("count") is not null) chunks.SetAttributeValue("count", chunks.Elements().Count());
        foreach (var item in archive.Descendants("item").Where(item => !item.HasElements && (string?)item.Attribute("type_name") == "gh_string"))
        {
            var value = item.Value;
            var script = (string?)item.Attribute("name") == "Text" && item.Ancestors("chunk").Any(chunk => (string?)chunk.Attribute("name") == "Script");
            if (script)
            {
                try
                {
                    var decoded = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(value));
                    value = Convert.ToBase64String(Encoding.UTF8.GetBytes(GhSecretScrubber.Scrub(decoded, secrets)));
                }
                catch (Exception error) when (error is FormatException or DecoderFallbackException) { throw Error("gh.export.invalid"); }
            }
            else value = GhSecretScrubber.Scrub(value, secrets);
            item.Value = value;
        }
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using (var writer = XmlWriter.Create(text, new XmlWriterSettings { OmitXmlDeclaration = true, NewLineHandling = NewLineHandling.Entitize })) archive.WriteTo(writer);
        return text.ToString();
    }

    private JsonElement Parameters(IReadOnlyList<ParameterControlItem> controls, GhGraphSnapshot graph, IReadOnlyList<string> secrets)
    {
        var properties = new Dictionary<string, object>(StringComparer.Ordinal);
        var seen = new HashSet<Guid>();
        foreach (var item in controls)
        {
            var matches = graph.Parameters.Where(parameter => Guid.TryParse(item.Name, out var id)
                ? parameter.InstanceGuid == id : parameter.NickName == item.Name).ToArray();
            if (matches.Length != 1 || !seen.Add(matches[0].InstanceGuid) || matches[0].Locked || matches[0].HasSources || matches[0].HasExpression)
                throw Error("gh.export.invalid");
            var parameter = matches[0];
            if (item.Kind == "toggle" ? parameter.Kind != GhParameterKind.BooleanToggle : parameter.Kind != GhParameterKind.Slider ||
                parameter.Min is null || parameter.Max is null || (double)parameter.Min > item.Min || (double)parameter.Max < item.Max)
                throw Error("gh.export.invalid");
            // Stable safe public names remain independent of arbitrary component nicknames.
            var rule = new Dictionary<string, object>
            {
                ["type"] = item.Kind == "toggle" ? "boolean" : "number", ["title"] = GhSecretScrubber.Scrub(item.Label, secrets),
                ["x-gh-target"] = parameter.InstanceGuid.ToString("D")
            };
            if (item.Kind != "toggle") { rule["minimum"] = item.Min; rule["maximum"] = item.Max; }
            properties.Add("p" + parameter.InstanceGuid.ToString("N"), rule);
        }
        return JsonSerializer.SerializeToElement(new { type = "object", properties, additionalProperties = false });
    }

    private static string Markdown(GhSkillExportRequest request, JsonElement schema, IReadOnlyList<string> secrets)
    {
        string Quote(string text) => JsonSerializer.Serialize(GhSecretScrubber.Scrub(text, secrets));
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.Slug))).ToLowerInvariant()[..24];
        var slash = request.Slug.Length <= 28 ? "/gh-" + request.Slug : "/gh-" + hash;
        return "---\nid: gh-" + hash + "\nname: " + Quote(request.Name) + "\nname_zh: " + Quote(request.NameZh ?? "") +
            "\nversion: 1.0.0\nslashCommand: " + Quote(slash) + "\ndescription: " + Quote(request.Description) +
            "\ndescription_zh: " + Quote(request.DescriptionZh ?? "") + "\nexecutionMode: grasshopper\nreadOnly: false\nrhinoVersions: ['8', '9']\n" +
            "tags: [grasshopper, generated]\nghx: " + request.Slug + ".ghx\nparameters: " + schema.GetRawText() +
            "\n---\n\n# " + GhSecretScrubber.Scrub(request.Name, secrets).Replace('\r', ' ').Replace('\n', ' ') +
            "\n\nOpen the companion GHX definition in Grasshopper, inspect it, then use this skill to change its exposed parameters. " +
            "Review the graph and document units before applying or baking. Credential patterns are redacted from this export.\n\n" +
            "先在 Grasshopper 中打开同目录 GHX 定义并检查，再通过本技能修改公开参数。应用或烘焙前请核对图与文档单位。导出内容已清除凭证模式。\n";
    }

    private string Root(string root)
    {
        try
        {
            if (!Path.IsPathFullyQualified(root) || !Directory.Exists(root)) throw Error("gh.export.path");
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)); RequireSafe(full); return full;
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        { throw Error("gh.export.path"); }
    }
    private void RequireNew(string path)
    {
        RequireSafe(path);
        if (File.Exists(path) || Directory.Exists(path)) throw Error("gh.export.exists");
    }
    private void RequireSafe(string path)
    {
        for (FileSystemInfo? item = new DirectoryInfo(path); item is not null; item = ((DirectoryInfo)item).Parent)
        {
            if (item.LinkTarget is not null || item.Exists && (item.Attributes & FileAttributes.ReparsePoint) != 0 || File.Exists(item.FullName))
                throw Error("gh.export.path");
        }
    }
    private static void Write(string path, string value)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var bytes = new UTF8Encoding(false, true).GetBytes(value); stream.Write(bytes); stream.Flush(flushToDisk: true);
    }
    private static bool Text(string? value, int limit) => !string.IsNullOrWhiteSpace(value) && value.Length <= limit;
    private InvalidOperationException Error(string key) => GhI18n.Error(key, locale);
}
