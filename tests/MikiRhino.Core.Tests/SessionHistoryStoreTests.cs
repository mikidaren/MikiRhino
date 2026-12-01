using System.Text;
using System.Text.Json;
using MikiRhino.Core.Sessions;

namespace MikiRhino.Core.Tests;

public sealed class SessionHistoryStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "miki-session-test-" + Guid.NewGuid().ToString("N"));
    private string Document => Path.Combine(_root, "project", "model.3dm");
    private string FilePath => Path.Combine(_root, SessionHistoryStore.DocumentKey(Document) + ".json");
    private SessionHistoryStore Store => new(_root);

    [Fact]
    public async Task PersistsOnlyRoleAndSanitizedTruncatedTextAcrossInstances()
    {
        const string secret = "unusual credential!?sentinel";
        var entries = new[]
        {
            new SessionSummaryEntry("user", "Build walls. " + secret + " " + Uri.EscapeDataString(secret)),
            new SessionSummaryEntry("assistant", "Done. " + Convert.ToBase64String(Encoding.UTF8.GetBytes(secret))),
            new SessionSummaryEntry("tool", "raw-tool-arguments-sentinel"),
            new SessionSummaryEntry("system", "raw-system-context-sentinel")
        };
        await Store.SaveAsync(Document, entries, [secret]);
        var json = await File.ReadAllTextAsync(FilePath);
        Assert.DoesNotContain(secret, json); Assert.DoesNotContain("sentinel", json);
        using var parsed = JsonDocument.Parse(json);
        Assert.All(parsed.RootElement.EnumerateArray(), row => Assert.Equal(["role", "text"], row.EnumerateObject().Select(property => property.Name)));
        var restored = await Store.LoadAsync(Document, [secret]);
        Assert.Equal(2, restored.Count); Assert.StartsWith("Build walls.", restored[0].Text); Assert.StartsWith("Done.", restored[1].Text);
        Assert.DoesNotContain(secret, entries[0].ToString());
    }

    [Theory]
    [InlineData("Authorization: Bearer credential-sentinel")]
    [InlineData("api_key = credential-sentinel")]
    [InlineData("{\"apiKey\":\"credential-sentinel\"}")]
    [InlineData("password: credential-sentinel")]
    [InlineData("密钥：credential-sentinel")]
    [InlineData("Bearer credential-sentinel")]
    [InlineData("sk-testcredential-sentinel")]
    [InlineData("https://name:credential-sentinel@example.test/path?token=credential-sentinel")]
    [InlineData("-----BEGIN PRIVATE KEY-----\ncredential-sentinel\n-----END PRIVATE KEY-----")]
    [InlineData("data:image/png;base64,credential-sentinel")]
    public async Task CredentialAndImagePatternsAreRemoved(string malicious)
    {
        await Store.SaveAsync(Document, [new("assistant", malicious)], []);
        Assert.DoesNotContain("credential-sentinel", await File.ReadAllTextAsync(FilePath));
    }

    [Fact]
    public async Task RedactsBeforeTruncationAndBoundsEntriesAndFileSize()
    {
        var text = new string('界', SessionHistoryStore.MaximumTextCharacters - 2) + "boundary-secret" + new string('界', 2000);
        await Store.SaveAsync(Document, Enumerable.Range(0, 100).Select(_ => new SessionSummaryEntry("user", text)), ["boundary-secret"]);
        var restored = await Store.LoadAsync(Document, []);
        Assert.Equal(SessionHistoryStore.MaximumEntries, restored.Count);
        Assert.All(restored, row => { Assert.True(row.Text.Length <= SessionHistoryStore.MaximumTextCharacters); Assert.DoesNotContain("bound", row.Text); });
        Assert.True(new FileInfo(FilePath).Length <= SessionHistoryStore.MaximumFileBytes);
        await Store.SaveAsync(Document, [new("assistant", new string('A', 5000))], []);
        Assert.DoesNotContain(new string('A', 64), await File.ReadAllTextAsync(FilePath));
    }

    [Fact]
    public async Task DocumentIdentitySurvivesReopenAndDoesNotMixSameNamedFiles()
    {
        var other = Path.Combine(_root, "other", "model.3dm");
        await Store.SaveAsync(Document, [new("user", "Project A")], []);
        await Store.SaveAsync(other, [new("user", "Project B")], []);
        Assert.Equal("Project A", Assert.Single(await Store.LoadAsync(Document, [])).Text);
        Assert.Equal("Project B", Assert.Single(await Store.LoadAsync(other, [])).Text);
        Assert.Equal(SessionHistoryStore.DocumentKey(Document), SessionHistoryStore.DocumentKey(Path.Combine(_root, "project", ".", "model.3dm")));
        Assert.DoesNotContain("model", Path.GetFileName(FilePath));
        Assert.Throws<InvalidOperationException>(() => SessionHistoryStore.DocumentKey("unsaved.3dm"));
    }

    [Theory]
    [InlineData("[{\"role\":\"tool\",\"text\":\"bad\"}]")]
    [InlineData("[{\"role\":\"user\",\"text\":\"bad\",\"apiKey\":\"sensitive\"}]")]
    [InlineData("[{\"role\":\"user\",\"text\":\"bad\",\"image\":\"data:image/png;base64,AA\"}]")]
    [InlineData("[{\"role\":\"user\",\"text\":\"first\",\"text\":\"second\"}]")]
    [InlineData("{\"messages\":[]}")]
    [InlineData("malformed")]
    public async Task RejectsUnknownOrDuplicateFieldsAndInvalidDocuments(string json)
    {
        Directory.CreateDirectory(_root); await File.WriteAllTextAsync(FilePath, json);
        Assert.Empty(await Store.LoadAsync(Document, []));
    }

    [Fact]
    public async Task SanitizesTamperedFilesAgainOnReadAndRejectsOversizedFiles()
    {
        Directory.CreateDirectory(_root);
        await File.WriteAllTextAsync(FilePath, "[{\"role\":\"assistant\",\"text\":\"credential-sentinel\"}]");
        Assert.DoesNotContain("credential-sentinel", Assert.Single(await Store.LoadAsync(Document, ["credential-sentinel"])).Text);
        await File.WriteAllTextAsync(FilePath, new string(' ', SessionHistoryStore.MaximumFileBytes + 1));
        Assert.Empty(await Store.LoadAsync(Document, []));
    }

    [Fact]
    public async Task CancellationPreservesPreviousFileAndConcurrentSavesAreAtomic()
    {
        var store = Store;
        await store.SaveAsync(Document, [new("user", "Before")], []);
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveAsync(Document, [new("user", "After")], [], cancellation.Token));
        Assert.Equal("Before", Assert.Single(await store.LoadAsync(Document, [])).Text);
        await Task.WhenAll(Enumerable.Range(0, 12).Select(index => store.SaveAsync(Document,
            Enumerable.Range(0, 20).Select(_ => new SessionSummaryEntry("user", $"Run {index}")), [])));
        var restored = await store.LoadAsync(Document, []);
        Assert.Equal(20, restored.Count); Assert.Single(restored.Select(row => row.Text).Distinct());
        Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
    }

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); }
}
