using MikiRhino.Core.Configuration;
using MikiRhino.Core.Sessions;
using MikiRhino.Host.Abstractions.Bridge;

namespace MikiRhino.Host.Tests;

public sealed class ConstraintsAndOnboardingBridgeTests
{
    [Fact]
    public void ClosedContractsRoundTripAndRejectInvalidBoundsOrDuplicateIdentifiers()
    {
        var probe = new TestConnectionRequest("Gemini", "https://private.example", "m", "raw-test-key");
        Assert.DoesNotContain("raw-test-key", probe.ToString());
        Assert.DoesNotContain("private.example", probe.ToString());
        Assert.Equal(probe, UiBridgeCodec.ParseRequest(UiBridgeCodec.SerializeRequest("1", probe)).Request);
        var result = new ConnectionTestedEvent(true, 42, 3, ConnectionTestedEvent.LocalizedMessage(true, "en"));
        Assert.Equal(result, UiBridgeCodec.ParseEvent(UiBridgeCodec.SerializeEvent("1", result)).Event);
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeEvent("1", result with { Message = "raw provider error body" }));
        DesignConstraint row = new("id", "Label", "Rule");
        var request = new UpdateConstraintsRequest("42", [row]);
        var parsed = Assert.IsType<UpdateConstraintsRequest>(UiBridgeCodec.ParseRequest(UiBridgeCodec.SerializeRequest("2", request)).Request);
        Assert.Equal(row, Assert.Single(parsed.Constraints));
        var reply = new ConstraintsUpdatedEvent("42", [row]);
        Assert.Equal(row, Assert.Single(Assert.IsType<ConstraintsUpdatedEvent>(UiBridgeCodec.ParseEvent(UiBridgeCodec.SerializeEvent("3", reply)).Event).Constraints));
        foreach (DesignConstraint[] invalid in new DesignConstraint[][] { [row, row], [row with { RuleText = new string('x', 257) }],
            [row with { Label = new string('x', 257) }], [row with { Status = "Passed" }], Enumerable.Range(0, 17).Select(i => row with { Id = "id-" + i }).ToArray() })
            Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeRequest("1", request with { Constraints = invalid }));
        var minimal = UiBridgeCodec.SerializeRequest("4", request).Replace(",\"enabled\":true,\"status\":\"Unknown\"", "");
        Assert.Equal(row, Assert.Single(Assert.IsType<UpdateConstraintsRequest>(UiBridgeCodec.ParseRequest(minimal).Request).Constraints));
    }

    [Theory]
    [InlineData("{")] [InlineData("[null]")] [InlineData("oversize")]
    public void UnreadableDocumentBlocksRunsButRemainsRecoverableWithoutLosingItsFile(string content)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new DocumentConstraintStore(dir.FullName);
            var bad = Path.Combine(dir.FullName, "Bad.3dm");
            var good = Path.Combine(dir.FullName, "Good.3dm");
            store.Save(good, [new("height", "H", "12 m")], []);
            var file = Path.Combine(dir.FullName, SessionHistoryStore.DocumentKey(bad) + ".constraints.json");
            var bytes = System.Text.Encoding.UTF8.GetBytes(content == "oversize" ? new string('x', 65537) : content);
            File.WriteAllBytes(file, bytes);
            var broken = store.Open(bad, []);
            Assert.True(broken.NeedsReplacement); Assert.Empty(broken.Rows);
            Assert.Throws<InvalidOperationException>(() => broken.ForRun());
            Assert.Throws<InvalidOperationException>(() => store.Replace(bad, broken, [], [], false));
            Assert.Equal(bytes, File.ReadAllBytes(file));
            Assert.Equal("height", Assert.Single(store.Open(good, []).ForRun()).Id);
            var repaired = store.Replace(bad, broken, [new("recovered", "Area", "42 m²")], [], true);
            Assert.Equal("recovered", Assert.Single(repaired.ForRun()).Id);
            Assert.Equal("recovered", Assert.Single(store.Open(bad, []).ForRun()).Id);
        }
        finally { dir.Delete(true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SaveAsPreservesUnreadablePinsAcrossReopenUntilExplicitReplacement(bool destinationHasOldPins)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var original = Path.Combine(dir.FullName, "A.3dm");
            var destination = Path.Combine(dir.FullName, "B.3dm");
            string Sidecar(string path) => Path.Combine(dir.FullName, SessionHistoryStore.DocumentKey(path) + ".constraints.json");
            File.WriteAllText(original, "Model A");
            const string corrupt = "{private-corrupt-evidence";
            File.WriteAllText(Sidecar(original), corrupt);
            var store = new DocumentConstraintStore(dir.FullName);
            if (destinationHasOldPins)
            {
                File.WriteAllText(destination, "Earlier model B");
                store.Save(destination, [new("old", "Old B", "Earlier rule")], []);
            }

            var pins = store.Open(original, []);
            Assert.True(pins.NeedsReplacement);
            store.PersistConfirmedSave(original, pins);
            Assert.Equal(corrupt, File.ReadAllText(Sidecar(original)));

            var save = Assert.IsType<SessionSaveTarget>(SessionSaveTarget.Capture(42, destination, original, exportSelected: false));
            Assert.Null(save.Confirm(42, original));
            File.Copy(original, destination, overwrite: true);
            store.PersistConfirmedSave(Assert.IsType<string>(save.Confirm(42, destination)), pins);
            Assert.Equal("Model A", File.ReadAllText(destination));
            var marker = File.ReadAllText(Sidecar(destination));
            Assert.Equal("{\"needsReplacement\":true}", marker);

            var reopenedStore = new DocumentConstraintStore(dir.FullName);
            var reopened = reopenedStore.Open(destination, []);
            Assert.True(reopened.NeedsReplacement);
            Assert.Empty(reopened.Rows);
            Assert.Throws<InvalidOperationException>(() => reopened.ForRun());
            Assert.Throws<InvalidOperationException>(() => reopenedStore.Replace(destination, reopened, [], [], replaceUnreadable: false));
            Assert.Throws<InvalidOperationException>(() => reopenedStore.Replace(destination, reopened,
                [new("bad", "Label", new string('x', 257))], [], replaceUnreadable: true));
            Assert.Equal(marker, File.ReadAllText(Sidecar(destination)));

            const string secret = "temporary-private-value";
            reopenedStore.Replace(destination, reopened, [new("new", "New B", "12 m " + secret)], [secret], replaceUnreadable: true);
            var restored = Assert.Single(new DocumentConstraintStore(dir.FullName).Open(destination, []).ForRun());
            Assert.Equal("new", restored.Id);
            Assert.Equal("12 m [REDACTED]", restored.RuleText);
            Assert.DoesNotContain(secret, File.ReadAllText(Sidecar(destination)));
            Assert.Equal(corrupt, File.ReadAllText(Sidecar(original)));
            Assert.True(reopenedStore.Open(original, []).NeedsReplacement);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void DocumentStoreIsIsolatedAtomicallyReplacedAndSanitizedOnDisk()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new DocumentConstraintStore(dir.FullName);
            var path = Path.Combine(dir.FullName, "Design.3dm");
            var other = Path.Combine(dir.FullName, "Other.3dm");
            const string secret = "ordinary-private-value";
            store.Save(path, [new("h", "Limit " + secret, "Height 120m sk-testsecret")], [secret]);
            var serialized = File.ReadAllText(Assert.Single(Directory.GetFiles(dir.FullName)));
            Assert.DoesNotContain(secret, serialized); Assert.DoesNotContain("sk-testsecret", serialized);
            var row = Assert.Single(store.Load(path, []));
            Assert.Contains("120m", row.RuleText); Assert.Contains("[REDACTED]", row.Label);
            Assert.Empty(store.Load(other, []));
            Assert.Throws<InvalidOperationException>(() => store.Save(path, [new(secret, "ID", "rule")], [secret]));
            Assert.Equal(row, Assert.Single(store.Load(path, [])));
            store.Save(path, [], []);
            Assert.Empty(store.Load(path, [])); Assert.Single(Directory.GetFiles(dir.FullName));
        }
        finally { dir.Delete(true); }
    }
}
