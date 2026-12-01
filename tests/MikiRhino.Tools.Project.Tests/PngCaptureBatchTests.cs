using MikiRhino.Tools.Project.Engines;

namespace MikiRhino.Tools.Project.Tests;

public sealed class PngCaptureBatchTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory().FullName;
    private string PathFor(string name) => Path.Combine(root, name);
    public void Dispose() => Directory.Delete(root, true);

    [Fact]
    public void SuccessfulBatchReplacesReviewedContentAndCreatesNewFile()
    {
        File.WriteAllText(PathFor("a.png"), "old");
        var batch = new PngCaptureBatch(root, [PathFor("a.png"), PathFor("b.png")], true);
        var result = batch.Run(() =>
        {
            batch.Stage(0, stream => stream.Write("first"u8));
            batch.Stage(1, stream => stream.Write("second"u8));
        }, default);
        Assert.Equal([new CapturedPng("a.png", 5), new CapturedPng("b.png", 6)], result);
        Assert.Equal("first", File.ReadAllText(PathFor("a.png")));
        Assert.Equal("second", File.ReadAllText(PathFor("b.png")));
        Assert.Equal(2, Directory.GetFiles(root).Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConcurrentSameLengthEditSurvivesBeforeAndDuringDisplacement(bool duringMove)
    {
        var path = PathFor("a.png");
        File.WriteAllText(path, "old");
        void Move(string source, string destination)
        {
            if (source == path && duringMove) File.WriteAllText(path, "new");
            File.Move(source, destination);
        }
        var batch = new PngCaptureBatch(root, [path], true, Move, File.Delete);
        var error = Assert.Throws<IOException>(() => batch.Run(() =>
        {
            batch.Stage(0, stream => stream.Write("image"u8));
            if (!duringMove) File.WriteAllText(path, "new");
        }, default));
        Assert.Equal("project.targetChanged", error.Message);
        Assert.Equal("new", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(root));
    }

    [Fact]
    public void NewDestinationDuringPublicationPreservesCompetitorAndDisplacedOriginal()
    {
        var path = PathFor("a.png");
        File.WriteAllText(path, "old");
        void Move(string source, string destination)
        {
            if (source.EndsWith(".tmp")) File.WriteAllText(path, "new");
            File.Move(source, destination);
        }
        var batch = new PngCaptureBatch(root, [path], true, Move, File.Delete);
        var error = Assert.Throws<IOException>(() => batch.Run(() =>
            batch.Stage(0, stream => stream.Write("image"u8)), default));
        Assert.Equal("new", File.ReadAllText(path));
        var recovery = Assert.Single(Assert.IsType<string[]>(error.Data["retained"]));
        Assert.Equal("old", File.ReadAllText(PathFor(recovery)));
        Assert.Empty(Assert.IsType<string[]>(error.Data["published"]));
    }

    [Fact]
    public void NewDestinationAtFinalRenameSurvivesEvenWhenOverwriteIsTrue()
    {
        var path = PathFor("a.png");
        void Move(string source, string destination)
        {
            File.WriteAllText(destination, "new");
            File.Move(source, destination);
        }
        var batch = new PngCaptureBatch(root, [path], true, Move, File.Delete);
        var error = Assert.Throws<IOException>(() => batch.Run(() =>
            batch.Stage(0, stream => stream.Write("image"u8)), default));
        Assert.Empty(Assert.IsType<string[]>(error.Data["published"]));
        Assert.Equal("new", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(root));
    }

    [Fact]
    public void CancellationDuringDisplacementRestoresOriginal()
    {
        using var cancellation = new CancellationTokenSource();
        var path = PathFor("a.png");
        File.WriteAllText(path, "old");
        void Move(string source, string destination)
        {
            File.Move(source, destination);
            if (source == path) cancellation.Cancel();
        }
        var batch = new PngCaptureBatch(root, [path], true, Move, File.Delete);
        Assert.Throws<OperationCanceledException>(() => batch.Run(() =>
            batch.Stage(0, stream => stream.Write("image"u8)), cancellation.Token));
        Assert.Equal("old", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(root));
    }

    [Fact]
    public void PartialCancellationAndCleanupFailureReportPublishedAndRemainingFiles()
    {
        using var cancellation = new CancellationTokenSource();
        var paths = new[] { PathFor("a.png"), PathFor("b.png"), PathFor("c.png") };
        void Move(string source, string destination)
        {
            File.Move(source, destination);
            cancellation.Cancel();
        }
        var firstCleanup = true;
        void Delete(string path)
        {
            if (firstCleanup)
            {
                firstCleanup = false;
                throw new IOException("simulated cleanup failure");
            }
            File.Delete(path);
        }
        var batch = new PngCaptureBatch(root, paths, false, Move, Delete);
        var error = Assert.Throws<IOException>(() => batch.Run(() =>
        {
            for (int i = 0; i < paths.Length; ++i) batch.Stage(i, stream => stream.Write("image"u8));
        }, cancellation.Token));
        Assert.IsType<OperationCanceledException>(error.InnerException);
        Assert.Equal(["a.png"], Assert.IsType<string[]>(error.Data["published"]));
        var retained = Assert.Single(Assert.IsType<string[]>(error.Data["retained"]));
        Assert.True(File.Exists(PathFor(retained)));
        Assert.Equal(2, Directory.GetFiles(root).Length);
    }
}
