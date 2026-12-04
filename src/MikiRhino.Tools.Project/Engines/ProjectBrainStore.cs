using System.Text.Json;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Sessions;
using MikiRhino.Tools.Project.Models;

namespace MikiRhino.Tools.Project.Engines;

/// <summary>Explicit local project membership and bounded, revisioned knowledge within the existing atomic manifest.</summary>
public static class ProjectBrainStore
{
    public const int MaximumDocuments = 64;
    public const int MaximumEntries = 256;
    private const int MaximumRevision = 1_000_000;
    private static StringComparer Paths => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private sealed record Binding(string Root, string Document, ProjectBrainState State)
    {
        public bool IsMember => State.Documents.Contains(Document, Paths);
    }

    public static ProjectBrainWriteResult Initialize(string documentPath, string[] documents)
    {
        var full = FullDocument(documentPath);
        var root = Path.GetDirectoryName(full)!;
        if (FindBoundary(full) is not null) throw Error("project.brainAlreadyBound");
        var members = Members(root, documents.Prepend(Path.GetFileName(full)), null);
        var state = new ProjectBrainState(1, Guid.NewGuid(), 1, members, []);
        var result = new ProjectManifestStore(root).Update(manifest =>
        {
            if (manifest.Brain is not null) throw Error("project.brainAlreadyBound");
            return manifest with { Brain = state };
        });
        return Identity(result.Brain!);
    }

    public static ProjectBrainWriteResult AddDocuments(string documentPath, Guid projectId, int expectedRevision, string[] documents)
    {
        var binding = RequireBinding(documentPath);
        var result = new ProjectManifestStore(binding.Root).Update(manifest =>
        {
            var current = RequireCurrent(manifest, binding, projectId, expectedRevision);
            var members = Members(binding.Root, current.Documents.Concat(documents), current.ProjectId);
            if (members.Length == current.Documents.Length) return manifest;
            return manifest with { Brain = current with { Documents = members, Revision = current.Revision + 1 } };
        });
        return Identity(result.Brain!);
    }

    // The host exposes this under the active approval mode. Computed observations
    // must eventually enter through an independently verified native readback, not model assertions.
    public static ProjectBrainWriteResult Record(string documentPath, Guid projectId, int expectedRevision, ProjectBrainDraft draft)
    {
        var binding = RequireBinding(documentPath);
        if (draft.Kind == ProjectKnowledgeKind.ComputedObservation) throw Error("project.brainUnverified");
        var id = Guid.NewGuid();
        var result = new ProjectManifestStore(binding.Root).Update(manifest =>
        {
            var current = RequireCurrent(manifest, binding, projectId, expectedRevision);
            var row = new ProjectBrainEntry(id, draft.Key, draft.Kind, draft.Label, draft.Value, draft.Unit, draft.Source,
                draft.DocumentScoped ? binding.Document : null, DateTimeOffset.UtcNow, current.Revision + 1, draft.Supersedes) { Constraint = draft.Constraint };
            return manifest with { Brain = current with { Revision = row.Revision, Entries = [..current.Entries, row] } };
        });
        return Identity(result.Brain!, id);
    }

    public static ProjectBrainContext? Query(string? documentPath, string query = "", int maxEntries = 24, int maxBytes = 8192)
    {
        if (query is null || query.Length > 256 || maxEntries is < 1 or > 64 || maxBytes is < 256 or > 32768)
            throw Error("project.brainInvalid");
        if (string.IsNullOrWhiteSpace(documentPath)) return null;
        var binding = FindBoundary(FullDocument(documentPath));
        if (binding is null || !binding.IsMember) return null;
        var state = binding.State;
        var active = ActiveEntries(binding);
        var hard = active.Where(e => Hard(e.Kind)).OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Revision).ToArray();
        var conflicts = Conflicts(hard);
        var rows = hard.ToList();
        ProjectBrainContext Context(bool truncated) => new(state.ProjectId, state.Revision, rows.ToArray(), conflicts, truncated);
        bool Fits(ProjectBrainContext context) => JsonSerializer.SerializeToUtf8Bytes(context, LinkedContextBudgeter.Json).Length <= maxBytes;
        // Mandatory requirements/decisions must never silently disappear to meet a context budget.
        if (rows.Count > maxEntries || !Fits(Context(false))) throw Error("project.brainBudget");
        var terms = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var candidates = active.Where(e => !Hard(e.Kind))
            .Select(e => (Entry: e, Score: terms.Count(term =>
                e.Key.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                e.Label.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                e.Value.Contains(term, StringComparison.OrdinalIgnoreCase))))
            .Where(e => terms.Length == 0 || e.Score > 0)
            .OrderByDescending(e => e.Score).ThenByDescending(e => e.Entry.Revision);
        foreach (var candidate in candidates)
        {
            if (rows.Count == maxEntries) return Context(true);
            rows.Add(candidate.Entry);
            if (!Fits(Context(false)))
            {
                rows.RemoveAt(rows.Count - 1);
                return Context(true);
            }
        }
        return Context(false);
    }

    internal static void Validate(string root, ProjectBrainState state)
    {
        if (state.SchemaVersion != 1 || state.ProjectId == Guid.Empty || state.Revision is < 1 or > MaximumRevision ||
            state.Documents is null or { Length: < 1 or > MaximumDocuments } ||
            state.Entries is null or { Length: > MaximumEntries }) throw Error("project.brainInvalid");
        var members = new HashSet<string>(Paths);
        foreach (var document in state.Documents)
        {
            if (document is null || !string.Equals(document, RelativeMember(root, document), StringComparison.Ordinal) ||
                !members.Add(document)) throw Error("project.brainInvalid");
        }
        var active = new Dictionary<Guid, ProjectBrainEntry>();
        var ids = new HashSet<Guid>();
        var priorRevision = 1;
        foreach (var row in state.Entries)
        {
            if (row is null || row.Id == Guid.Empty || !ids.Add(row.Id) || row.Revision <= priorRevision ||
                row.Revision > state.Revision || row.RecordedUtc == default || !Enum.IsDefined(row.Kind) ||
                row.Kind == ProjectKnowledgeKind.ComputedObservation || !DesignConstraint.ValidId(row.Key) ||
                !SafeText(row.Key, 64) || !SafeText(row.Label, 100) || !SafeText(row.Value, 180) ||
                !(row.Unit == "" || SafeText(row.Unit, 24)) || !SafeText(row.Source, 100) ||
                row.Document is not null && !members.Contains(row.Document) ||
                row.Constraint is not null && !ProjectBrainVerifier.ValidConstraint(row.Constraint) ||
                row.Supersedes is null or { Length: > 64 } || row.Supersedes.Distinct().Count() != row.Supersedes.Length)
                throw Error("project.brainInvalid");
            foreach (var id in row.Supersedes)
            {
                if (!active.Remove(id, out var previous) || !string.Equals(previous.Key, row.Key, StringComparison.OrdinalIgnoreCase) ||
                    !Paths.Equals(previous.Document, row.Document) || Hard(previous.Kind) && !Hard(row.Kind))
                    throw Error("project.brainInvalid");
            }
            active.Add(row.Id, row);
            priorRevision = row.Revision;
        }
    }

    public static ProjectBrainVerification Verify(string documentPath, IReadOnlyDictionary<string, double> metrics,
        string locale = "en", bool nativeHeight = false)
    {
        var binding = RequireBinding(documentPath);
        var hard = ActiveEntries(binding).Where(e => Hard(e.Kind)).OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Revision).ToArray();
        return ProjectBrainVerifier.Evaluate(binding.State.ProjectId, binding.State.Revision, hard,
            Conflicts(hard), metrics, locale, nativeHeight);
    }

    private static ProjectBrainEntry[] ActiveEntries(Binding binding)
    {
        var superseded = binding.State.Entries.SelectMany(e => e.Supersedes).ToHashSet();
        return binding.State.Entries.Where(e => !superseded.Contains(e.Id) &&
            (e.Document is null || Paths.Equals(e.Document, binding.Document))).ToArray();
    }

    private static string[] Conflicts(IEnumerable<ProjectBrainEntry> hard) =>
        hard.GroupBy(e => e.Key, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Select(e => (e.Value, e.Unit, e.Constraint)).Distinct().Count() > 1)
            .Select(g => g.Key).ToArray();

    private static bool Hard(ProjectKnowledgeKind kind) => kind is ProjectKnowledgeKind.UserRequirement or ProjectKnowledgeKind.ConfirmedDecision;
    private static bool SafeText(string? value, int max) => value is not null && value.Length <= max &&
        DesignConstraint.ValidText(value) &&
        SessionHistoryStore.Sanitize([new SessionSummaryEntry("user", value)], []).SingleOrDefault()?.Text == value;

    private static ProjectBrainState RequireCurrent(ProjectManifest manifest, Binding binding, Guid projectId, int expectedRevision)
    {
        if (manifest.Brain is not { } current || current.ProjectId != projectId || current.ProjectId != binding.State.ProjectId ||
            current.Revision != expectedRevision || !current.Documents.Contains(binding.Document, Paths))
            throw Error("project.brainStale");
        return current;
    }

    private static ProjectBrainWriteResult Identity(ProjectBrainState state, Guid? entryId = null) =>
        new(state.ProjectId, state.Revision, entryId);

    private static Binding RequireBinding(string documentPath)
    {
        var binding = FindBoundary(FullDocument(documentPath));
        return binding is { IsMember: true } ? binding : throw Error("project.brainNotBound");
    }

    private static string FullDocument(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
            !string.Equals(Path.GetExtension(path), ".3dm", StringComparison.OrdinalIgnoreCase)) throw Error("project.invalidPath");
        var full = Path.GetFullPath(path);
        return ProjectPath.Resolve(Path.GetDirectoryName(full)!, Path.GetFileName(full));
    }

    private static string RelativeMember(string root, string relative)
    {
        var full = ProjectPath.Resolve(root, relative);
        if (!string.Equals(Path.GetExtension(full), ".3dm", StringComparison.OrdinalIgnoreCase)) throw Error("project.invalidPath");
        return Path.GetRelativePath(root, full).Replace('\\', '/');
    }

    private static Binding? FindBoundary(string full)
    {
        // A nearer initialized project is an explicit boundary, even when this document
        // is not a member. Never fall through to unrelated ancestor knowledge.
        for (var directory = new DirectoryInfo(Path.GetDirectoryName(full)!); directory is not null; directory = directory.Parent)
        {
            if (!File.Exists(ProjectPath.Resolve(directory.FullName, ".miki-rhino/project.json"))) continue;
            if (new ProjectManifestStore(directory.FullName).Load().Brain is { } brain)
                return new(directory.FullName, Path.GetRelativePath(directory.FullName, full).Replace('\\', '/'), brain);
        }
        return null;
    }

    private static string[] Members(string root, IEnumerable<string> documents, Guid? expectedProject)
    {
        var result = new HashSet<string>(Paths);
        foreach (var document in documents)
        {
            if (document is null) throw Error("project.invalidPath");
            var relative = RelativeMember(root, document);
            var full = ProjectPath.Resolve(root, relative);
            if (!File.Exists(full)) throw Error("project.readFailed");
            var boundary = FindBoundary(full);
            if (boundary is not null && boundary.State.ProjectId != expectedProject) throw Error("project.brainAlreadyBound");
            result.Add(relative);
            if (result.Count > MaximumDocuments) throw Error("project.brainInvalid");
        }
        return result.OrderBy(x => x, Paths).ToArray();
    }

    private static InvalidDataException Error(string key) => new(key);
}
