using System.Text;
using MikiRhino.Plugin.Host;
using MikiRhino.Host.Abstractions;

namespace MikiRhino.Tools.Grasshopper.Tests;

public sealed class GrasshopperGraphHostTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("miki-ghx").FullName;
    public void Dispose() => Directory.Delete(_root, true);

    [Theory]
    [InlineData("../../outside.ghx")]
    [InlineData("/outside.ghx")]
    [InlineData("inputs\\..\\outside.ghx")]
    [InlineData("model.3dm")]
    [InlineData("NUL.ghx")]
    [InlineData("missing/plan.ghx")]
    public void RefusesPathsOutsideLocalExistingWorkspace(string path)
    {
        var error = Assert.Throws<InvalidOperationException>(() => new GrasshopperGraphFile(_root, path, "en").RequireNew());
        Assert.Equal("gh.recipePath", error.Data["i18nKey"]);
    }

    [Theory]
    [InlineData("plan.gh")]
    [InlineData("plan.ghx")]
    [InlineData("inputs/plan.ghx")]
    public void InspectionResolvesRelativeArchivesAgainstSavedRhinoWorkspace(string path)
    {
        var expected = Path.Combine(_root, path.Replace('/', Path.DirectorySeparatorChar));
        Assert.Equal(expected, GrasshopperGraphFile.ResolveInspectionPath(_root, path, "en"));
        Assert.Equal(expected, GrasshopperGraphFile.ResolveInspectionPath(null, expected, "en"));
        Assert.Throws<InvalidOperationException>(() => GrasshopperGraphFile.ResolveInspectionPath(null, path, "en"));
    }

    [Theory]
    [InlineData("../outside.gh")]
    [InlineData("inputs/../outside.ghx")]
    [InlineData("model.3dm")]
    [InlineData("NUL.gh")]
    public void InspectionRejectsUnsafeRelativeArchives(string path)
    {
        Assert.Equal("gh.fileUnavailable",
            Assert.Throws<InvalidOperationException>(() => GrasshopperGraphFile.ResolveInspectionPath(_root, path, "en")).Data["i18nKey"]);
    }

    [Fact]
    public void RefusesLinkAndDanglingLink()
    {
        var link = Path.Combine(_root, "link");
        if (OperatingSystem.IsWindows())
        {
            // A directory junction does not require Windows Developer Mode or administrator rights.
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
            {
                ArgumentList = { "/d", "/c", "mklink", "/J", link, Path.GetTempPath() }, UseShellExecute = false
            });
            Assert.NotNull(process);
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
        }
        else Directory.CreateSymbolicLink(link, Path.GetTempPath());
        try
        {
            Assert.Throws<InvalidOperationException>(() => new GrasshopperGraphFile(_root, "link/other.ghx", "en").RequireNew());
            Assert.Throws<InvalidOperationException>(() => GrasshopperGraphFile.ResolveInspectionPath(_root, "link/other.ghx", "en"));
        }
        finally { Directory.Delete(link); }
        if (!OperatingSystem.IsWindows())
        {
            File.CreateSymbolicLink(Path.Combine(_root, "dangling.ghx"), Path.Combine(_root, "uncreated"));
            Assert.Throws<InvalidOperationException>(() => new GrasshopperGraphFile(_root, "dangling.ghx", "en").RequireNew());
        }
    }

    [Fact]
    public void CreateNeverOverwritesAndPatchChecksOriginalBytes()
    {
        var file = new GrasshopperGraphFile(_root, "plan.ghx", "en");
        file.RequireNew();
        file.Publish("first", null);
        Assert.Throws<InvalidOperationException>(() => file.Publish("second", null));
        Assert.Equal("first", Encoding.UTF8.GetString(file.Read()));
        var original = file.Read();
        file.Publish("second", original);
        Assert.Throws<InvalidOperationException>(() => file.Publish("stale", original));
        Assert.Throws<InvalidOperationException>(() => file.UndoCreate("stale"));
        Assert.Equal("second", Encoding.UTF8.GetString(file.Read()));
        file.UndoCreate("second");
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
    }

    [Fact]
    public void BindsToCapturedRhinoSerialBeforeUserCodeOnEverySolve()
    {
        const string source = "#! python 3\n'canopy'\nfrom __future__ import (\n    annotations,\n)\nresult = __rhino_doc__.Name";
        var script = GrasshopperGraphScriptBinding.Bind(source, 418);
        Assert.StartsWith("#! python 3\n", script);
        Assert.Contains(source, script);
        Assert.True(script.IndexOf("raise RuntimeError", StringComparison.Ordinal) < script.IndexOf("exec(compile(", StringComparison.Ordinal));
        Assert.Contains("RhinoDoc.FromRuntimeSerialNumber(418)", script);
        Assert.Contains("OnPingDocument().RhinoDocument.RuntimeSerialNumber != 418", script);
        Assert.True(script.IndexOf("raise RuntimeError", StringComparison.Ordinal) < script.IndexOf("result =", StringComparison.Ordinal));
    }

    [Fact]
    public void PostCommitCleanupFailuresKeepThePreparedReceiptAndAttemptEveryRelease()
    {
        var id = Guid.NewGuid();
        var committed = new ToolCallResult(true, "committed", CreatedIds: [id]);
        var receipt = committed with { ContentText = "gh.finalizationFailed" };
        var ran = new List<int>();
        var result = GrasshopperGraphFinalization.Finish(committed, receipt, null, "en",
            () => { ran.Add(1); throw new IOException(); },
            () => { ran.Add(2); throw new InvalidOperationException(); },
            () => ran.Add(3));
        Assert.Equal(new[] { 1, 2, 3 }, ran);
        Assert.Same(receipt, result);
        Assert.Equal(id, Assert.Single(result!.CreatedIds!));
    }

    [Fact]
    public void CleanupDuringRollbackKeepsOriginalFailureAndAllReleaseFailures()
    {
        var primary = new OperationCanceledException();
        var first = new IOException();
        var second = new InvalidOperationException();
        var ran = false;
        var result = Assert.Throws<AggregateException>(() => GrasshopperGraphFinalization.Finish(null, null, primary, "en",
            () => throw first, () => throw second, () => ran = true));
        Assert.True(ran);
        Assert.Equal("gh.rollbackFailed", result.Data["i18nKey"]);
        Assert.Equal(new Exception[] { primary, first, second }, result.InnerExceptions);
    }

    [Fact]
    public void PatchRemainsPublishedWhenTheDisplacedFileCannotBeDeleted()
    {
        var file = new GrasshopperGraphFile(_root, "canopy.ghx", "en");
        file.Publish("approved", null);
        var original = file.Read();
        Assert.False(file.Publish("patched", original, _ => throw new UnauthorizedAccessException()));
        Assert.Equal("patched", Encoding.UTF8.GetString(file.Read()));
        Assert.Equal(original, File.ReadAllBytes(Path.Combine(_root, file.RecoveryPath)));
    }

    [Fact]
    public void ManagedStructuralRevisionIgnoresCanvasDriftButRetainsPersistentGraphEdits()
    {
        const string xml = """
            <chunk name="Graph"><items count="5"><item name="InstanceGuid">component-1</item><item name="Source">wire-1</item><item name="Min">2</item><item name="Code">a = 1</item><item name="Member">group-1</item></items><chunks><chunk name="Attributes"><items count="2"><item name="Pivot">8,12</item><item name="Bounds">10,20,30,40</item></items></chunk></chunks></chunk>
            """;
        static string Hash(string state, bool layout) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(GrasshopperGraphRevisionInput.PersistentXml(state, ignoreLayout: layout))));
        var drift = xml.Replace("8,12", "9,13").Replace("10,20,30,40", "11,21,31,41");
        Assert.Equal(Hash(xml, true), Hash(drift, true));
        Assert.NotEqual(Hash(xml, false), Hash(drift, false));
        foreach (var edit in new[] { xml.Replace("component-1", "component-2"), xml.Replace("wire-1", "wire-2"),
            xml.Replace(">2</item>", ">3</item>"), xml.Replace("a = 1", "a = 2"), xml.Replace("group-1", "group-2") })
            Assert.NotEqual(Hash(xml, true), Hash(edit, true));
    }

    [Fact]
    public void SelectionDoesNotStaleGraphButPivotDomainAndReferenceEditsDo()
    {
        const string attributes = "<chunk name='Attributes'><items count='2'><item name='Selected' type_name='gh_bool'>true</item><item name='Pivot'>8,12</item></items></chunk>";
        var xml = $"<chunk name='Graph'><chunks>{attributes}</chunks><items><item name='Min'>2</item><item name='RefID'>ref1</item><item name='Selected' type_name='gh_bool'>true</item></items></chunk>";
        var original = GrasshopperGraphRevisionInput.PersistentXml(xml);
        Assert.Equal(original, GrasshopperGraphRevisionInput.PersistentXml(xml.Replace("true</item><item name='Pivot'", "false</item><item name='Pivot'")));
        Assert.Equal(original, GrasshopperGraphRevisionInput.PersistentXml(xml.Replace("<item name='Selected' type_name='gh_bool'>true</item><item name='Pivot'", "<item name='Pivot'").Replace("count='2'", "count='1'")));
        foreach (var edit in new[] { xml.Replace("8,12", "9,12"), xml.Replace(">2</item>", ">8</item>"), xml.Replace("ref1", "ref2"), xml.Replace("true</item></items>", "false</item></items>") })
            Assert.NotEqual(original, GrasshopperGraphRevisionInput.PersistentXml(edit));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PartialTransferRecoversWiresAndControlsFromIndependentCheckpoint(bool failDuringFirstMove)
    {
        var transfer = new GrasshopperGraphTransfer();
        var live = new List<string> { "slider=5", "wire=slider->height", "group=Input" };
        var originals = live.ToArray();
        string[] checkpoint = [];
        var backup = new List<string>();
        Assert.Throws<IOException>(() => transfer.Replace(() => checkpoint = live.ToArray(),
            () =>
            {
                backup.Add(live[0]);
                if (failDuringFirstMove) throw new IOException();
                backup.AddRange(live.Skip(1)); live.Clear();
            }, () => { live.Add("incomplete candidate"); throw new IOException(); }));
        bool usedCheckpoint = false;
        transfer.Restore(live.Clear, () => live.AddRange(backup), () => { usedCheckpoint = true; live.AddRange(checkpoint); },
            () => Assert.Equal(originals, live));
        Assert.Equal(failDuringFirstMove, usedCheckpoint);
        Assert.Equal(originals, live);
    }

    private sealed class PanelProperties
    {
        public string NickName { get; set; } = "";
        public string UserText { get; set; } = "";
    }

    [Theory]
    [InlineData("Panel")]
    [InlineData("Post-It™")]
    public void RestoresPanelNicknameAndExactMixedNewlinesAfterArchiveRead(string nickname)
    {
        var source = new PanelProperties { NickName = nickname, UserText = "one\ntwo\r\nthree\r" };
        var decoded = new PanelProperties { UserText = "one\r\ntwo\r\nthree\r\n" };
        GrasshopperGraphCheckpoint.RestorePanel(source, decoded, "en");
        Assert.Equal(source.NickName, decoded.NickName);
        Assert.Equal(source.UserText, decoded.UserText);
    }

    [Fact]
    public void SeparatesComponentAndPortMessagesWhenTheyContainTheSameWarning()
    {
        string[] all = ["constraint", "constraint", "missing"];
        Assert.Equal(["constraint"], GrasshopperGraphCheckpoint.OwnMessages(all, ["constraint", "missing"], "en"));
        Assert.Throws<InvalidOperationException>(() => GrasshopperGraphCheckpoint.OwnMessages(all, ["different"], "en"));
    }
}
