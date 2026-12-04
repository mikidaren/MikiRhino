using System.Text.Json;
using MikiRhino.Tools.Project.Models;

namespace MikiRhino.Tools.Project.Engines;

public sealed class ProjectManifestStore(string root)
{
    private const string ManifestPath = ".miki-rhino/project.json";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    public ProjectManifest Load()
    {
        var path = ProjectPath.Resolve(root, ManifestPath);
        if (!File.Exists(path)) return new(new DirectoryInfo(root).Name, [], "");
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length > 4_194_304) throw Invalid();
        return Validate(JsonSerializer.Deserialize<ProjectManifest>(stream, Json) ?? throw Invalid());
    }

    public ProjectManifest Update(Func<ProjectManifest, ProjectManifest> update)
    {
        string Destination() => ProjectPath.Resolve(root, ManifestPath);
        Directory.CreateDirectory(Path.GetDirectoryName(Destination())!);
        // Keep the lock file in place; deleting it could split concurrent writers across two inodes.
        using var writerLock = File.Open(ProjectPath.Resolve(root, ".miki-rhino/project.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        var next = Validate(update(Load()));
        var temp = ProjectPath.Resolve(root, $".miki-rhino/{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, next, Json);
                if (stream.Length > 4_194_304) throw Invalid();
                stream.Flush(true);
            }
            File.Move(temp, Destination(), true);
            return next;
        }
        finally { File.Delete(temp); }
    }

    private ProjectManifest Validate(ProjectManifest manifest)
    {
        if (string.IsNullOrWhiteSpace(manifest.ProjectName) || manifest.ProjectName.Length > 256 ||
            manifest.Notes is null or { Length: > 8192 } || manifest.Links is null or { Length: > 512 }) throw Invalid();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var link in manifest.Links)
        {
            if (link == null || string.IsNullOrWhiteSpace(link.Id) || link.Id.Length > 100 ||
                !ids.Add(link.Id) || link.RoleNote is null or { Length: > 1024 }) throw Invalid();
            var ext = Path.GetExtension(ProjectPath.Resolve(root, link.RelativePath)).ToLowerInvariant();
            if (!(link.Kind == LinkKind.Model3dm && ext == ".3dm" ||
                link.Kind == LinkKind.ReferenceImage && ext is ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".tif" or ".tiff")) throw Invalid();
        }
        if (manifest.Brain is not null) ProjectBrainStore.Validate(root, manifest.Brain);
        return manifest;
    }

    private static InvalidDataException Invalid() => new("project.invalidManifest");
}
