using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using MikiRhino.Skills.Model;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Plugin.Host;

/// <summary>Only the four immutable package assets can confer managed-graph ownership.</summary>
internal sealed record GrasshopperParametricSkillSource(string ArchivePath, string RecipePath, string Archive,
    string RecipeText, GhLiveBuildPlan Plan)
{
    private static readonly IReadOnlyDictionary<string, string> Digests = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["adaptive-facade"] = "853cb15b6e0b053a41bcf77865cc7ca089c31d97ad81f02b572474924208948d",
        ["solar-courtyard"] = "d0411490c278b7fc75563b2e9d7a3c094362611cd30c5b10a11f40a58aafa548",
        ["twisted-tower"] = "c968227631fa8c7bb1f1092fd96339a790694e432c0e7337f57dfe9903c8020b",
        ["waffle-canopy"] = "9c2b58cbac3001eb56226b44b64488722a257e89c3f7037a94ebca76f11980c1"
    };

    internal static GrasshopperParametricSkillSource? Read(SkillDefinition skill, string installationRoot, string locale)
    {
        if (skill.Scope != SkillScope.BuiltIn || !Digests.TryGetValue(skill.Id, out var digest)) return null;
        var folder = Path.GetFullPath(Path.Combine(installationRoot, "skills", "parametric", skill.Id));
        var path = Path.Combine(folder, skill.Id + ".ghx");
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!string.Equals(folder, Path.TrimEndingDirectorySeparator(Path.GetFullPath(skill.RootDirectory)), comparison) ||
            !string.Equals(path, new GhSkillParameterBinder().ValidateEntry(skill, locale), comparison))
            throw GhI18n.Error("gh.graphUnmanaged", locale);
        var archive = ReadFile(path, locale);
        if (!Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(archive))).Equals(digest, StringComparison.OrdinalIgnoreCase))
            throw GhI18n.Error("gh.graphUnmanaged", locale);
        var compiler = new GhGraphCompiler();
        _ = compiler.ReadRecipe(archive, locale);
        var recipePath = Path.Combine(folder, "recipe.json");
        var recipeText = ReadFile(recipePath, locale);
        GhGraphRecipe recipe;
        try
        {
            using var json = JsonDocument.Parse(recipeText, new JsonDocumentOptions { MaxDepth = 16 });
            recipe = GhRecipeJson.Read<GhGraphRecipe>(json.RootElement);
        }
        catch (JsonException) { throw GhI18n.Error("gh.graphUnmanaged", locale); }
        var layout = new GhAutoLayoutEngine().Layout(recipe);
        if (compiler.CompileToGhx(recipe, layout) != archive) throw GhI18n.Error("gh.graphUnmanaged", locale);
        return new(path, recipePath, archive, recipeText, compiler.CompileToLivePlan(recipe, layout));
    }

    internal void RequireUnchanged(string locale)
    {
        if (ReadFile(ArchivePath, locale) != Archive || ReadFile(RecipePath, locale) != RecipeText)
            throw GhI18n.Error("gh.documentChanged", locale);
    }

    private static string ReadFile(string path, string locale)
    {
        try
        {
            for (FileSystemInfo? node = new FileInfo(path); node is not null; node = node is FileInfo file ? file.Directory : ((DirectoryInfo)node).Parent)
                if (!node.Exists || node.LinkTarget is not null || (node.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw GhI18n.Error("gh.graphUnmanaged", locale);
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is <= 0 or > 1024 * 1024) throw GhI18n.Error("gh.graphUnmanaged", locale);
            var bytes = new byte[checked((int)stream.Length)];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1) throw GhI18n.Error("gh.graphUnmanaged", locale);
            return new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or DecoderFallbackException or NotSupportedException)
        { throw GhI18n.Error("gh.graphUnmanaged", locale); }
    }
}

internal sealed record GrasshopperParametricObject(Guid Id, Guid TypeId, string RuntimeType, string StateHash, string? ScriptHash);

/// <summary>Ignore selection and only the current values of verified prototype controls.</summary>
internal static class GrasshopperParametricSkillState
{
    internal static void NormalizeLayout<T>(IEnumerable<T> objects, Func<T, bool> isGroup, Action<T> materialize)
    {
        foreach (var obj in objects.OrderBy(isGroup)) materialize(obj);
    }

    internal static string Fingerprint(string xml, bool slider, string? mutableOption = null)
    {
        using var text = new StringReader(xml);
        using var reader = XmlReader.Create(text, new XmlReaderSettings
        { XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 8 * 1024 * 1024 });
        var root = XElement.Load(reader, LoadOptions.PreserveWhitespace);
        if (slider)
        {
            var chunk = root.DescendantsAndSelf("chunk").Single(element => (string?)element.Attribute("name") == "Slider");
            var items = chunk.Element("items")!;
            items.Elements("item").Single(item => (string?)item.Attribute("name") == "Value" &&
                (string?)item.Attribute("type_name") == "gh_double").Remove();
            items.SetAttributeValue("count", items.Elements("item").Count());
        }
        if (mutableOption is not null)
        {
            if (mutableOption is not ("UserText" or "ToggleValue")) throw new InvalidOperationException();
            var items = root.Element("items") ?? throw new InvalidOperationException();
            items.Elements("item").Single(item => (string?)item.Attribute("name") == mutableOption).Remove();
            items.SetAttributeValue("count", items.Elements("item").Count());
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            GrasshopperGraphRevisionInput.PersistentXml(root.ToString(SaveOptions.DisableFormatting)))));
    }

    internal static void RequireSame(IReadOnlyList<GrasshopperParametricObject> expected,
        IReadOnlyList<GrasshopperParametricObject> actual, string locale)
    {
        if (actual.Count != expected.Count || actual.Select(item => item.Id).Distinct().Count() != actual.Count ||
            !expected.OrderBy(item => item.Id).SequenceEqual(actual.OrderBy(item => item.Id)))
            throw GhI18n.Error("gh.graphUnmanaged", locale);
    }
}
