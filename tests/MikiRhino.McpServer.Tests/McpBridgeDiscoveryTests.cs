using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace MikiRhino.McpServer.Tests;

public sealed class McpBridgeDiscoveryTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("miki-bridge-").FullName;
    private string Pathname => Path.Combine(_directory, "mcp-bridge.json");
    private static McpBridgeDescriptor Descriptor => new()
    {
        Version = "0.2.0", RhinoVersion = "8.30", EndpointUrl = "http://127.0.0.1:8123/mcp",
        Token = "private-native-token-fixture", ActiveDocumentName = "Tower.3dm", ActiveDocumentSerial = 42,
        Capabilities = ["cad", "openbim"]
    };

    [Fact]
    public void AtomicRoundTripIsPrivateAndLeavesNoTemporaryFiles()
    {
        McpBridgeDiscovery.Write(Descriptor, Pathname);
        var actual = Assert.IsType<McpBridgeDescriptor>(McpBridgeDiscovery.TryReadLive(Pathname));
        Assert.Equal(Descriptor.Token, actual.Token);
        Assert.Equal(Descriptor.ActiveDocumentSerial, actual.ActiveDocumentSerial);
        Assert.Equal(Descriptor.Capabilities, actual.Capabilities);
        Assert.Equal(Descriptor.Pid, actual.Pid);
        Assert.DoesNotContain(Descriptor.Token, actual.ToString());
        if (OperatingSystem.IsWindows()) AssertPrivateWindows(Pathname);
        else Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Pathname));
        McpBridgeDiscovery.Write(Descriptor with { ActiveDocumentName = "Updated.3dm" }, Pathname);
        Assert.Equal("Updated.3dm", McpBridgeDiscovery.TryReadLive(Pathname)!.ActiveDocumentName);
        Assert.Single(Directory.GetFiles(_directory));
        if (OperatingSystem.IsWindows()) AssertPrivateWindows(Pathname);
    }

    [Fact]
    public async Task ReadersOnlyObserveCompleteAtomicGenerations()
    {
        McpBridgeDiscovery.Write(Descriptor, Pathname);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var reads = 0;
        var reader = Task.Run(async () =>
        {
            while (!timeout.IsCancellationRequested)
            {
                using var stream = new FileStream(Pathname, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var json = await JsonDocument.ParseAsync(stream);
                Assert.Contains(json.RootElement.GetProperty("activeDocumentName").GetString(), new[] { "Tower.3dm", "A.3dm", "B.3dm" });
                Assert.Equal(Descriptor.Token, json.RootElement.GetProperty("token").GetString());
                Interlocked.Increment(ref reads);
                await Task.Yield();
            }
        });
        try
        {
            for (var i = 0; i < 20; i++)
            {
                McpBridgeDiscovery.Write(Descriptor with { ActiveDocumentName = i % 2 == 0 ? "A.3dm" : "B.3dm" }, Pathname);
                await Task.Delay(1, timeout.Token);
            }
        }
        finally { await timeout.CancelAsync(); }
        await reader.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(reads > 0);
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PublicationReplacesAnOpenGenerationAndPreservesTheNewPrivatePermissions(bool loosenOldPermissions)
    {
        var path = Path.Combine(_directory, "mcp-桥接.json");
        McpBridgeDiscovery.Write(Descriptor, path);
        if (loosenOldPermissions)
        {
            if (OperatingSystem.IsWindows()) AddInheritedWindowsPermission(path);
            else File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
        }
        using var heldReader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var replacement = Descriptor with { Token = "new-private-native-token-fixture", ActiveDocumentName = "新文件.3dm" };

        // The old handle stays open throughout publication; success cannot depend on a retry
        // eventually finding a gap between readers. It must still refer to the complete old file.
        McpBridgeDiscovery.Write(replacement, path);
        using var original = JsonDocument.Parse(heldReader);
        Assert.Equal(Descriptor.Token, original.RootElement.GetProperty("token").GetString());
        Assert.Equal(Descriptor.ActiveDocumentName, original.RootElement.GetProperty("activeDocumentName").GetString());
        var current = Assert.IsType<McpBridgeDescriptor>(McpBridgeDiscovery.TryReadLive(path));
        Assert.Equal(replacement.Token, current.Token);
        Assert.Equal(replacement.ActiveDocumentName, current.ActiveDocumentName);
        if (OperatingSystem.IsWindows()) AssertPrivateWindows(path);
        else Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public void PublicationFailureReportsOnlyTheStageAndNumericCode()
    {
        Directory.CreateDirectory(Pathname);
        var error = Assert.Throws<InvalidOperationException>(() => McpBridgeDiscovery.Write(Descriptor, Pathname));
        Assert.Null(error.InnerException);
        Assert.DoesNotContain(Pathname, error.ToString());
        Assert.DoesNotContain(Descriptor.Token, error.ToString());
        Assert.Equal("mcp.discoveryWriteFailed", error.Data["i18nKey"]);
        Assert.IsType<string>(error.Data["discoveryStage"]);
        Assert.IsType<int>(error.Data["hResult"]);
        Assert.Contains("0x", error.Message);
        Assert.Empty(Directory.GetFiles(_directory));
        Assert.True(Directory.Exists(Pathname));
    }

    [Theory]
    [InlineData("http://example.com/mcp")]
    [InlineData("https://example.com/mcp")]
    [InlineData("http://127.0.0.2:8000/mcp")]
    [InlineData("http://127.1:8000/mcp")]
    [InlineData("http://2130706433/mcp")]
    [InlineData("http://localhost.evil/mcp")]
    [InlineData("http://user:secret@localhost/mcp")]
    [InlineData("http://localhost/mcp?token=secret")]
    [InlineData("http://[::ffff:127.0.0.1]/mcp")]
    public void UnsafeEndpointsAreNeverPublished(string endpoint)
    {
        var error = Assert.Throws<InvalidOperationException>(() => McpBridgeDiscovery.Write(Descriptor with { EndpointUrl = endpoint }, Pathname));
        Assert.DoesNotContain(Descriptor.Token, error.ToString());
        Assert.DoesNotContain("secret", error.Message);
        Assert.False(File.Exists(Pathname));
    }

    [Theory]
    [InlineData("http://localhost:8123/mcp")]
    [InlineData("http://[::1]:8123/mcp")]
    [InlineData("https://127.0.0.1:8123/mcp")]
    public void ExactLoopbackFormsAreAccepted(string endpoint)
    {
        McpBridgeDiscovery.Write(Descriptor with { EndpointUrl = endpoint }, Pathname);
        Assert.Equal(endpoint, McpBridgeDiscovery.TryReadLive(Pathname)!.EndpointUrl);
    }

    [Fact]
    public void StalePidInvalidSchemaAndLoosePermissionsFailClosed()
    {
        McpBridgeDiscovery.Write(Descriptor, Pathname);
        Assert.Null(McpBridgeDiscovery.TryReadLive(Pathname, _ => false));
        Assert.False(File.Exists(Pathname));
        McpBridgeDiscovery.Write(Descriptor, Pathname);
        File.WriteAllText(Pathname, File.ReadAllText(Pathname).Replace("\"schemaVersion\": 1", "\"schemaVersion\": 9", StringComparison.Ordinal));
        Assert.Null(McpBridgeDiscovery.TryReadLive(Pathname));
        McpBridgeDiscovery.Write(Descriptor, Pathname);
        if (OperatingSystem.IsWindows()) AddInheritedWindowsPermission(Pathname);
        else File.SetUnixFileMode(Pathname, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
        Assert.Null(McpBridgeDiscovery.TryReadLive(Pathname));
        McpBridgeDiscovery.Write(Descriptor, Pathname);
        Assert.NotNull(McpBridgeDiscovery.TryReadLive(Pathname));
    }

    [Fact]
    public void ClearOnlyRemovesMatchingProcessAndHandlesMissingFiles()
    {
        McpBridgeDiscovery.Write(Descriptor, Pathname);
        McpBridgeDiscovery.Clear(Descriptor.Pid + 1, Pathname);
        Assert.True(File.Exists(Pathname));
        McpBridgeDiscovery.Clear(Descriptor.Pid, Pathname);
        Assert.False(File.Exists(Pathname));
        McpBridgeDiscovery.Clear(Descriptor.Pid, Pathname);
    }

    [Theory]
    [InlineData("token")]
    [InlineData("Token")]
    [InlineData("TOKEN")]
    [InlineData("SchemaVersion")]
    [InlineData("unknown")]
    public void DuplicateMixedCaseAliasesAndUnmappedFieldsAreRejected(string property)
    {
        McpBridgeDiscovery.Write(Descriptor, Pathname);
        var json = File.ReadAllText(Pathname).Insert(1, $"\"{property}\":\"injected-native-credential\",");
        File.WriteAllText(Pathname, json);
        Assert.Null(McpBridgeDiscovery.TryReadLive(Pathname));
    }

    [Fact]
    public void StaleCleanupPreservesAPublicationReplacedWhileLivenessWasChecked()
    {
        McpBridgeDiscovery.Write(Descriptor, Pathname);
        var replacement = Descriptor with { Pid = Descriptor.Pid + 1, Token = "fresh-replacement-token" };
        Assert.Null(McpBridgeDiscovery.TryReadLive(Pathname, _ => { McpBridgeDiscovery.Write(replacement, Pathname); return false; }));
        Assert.Equal(replacement.Token, McpBridgeDiscovery.TryReadLive(Pathname, pid => pid == replacement.Pid)!.Token);
    }

    [Fact]
    public async Task AnOlderServerCannotRemoveANewerPublicationInTheSameProcess()
    {
        await using var older = new McpServerHost(new FakeTools(), new RecordingGate(), 42);
        await using var newer = new McpServerHost(new FakeTools(), new RecordingGate(), 84);
        older.Start(); newer.Start();
        older.PublishDiscovery("0.2.0", "8.30", "Old.3dm", ["cad"], Pathname);
        newer.PublishDiscovery("0.2.0", "8.30", "New.3dm", ["cad"], Pathname);
        await older.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal("New.3dm", McpBridgeDiscovery.TryReadLive(Pathname)!.ActiveDocumentName);
        await newer.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(File.Exists(Pathname));
    }

    [Fact]
    public void LinksAtTheTargetAndAnyAncestorAreRejectedWithoutTouchingTheirTargets()
    {
        var real = Path.Combine(_directory, "real"); Directory.CreateDirectory(real);
        var victim = Path.Combine(real, "credential.json");
        McpBridgeDiscovery.Write(Descriptor, victim);
        var original = File.ReadAllText(victim);
        if (OperatingSystem.IsWindows()) Junction(Pathname, real);
        else File.CreateSymbolicLink(Pathname, victim);
        Assert.Throws<InvalidOperationException>(() => McpBridgeDiscovery.Write(Descriptor, Pathname));
        Assert.Null(McpBridgeDiscovery.TryReadLive(Pathname));
        McpBridgeDiscovery.Clear(path: Pathname);
        Assert.Equal(original, File.ReadAllText(victim));
        if (OperatingSystem.IsWindows()) Directory.Delete(Pathname); else File.Delete(Pathname);
        var link = Path.Combine(_directory, "linked");
        if (OperatingSystem.IsWindows()) Junction(link, real); else Directory.CreateSymbolicLink(link, real);
        var nested = Path.Combine(link, "new", "mcp-bridge.json");
        Assert.Throws<InvalidOperationException>(() => McpBridgeDiscovery.Write(Descriptor, nested));
        Assert.Null(McpBridgeDiscovery.TryReadLive(Path.Combine(link, "credential.json")));
        McpBridgeDiscovery.Clear(path: Path.Combine(link, "credential.json"));
        Assert.Equal(original, File.ReadAllText(victim));
        Assert.False(Directory.Exists(Path.Combine(real, "new")));
        Directory.Delete(link);
        if (!OperatingSystem.IsWindows())
        {
            File.CreateSymbolicLink(Pathname, Path.Combine(real, "missing.json"));
            Assert.Throws<InvalidOperationException>(() => McpBridgeDiscovery.Write(Descriptor, Pathname));
            Assert.Null(McpBridgeDiscovery.TryReadLive(Pathname));
            File.Delete(Pathname);
        }
    }

    [Fact]
    public async Task RetirementRemovesDiscoveryBeforeWaitingForApprovalAndNewBindingGetsANewCredential()
    {
        await using var fixture = new McpFixture();
        fixture.Server.PublishDiscovery("0.2.0", "8.30", "A.3dm", ["cad"], Pathname);
        var first = McpBridgeDiscovery.TryReadLive(Pathname)!;
        await fixture.InitializeAsync();
        fixture.Gate.Handler = async ct => { await Task.Delay(Timeout.Infinite, ct); return true; };
        var call = fixture.SendAsync(McpFixture.Call("write"));
        await fixture.Gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var stopping = fixture.Server.DisposeAsync().AsTask();
        Assert.False(File.Exists(Pathname));
        await stopping.WaitAsync(TimeSpan.FromSeconds(3));
        using var response = await call.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Empty(fixture.Tools.Calls);
        Assert.Throws<InvalidOperationException>(() => fixture.Server.PublishDiscovery("0.2.0", "8.30", "Stale.3dm", ["cad"], Pathname));
        await using var rebound = new McpServerHost(new FakeTools { ActiveDocument = 84 }, new RecordingGate(), 84);
        rebound.Start(); rebound.PublishDiscovery("0.2.0", "8.30", "B.3dm", ["cad"], Pathname);
        var current = McpBridgeDiscovery.TryReadLive(Pathname)!;
        Assert.Equal(84u, current.ActiveDocumentSerial); Assert.Equal("B.3dm", current.ActiveDocumentName);
        Assert.NotEqual(first.Token, current.Token);
        await fixture.Server.DisposeAsync();
        Assert.Equal(current.Token, McpBridgeDiscovery.TryReadLive(Pathname)!.Token);
        await rebound.DisposeAsync();
        Assert.False(File.Exists(Pathname));
    }

    [SupportedOSPlatform("windows")]
    private static void AssertPrivateWindows(string path)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var acl = new FileInfo(path).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        Assert.True(acl.AreAccessRulesProtected);
        Assert.Equal(identity.User, acl.GetOwner(typeof(SecurityIdentifier)));
        var rule = Assert.Single(acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>());
        Assert.Equal(identity.User, rule.IdentityReference); Assert.False(rule.IsInherited);
        Assert.Equal(AccessControlType.Allow, rule.AccessControlType); Assert.Equal(FileSystemRights.FullControl, rule.FileSystemRights);
    }

    [SupportedOSPlatform("windows")]
    private static void AddInheritedWindowsPermission(string path)
    {
        var file = new FileInfo(path); var acl = file.GetAccessControl();
        acl.SetAccessRuleProtection(false, true);
        acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), FileSystemRights.Read, AccessControlType.Allow));
        file.SetAccessControl(acl);
    }

    private static void Junction(string link, string target)
    {
        using var process = Process.Start(new ProcessStartInfo("cmd.exe")
        { Arguments = $"/c mklink /J \"{link}\" \"{target}\"", UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        Assert.True(process.WaitForExit(5000)); Assert.Equal(0, process.ExitCode);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
