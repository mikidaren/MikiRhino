using System.Text;
using MikiRhino.Tools.Drawing.Engines;

namespace MikiRhino.Tools.Drawing.Tests;

public sealed class PdfOutputGuardTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("miki-pdf-").FullName;
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\nunit-test-stream\n%%EOF\n");
    private string Output => Path.Combine(_directory, "drawing.pdf");
    private static void Write(Stream output) => output.Write(Pdf);

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("drawing.pdf")]
    [InlineData("https://example.test/drawing.pdf")]
    [InlineData(@"\\?\C:\drawing.pdf")]
    [InlineData("//server/share/drawing.pdf")]
    public void RejectsNonlocalOrUnqualifiedPaths(string path) =>
        Assert.Throws<InvalidOperationException>(() => PdfOutputGuard.Prepare(path));

    [Theory]
    [InlineData("drawing.txt")]
    [InlineData("drawing.pdf.exe")]
    [InlineData("drawing.pdf ")]
    [InlineData("NUL.pdf")]
    [InlineData("drawing:stream.pdf")]
    public void RejectsUnsafeOrNonPdfLeafNames(string name) =>
        Assert.Throws<InvalidOperationException>(() => PdfOutputGuard.Prepare(Path.Combine(_directory, name)));

    [Fact]
    public void RequiresExistingDirectoryAndRejectsTraversalAndDirectoryTargets()
    {
        Assert.Throws<InvalidOperationException>(() => PdfOutputGuard.Prepare(Path.Combine(_directory, "missing", "out.pdf")));
        Assert.Throws<InvalidOperationException>(() => PdfOutputGuard.Prepare(Path.Combine(_directory, "..", "out.pdf")));
        Directory.CreateDirectory(Output);
        Assert.Throws<InvalidOperationException>(() => PdfOutputGuard.Prepare(Output));
    }

    [Fact]
    public void CleanDestinationPublishesVerifiedBytesAndNoTemporaryFiles()
    {
        var artifact = PdfOutputGuard.Prepare(Output).Publish(Write);
        Assert.Equal(Output, artifact.Path);
        Assert.Equal(Pdf.Length, artifact.Length);
        Assert.Equal(Pdf, File.ReadAllBytes(Output));
        Assert.Equal(64, artifact.Sha256.Length);
        Assert.False(artifact.CadUndoable);
        Assert.Null(artifact.RecoveryPath);
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public void ExistingPdfNeedsExplicitOverwriteAndSuccessfulOverwriteCleansRecovery()
    {
        File.WriteAllText(Output, "original");
        var denied = Assert.Throws<InvalidOperationException>(() => PdfOutputGuard.Prepare(Output));
        Assert.Equal("drawing.overwriteDenied", denied.Data["i18nKey"]);
        var artifact = PdfOutputGuard.Prepare(Output, overwrite: true).Publish(Write);
        Assert.Equal(Pdf, File.ReadAllBytes(Output));
        Assert.Null(artifact.RecoveryPath);
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public void ChangedExistingFileAfterPrepareIsPreserved()
    {
        File.WriteAllText(Output, "approved");
        var target = PdfOutputGuard.Prepare(Output, overwrite: true);
        File.WriteAllText(Output, "changed by another process");
        var error = Assert.Throws<InvalidOperationException>(() => target.Publish(Write));
        Assert.Equal("drawing.targetChanged", error.Data["i18nKey"]);
        Assert.Equal("changed by another process", File.ReadAllText(Output));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public void DestinationAppearingDuringGenerationIsNeverOverwritten()
    {
        var target = PdfOutputGuard.Prepare(Output, overwrite: true);
        Assert.Throws<InvalidOperationException>(() => target.Publish(stream =>
        {
            Write(stream);
            File.WriteAllText(Output, "concurrent destination");
        }));
        Assert.Equal("concurrent destination", File.ReadAllText(Output));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public void FailedWriterPreservesOriginalAndCleansTemporaryOutput()
    {
        File.WriteAllText(Output, "original");
        var error = Assert.Throws<InvalidOperationException>(() => PdfOutputGuard.Prepare(Output, true).Publish(stream =>
        {
            stream.WriteByte(1);
            throw new IOException("simulated native writer failure");
        }));
        Assert.Equal("drawing.pdfFailed", error.Data["i18nKey"]);
        Assert.Equal(false, error.Data["filePublished"]);
        Assert.Equal("original", File.ReadAllText(Output));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a PDF")]
    [InlineData("%PDF-")]
    public void EmptyOrInvalidWriterResultCannotBecomeAnArtifact(string bytes)
    {
        var error = Assert.Throws<InvalidOperationException>(() => PdfOutputGuard.Prepare(Output).Publish(stream => stream.Write(Encoding.UTF8.GetBytes(bytes))));
        Assert.Equal("drawing.pdfEmpty", error.Data["i18nKey"]);
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public void CancellationBeforePublicationLeavesOriginalUntouched()
    {
        File.WriteAllText(Output, "original");
        using var cancellation = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => PdfOutputGuard.Prepare(Output, true).Publish(stream =>
        {
            Write(stream);
            cancellation.Cancel();
        }, cancellation.Token));
        Assert.Equal("original", File.ReadAllText(Output));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public void APreparedTargetCannotBeReusedToBypassOverwriteApproval()
    {
        var target = PdfOutputGuard.Prepare(Output);
        target.Publish(Write);
        Assert.Throws<InvalidOperationException>(() => target.Publish(Write));
    }

    [Fact]
    public void LinkedTargetsAndParentsAreRejectedOnEachPlatform()
    {
        var real = Directory.CreateDirectory(Path.Combine(_directory, "real")).FullName;
        var original = Path.Combine(real, "original.pdf");
        File.WriteAllText(original, "original");
        if (!OperatingSystem.IsWindows())
        {
            File.CreateSymbolicLink(Output, original);
            Assert.Throws<InvalidOperationException>(() => PdfOutputGuard.Prepare(Output, true));
            File.Delete(Output);
        }
        var linked = Path.Combine(_directory, "linked");
        if (OperatingSystem.IsWindows())
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
            {
                ArgumentList = { "/c", "mklink", "/J", linked, real }, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true
            })!;
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
        }
        else Directory.CreateSymbolicLink(linked, real);
        try
        {
            Assert.Throws<InvalidOperationException>(() => PdfOutputGuard.Prepare(Path.Combine(linked, "other.pdf")));
            Assert.Throws<InvalidOperationException>(() => PdfOutputGuard.Prepare(Path.Combine(linked, "original.pdf"), true));
        }
        finally { Directory.Delete(linked); }
    }

    [Fact]
    public void RaceAtPublicationPreservesCompetingFileAndReportsOriginalRecovery()
    {
        File.WriteAllText(Output, "approved original");
        var files = new InjectedOperations((source, destination) =>
        {
            if (source.EndsWith(".tmp", StringComparison.Ordinal)) File.WriteAllText(destination, "racing destination");
        });
        var error = Assert.Throws<InvalidOperationException>(() => PdfOutputGuard.Prepare(Output, true, files).Publish(Write));
        Assert.Equal(false, error.Data["filePublished"]);
        Assert.Equal("racing destination", File.ReadAllText(Output));
        var recovery = Assert.IsType<string>(error.Data["recoveryPath"]);
        Assert.Equal("approved original", File.ReadAllText(recovery));
        Assert.Equal(2, Directory.GetFiles(_directory).Length);
    }

    [Fact]
    public void PublicationFailureRestoresOriginalWhenDestinationIsStillFree()
    {
        File.WriteAllText(Output, "original");
        var files = new InjectedOperations((source, _) =>
        {
            if (source.EndsWith(".tmp", StringComparison.Ordinal)) throw new IOException("injected rename failure");
        });
        var error = Assert.Throws<InvalidOperationException>(() => PdfOutputGuard.Prepare(Output, true, files).Publish(Write));
        Assert.Equal("original", File.ReadAllText(Output));
        Assert.Null(error.Data["recoveryPath"]);
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public void ChangedFileDuringRecoveryRenameIsRestoredWithoutPublishing()
    {
        File.WriteAllText(Output, "original");
        var files = new InjectedOperations((source, _) =>
        {
            if (source == Output) File.WriteAllText(Output, "changed just before rename");
        });
        var error = Assert.Throws<InvalidOperationException>(() => PdfOutputGuard.Prepare(Output, true, files).Publish(Write));
        Assert.Equal("drawing.targetChanged", error.Data["i18nKey"]);
        Assert.Equal("changed just before rename", File.ReadAllText(Output));
        Assert.Null(error.Data["recoveryPath"]);
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public void FailureToDeleteRecoveryReturnsItsPathAlongsideVerifiedArtifact()
    {
        File.WriteAllText(Output, "original");
        var artifact = PdfOutputGuard.Prepare(Output, true, new InjectedOperations((_, _) => { }, failRecoveryDelete: true)).Publish(Write);
        Assert.Equal(Pdf, File.ReadAllBytes(Output));
        Assert.NotNull(artifact.RecoveryPath);
        Assert.Equal("original", File.ReadAllText(artifact.RecoveryPath));
    }

    private sealed class InjectedOperations(Action<string, string> beforeMove, bool failRecoveryDelete = false) : PdfFileOperations
    {
        public override void Move(string source, string destination) { beforeMove(source, destination); base.Move(source, destination); }
        public override void Delete(string path)
        {
            if (failRecoveryDelete && path.EndsWith(".recovery.pdf", StringComparison.Ordinal)) throw new IOException("injected cleanup failure");
            base.Delete(path);
        }
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
