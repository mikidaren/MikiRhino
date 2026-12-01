using MikiRhino.Tools.Project.Engines;
using MikiRhino.Tools.Project.Models;

namespace MikiRhino.Tools.Project.Tests;

public sealed class ProjectManifestStoreTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory().FullName;
    public void Dispose() => Directory.Delete(root, true);

    private static LinkedFileEntry Link(string path) => new("a", path, LinkKind.Model3dm, "", DateTimeOffset.UnixEpoch);

    [Theory]
    [InlineData("../escape.3dm")]
    [InlineData(@"nested\..\escape.3dm")]
    [InlineData("/outside.3dm")]
    [InlineData(@"C:\outside.3dm")]
    [InlineData(@"\\server\share.3dm")]
    [InlineData("name.3dm:stream")]
    [InlineData("COM1.3dm")]
    public void RejectsUnsafePaths(string path) => Assert.Throws<InvalidDataException>(() => ProjectPath.Resolve(root, path));

    [Fact]
    public void RejectsDirectoryAndDanglingLeafSymlinks()
    {
        if (OperatingSystem.IsWindows()) return; // Creating links can require a privileged Windows account.
        Directory.CreateSymbolicLink(Path.Combine(root, "other"), Path.GetTempPath());
        File.CreateSymbolicLink(Path.Combine(root, "model.3dm"), Path.Combine(root, "absent"));
        Assert.Throws<InvalidDataException>(() => ProjectPath.Resolve(root, "other/file.3dm"));
        Assert.Throws<InvalidDataException>(() => ProjectPath.Resolve(root, "model.3dm"));
    }

    [Theory]
    [InlineData("//server/share")]
    [InlineData("relative-root")]
    public void RejectsRemoteOrUnboundProjectRoots(string unsafeRoot) =>
        Assert.Throws<InvalidDataException>(() => ProjectPath.Resolve(unsafeRoot, "model.3dm"));

    [Fact]
    public void ConflictingWriterCannotClobberAnInProgressUpdate()
    {
        var store = new ProjectManifestStore(root);
        store.Update(manifest =>
        {
            Assert.Throws<IOException>(() => new ProjectManifestStore(root).Update(m => m with { Notes = "stale" }));
            return manifest with { Notes = "committed" };
        });
        Assert.Equal("committed", store.Load().Notes);
    }

    [Fact]
    public void RejectsLinksAddedViaAnExternallyEditedManifest()
    {
        var store = new ProjectManifestStore(root);
        store.Update(m => m with { Links = [Link("a.3dm")] });
        var path = Path.Combine(root, ".miki-rhino", "project.json");
        File.WriteAllText(path, File.ReadAllText(path).Replace("a.3dm", "../outside.3dm", StringComparison.Ordinal));
        Assert.Throws<InvalidDataException>(() => store.Load());
    }

    [Fact]
    public void AtomicRoundTripAndRejectedUpdatePreservePreviousManifest()
    {
        var store = new ProjectManifestStore(root);
        store.Update(m => m with { Links = [Link("a.3dm")], Notes = "first" });
        store.Update(m => m with { Notes = "revised" });
        Assert.Throws<InvalidDataException>(() => store.Update(m => m with { Links = [..m.Links, Link("b.3dm")] }));
        var read = new ProjectManifestStore(root).Load();
        Assert.Equal("revised", read.Notes);
        Assert.Equal(Link("a.3dm"), Assert.Single(read.Links));
        Assert.Empty(Directory.GetFiles(Path.Combine(root, ".miki-rhino"), "*.tmp"));
    }
}
