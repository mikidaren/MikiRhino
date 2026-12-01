using MikiRhino.Core.Sessions;

namespace MikiRhino.Core.Tests;

public sealed class SessionSaveTargetTests
{
    private static string FilePath(string file) => Path.Combine(Path.GetTempPath(), "miki-save-target", file);

    [Fact]
    public void SaveAsPrefersEventDestinationAndWaitsForItsBoundDocumentsFinalPath()
    {
        var oldPath = FilePath("A.3dm"); var newPath = FilePath("B.3dm");
        var target = Assert.IsType<SessionSaveTarget>(SessionSaveTarget.Capture(17, newPath, oldPath, false));
        Assert.Equal(newPath, target.DocumentPath);
        Assert.Null(target.Confirm(17, oldPath));
        Assert.Equal(newPath, target.Confirm(17, newPath));
        Assert.Null(target.Confirm(18, newPath)); // A later active document is not the event's document.
        Assert.Null(target.Confirm(0, null));
    }

    [Fact]
    public void ImmediateCloseCanConfirmTheCapturedTargetWithoutAnIdleOrActiveDocument()
    {
        var target = Assert.IsType<SessionSaveTarget>(SessionSaveTarget.Capture(17, FilePath("B.3dm"), FilePath("A.3dm"), false));
        var closingDocumentSerial = 17u; var closingDocumentPath = FilePath("B.3dm");
        Assert.Equal(closingDocumentPath, target.Confirm(closingDocumentSerial, closingDocumentPath));
    }

    [Theory]
    [InlineData("copy.3dm")]
    [InlineData("autosave.3dm")]
    [InlineData("export-all.3dm")]
    [InlineData("failed-save.3dm")]
    public void CopiesAutosavesAndFailedSaveAsCannotRebindTheUnchangedDocument(string destination)
    {
        var current = FilePath("A.3dm");
        var target = Assert.IsType<SessionSaveTarget>(SessionSaveTarget.Capture(17, FilePath(destination), current, false));
        Assert.Null(target.Confirm(17, current));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void MissingEventFilenameFallsBackToAValidatedDocumentPath(string? eventFileName)
    {
        var current = FilePath("A.3dm");
        var target = Assert.IsType<SessionSaveTarget>(SessionSaveTarget.Capture(17, eventFileName, current, false));
        Assert.Equal(current, target.Confirm(17, current));
    }

    [Theory]
    [InlineData("model.obj")]
    [InlineData("model.3dmbak")]
    [InlineData("model.3dm.tmp")]
    public void NonDocumentDestinationsAndSelectedExportsAreIgnored(string file)
    {
        Assert.Null(SessionSaveTarget.Capture(17, FilePath(file), FilePath("A.3dm"), false));
        Assert.Null(SessionSaveTarget.Capture(17, FilePath("B.3dm"), FilePath("A.3dm"), true));
    }

    [Fact]
    public void InvalidExplicitTargetsDoNotFallBackAndUnsavedDocumentsRemainUnbound()
    {
        Assert.Null(SessionSaveTarget.Capture(17, "relative.3dm", FilePath("A.3dm"), false));
        Assert.Null(SessionSaveTarget.Capture(17, FilePath("bad\0.3dm"), FilePath("A.3dm"), false));
        Assert.Null(SessionSaveTarget.Capture(17, null, "", false));
        Assert.Null(SessionSaveTarget.Capture(0, FilePath("A.3dm"), null, false));
    }
}
