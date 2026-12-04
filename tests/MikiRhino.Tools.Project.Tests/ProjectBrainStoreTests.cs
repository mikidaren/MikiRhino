using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Project.Engines;
using MikiRhino.Tools.Project.Models;

namespace MikiRhino.Tools.Project.Tests;

public sealed class ProjectBrainStoreTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory().FullName;
    public void Dispose() => Directory.Delete(root, true);

    private string Model(string relative)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "fixture: membership only, not a real Rhino document");
        return path;
    }

    private static ProjectBrainDraft Requirement(string value = "100", bool document = false, Guid[]? supersedes = null) =>
        new("height", ProjectKnowledgeKind.UserRequirement, "Height limit", value, "m", "Approved brief", document, supersedes ?? []);

    [Fact]
    public void ExplicitMembershipRestoresAcrossFilesAndPreservesLegacyManifest()
    {
        var a = Model("a.3dm");
        var b = Model("nested/b.3dm");
        var unrelated = Model("unrelated.3dm");
        new ProjectManifestStore(root).Update(m => m with { Notes = "legacy note" });
        Assert.Null(ProjectBrainStore.Query(a));
        var initialized = ProjectBrainStore.Initialize(a, ["nested/b.3dm"]);
        var recorded = ProjectBrainStore.Record(a, initialized.ProjectId, initialized.Revision, Requirement());
        var recovered = Assert.IsType<ProjectBrainContext>(ProjectBrainStore.Query(b, "facade"));
        Assert.Equal(initialized.ProjectId, recovered.ProjectId);
        Assert.Equal(recorded.Revision, recovered.Revision);
        Assert.Equal("100", Assert.Single(recovered.Entries).Value);
        Assert.Null(ProjectBrainStore.Query(unrelated));
        Assert.Equal("legacy note", new ProjectManifestStore(root).Load().Notes);
    }

    [Fact]
    public void ConflictAndExplicitSupersessionRetainBothHistoricalSources()
    {
        var a = Model("a.3dm");
        var init = ProjectBrainStore.Initialize(a, []);
        var first = ProjectBrainStore.Record(a, init.ProjectId, init.Revision, Requirement());
        var second = ProjectBrainStore.Record(a, init.ProjectId, first.Revision, Requirement("90"));
        var conflict = ProjectBrainStore.Query(a)!;
        Assert.Equal("height", Assert.Single(conflict.ConflictKeys));
        Assert.Equal(2, conflict.Entries.Length);
        var resolved = ProjectBrainStore.Record(a, init.ProjectId, second.Revision,
            Requirement("95", supersedes: [first.EntryId!.Value, second.EntryId!.Value]));
        var active = ProjectBrainStore.Query(a)!;
        Assert.Empty(active.ConflictKeys);
        Assert.Equal("95", Assert.Single(active.Entries).Value);
        var history = new ProjectManifestStore(root).Load().Brain!;
        Assert.Equal(3, history.Entries.Length);
        Assert.Equal(resolved.Revision, history.Revision);
    }

    [Fact]
    public void StaleRevisionAndAssumptionCannotReplaceConfirmedRule()
    {
        var a = Model("a.3dm");
        var init = ProjectBrainStore.Initialize(a, []);
        var first = ProjectBrainStore.Record(a, init.ProjectId, init.Revision, Requirement());
        Assert.Equal("project.brainStale", Assert.Throws<InvalidDataException>(() =>
            ProjectBrainStore.Record(a, init.ProjectId, init.Revision, Requirement("90"))).Message);
        Assert.Throws<InvalidDataException>(() => ProjectBrainStore.Record(a, init.ProjectId, first.Revision,
            Requirement("90", supersedes: [first.EntryId!.Value]) with { Kind = ProjectKnowledgeKind.AiAssumption }));
        Assert.Equal("100", Assert.Single(ProjectBrainStore.Query(a)!.Entries).Value);
    }

    [Fact]
    public void DocumentScopeAndNewExplicitMembership()
    {
        var a = Model("a.3dm"); var b = Model("b.3dm");
        var init = ProjectBrainStore.Initialize(a, []);
        Assert.Null(ProjectBrainStore.Query(b));
        var added = ProjectBrainStore.AddDocuments(a, init.ProjectId, init.Revision, ["b.3dm"]);
        ProjectBrainStore.Record(a, init.ProjectId, added.Revision, Requirement(document: true));
        Assert.Empty(ProjectBrainStore.Query(b)!.Entries);
        Assert.Single(ProjectBrainStore.Query(a)!.Entries);
    }

    [Fact]
    public void HardRequirementsCannotDisappearUnderBudget()
    {
        var a = Model("a.3dm");
        var init = ProjectBrainStore.Initialize(a, []);
        var first = ProjectBrainStore.Record(a, init.ProjectId, init.Revision, Requirement());
        ProjectBrainStore.Record(a, init.ProjectId, first.Revision, Requirement() with { Key = "far", Label = "FAR", Value = "5", Unit = "" });
        Assert.Equal("project.brainBudget", Assert.Throws<InvalidDataException>(() => ProjectBrainStore.Query(a, maxEntries: 1)).Message);
        Assert.Equal(2, ProjectBrainStore.Query(a, "unrelated term")!.Entries.Length);
    }

    [Fact]
    public void RejectsTraversalCredentialsAndUnverifiedObservations()
    {
        var a = Model("a.3dm");
        Assert.Throws<InvalidDataException>(() => ProjectBrainStore.Initialize(a, ["../escape.3dm"]));
        var init = ProjectBrainStore.Initialize(a, []);
        Assert.Throws<InvalidDataException>(() => ProjectBrainStore.Record(a, init.ProjectId, init.Revision,
            Requirement() with { Value = "api_key: secret-value" }));
        Assert.Throws<InvalidDataException>(() => ProjectBrainStore.Record(a, init.ProjectId, init.Revision,
            Requirement() with { Kind = ProjectKnowledgeKind.ComputedObservation }));
        Assert.Empty(ProjectBrainStore.Query(a)!.Entries);
    }

    [Fact]
    public void MetadataWritesRequestExplicitConsentAndRejectUnknownFields()
    {
        var tools = ProjectAndRenderToolDefinitions.ForLocale();
        foreach (var name in new[] { "project_brain_initialize", "project_brain_add_documents", "project_brain_record" })
        {
            var tool = Assert.Single(tools.Where(t => t.Name == name));
            Assert.True(tool.ReadOnly);
            Assert.True(tool.Destructive);
        }
        var query = Assert.Single(tools.Where(t => t.Name == "project_brain_query"));
        Assert.True(query.ReadOnly);
        Assert.False(query.Destructive);
        Assert.True(ToolArgumentValidator.IsValid(JsonSerializer.SerializeToElement(new { query = "height" }), query.Parameters));
        Assert.False(ToolArgumentValidator.IsValid(JsonSerializer.SerializeToElement(new { root = "../unrelated" }), query.Parameters));
    }
}
