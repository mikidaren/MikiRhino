using System.Text;
using System.Text.Json;
using MikiRhino.Providers.Discovery;

namespace MikiRhino.Providers.Tests;

public sealed class MagpieConnectionReaderTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "miki-magpie-reader-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> directoryLinks = [];
    private readonly List<string> fileLinks = [];
    private string ConnectionPath => Path.Combine(root, ".config", "miki-rhino", "magpie-connection.json");

    [Theory]
    [InlineData("default")]
    [InlineData("architecture/fast")]
    [InlineData("group/auto")]
    [InlineData("auto")]
    [InlineData("department/subgroup/auto")]
    [InlineData(" group/Auto ")]
    public async Task ReadsThePublishedConnectionWithoutChangingTheModelOrFile(string model)
    {
        var json = JsonSerializer.Serialize(new { baseUrl = "http://127.0.0.1:8787", gatewayUrl = "https://upstream.example/v1", apiKey = "native-secret-key", model });
        Write(json);
        var result = await new MagpieConnectionReader(ConnectionPath).ReadAsync();
        Assert.Equal(MagpieConnectionReadStatus.Success, result.Status);
        Assert.Null(result.ErrorKey);
        var connection = Assert.IsType<MagpieConnection>(result.Connection);
        Assert.Equal("http://127.0.0.1:8787/v1", connection.BaseUrl);
        Assert.Equal("https://upstream.example/v1", connection.GatewayUrl);
        Assert.Equal(model, connection.Model);
        Assert.Equal("native-secret-key", connection.ApiKey);
        Assert.Equal(json, await File.ReadAllTextAsync(ConnectionPath));
        Assert.DoesNotContain("native-secret-key", JsonSerializer.Serialize(connection));
        Assert.DoesNotContain("upstream.example", JsonSerializer.Serialize(connection));
        Assert.DoesNotContain("native-secret-key", JsonSerializer.Serialize(result));
        Assert.DoesNotContain("native-secret-key", connection.ToString());
        Assert.DoesNotContain("native-secret-key", result.ToString());
    }

    [Theory]
    [InlineData("http://localhost:8787/v1")]
    [InlineData("http://[::1]:8787/v1")]
    public async Task AcceptsOnlyExplicitHttpLoopbackHosts(string url)
    {
        Write(JsonSerializer.Serialize(new { baseUrl = url, model = "group/auto" }));
        var result = await new MagpieConnectionReader(ConnectionPath).ReadAsync();
        Assert.Equal(MagpieConnectionReadStatus.Success, result.Status);
        Assert.Null(result.Connection!.ApiKey);
    }

    [Theory]
    [InlineData("https://localhost:8787/v1")]
    [InlineData("https://127.0.0.1:8787/v1")]
    [InlineData("http://127.0.0.2/v1")]
    [InlineData("http://127.1/v1")]
    [InlineData("http://2130706433/v1")]
    [InlineData("http://0x7f000001/v1")]
    [InlineData("http://[::ffff:127.0.0.1]/v1")]
    [InlineData("http://localhost.evil.example/v1")]
    [InlineData("http://169.254.169.254/latest")]
    [InlineData("http://private-token@localhost/v1")]
    [InlineData("http://localhost/v1?api_key=private-token")]
    [InlineData("file:///private-token")]
    public async Task RejectsUnsafeEndpointsWithoutReflectingTheirContents(string url)
    {
        Write(JsonSerializer.Serialize(new { baseUrl = url, model = "default", apiKey = "private-token" }));
        AssertFailure(await new MagpieConnectionReader(ConnectionPath).ReadAsync(), MagpieConnectionReadStatus.Invalid, "magpie.connectionInvalid");
    }

    [Theory]
    [InlineData("not-json-private-token")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"gatewayUrl\":\"http://localhost:8787\",\"model\":\"default\"}")]
    [InlineData("{\"baseUrl\":\"http://localhost:8787\"}")]
    [InlineData("{\"baseUrl\":\"http://localhost:8787\",\"model\":\" \"}")]
    [InlineData("{\"baseUrl\":\"http://localhost:8787\",\"model\":\"default\",\"apiKey\":123}")]
    [InlineData("{\"baseUrl\":\"http://localhost:8787\",\"model\":\"default\",\"apiKey\":\"private-token\\r\\nInjected: true\"}")]
    [InlineData("{\"baseUrl\":\"http://localhost:8787\",\"model\":\"default\",\"gatewayUrl\":\"https://remote.example\\n\"}")]
    [InlineData("{\"baseUrl\":\"http://localhost:8787\",\"model\":\"first\",\"model\":\"second\"}")]
    public async Task RejectsMalformedOrIncompleteConnectionsWithoutFallback(string json)
    {
        Write(json);
        AssertFailure(await new MagpieConnectionReader(ConnectionPath).ReadAsync(), MagpieConnectionReadStatus.Invalid, "magpie.connectionInvalid");
    }

    [Fact]
    public async Task MissingAndInvalidPathsReturnSafeErrorsWithoutCreatingAnything()
    {
        AssertFailure(await new MagpieConnectionReader(ConnectionPath).ReadAsync(), MagpieConnectionReadStatus.Missing, "magpie.connectionMissing");
        Assert.False(Directory.Exists(root));
        AssertFailure(await new MagpieConnectionReader("private-token\0.json").ReadAsync(), MagpieConnectionReadStatus.Unavailable, "magpie.connectionReadFailed");
    }

    [Theory]
    [InlineData("baseUrl")]
    [InlineData("model")]
    public async Task RejectsCredentialsReflectedInPublicConnectionFields(string field)
    {
        var values = new Dictionary<string, string>
        {
            ["baseUrl"] = "http://localhost:8787/v1",
            ["model"] = "group/auto",
            ["apiKey"] = "private-token"
        };
        values[field] = field == "baseUrl" ? "http://localhost/private-token" : "group/private-token";
        Write(JsonSerializer.Serialize(values));
        AssertFailure(await new MagpieConnectionReader(ConnectionPath).ReadAsync(), MagpieConnectionReadStatus.Invalid, "magpie.connectionInvalid");
    }

    [Fact]
    public async Task RejectsEmptyFilesAndDirectoriesWithoutThrowing()
    {
        Write("");
        AssertFailure(await new MagpieConnectionReader(ConnectionPath).ReadAsync(), MagpieConnectionReadStatus.Invalid, "magpie.connectionInvalid");
        File.Delete(ConnectionPath);
        Directory.CreateDirectory(ConnectionPath);
        AssertFailure(await new MagpieConnectionReader(ConnectionPath).ReadAsync(), MagpieConnectionReadStatus.Invalid, "magpie.connectionInvalid");
    }

    [Fact]
    public async Task AllowsExactly64KiBAndRejectsOneByteMoreBeforeParsing()
    {
        const string json = "{\"baseUrl\":\"http://localhost:8787\",\"model\":\"default\"}";
        Write(json.PadRight(64 * 1024));
        Assert.Equal(MagpieConnectionReadStatus.Success, (await new MagpieConnectionReader(ConnectionPath).ReadAsync()).Status);
        await File.AppendAllTextAsync(ConnectionPath, " ");
        AssertFailure(await new MagpieConnectionReader(ConnectionPath).ReadAsync(), MagpieConnectionReadStatus.TooLarge, "magpie.connectionTooLarge");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefusesFileSymlinksIncludingDanglingLinks(bool dangling)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ConnectionPath)!);
        var target = Path.Combine(root, "target.json");
        if (OperatingSystem.IsWindows())
        {
            if (!dangling) Directory.CreateDirectory(target);
            LinkDirectory(ConnectionPath, target);
        }
        else
        {
            if (!dangling) await File.WriteAllTextAsync(target, "{\"baseUrl\":\"http://localhost:8787\",\"model\":\"private-token\"}");
            File.CreateSymbolicLink(ConnectionPath, target);
            fileLinks.Add(ConnectionPath);
        }
        AssertFailure(await new MagpieConnectionReader(ConnectionPath).ReadAsync(), MagpieConnectionReadStatus.UnsafePath, "magpie.connectionUnsafePath");
    }

    [Theory]
    [InlineData("profile", false)]
    [InlineData("config", false)]
    [InlineData("app", false)]
    [InlineData("profile", true)]
    [InlineData("config", true)]
    [InlineData("app", true)]
    public async Task RefusesEveryParentSymlinkIncludingDanglingParents(string component, bool dangling)
    {
        Directory.CreateDirectory(root);
        var target = Path.Combine(root, "target");
        if (!dangling)
        {
            Directory.CreateDirectory(target);
            await File.WriteAllTextAsync(Path.Combine(target, "magpie-connection.json"), "{\"baseUrl\":\"http://localhost:8787\",\"model\":\"default\"}");
        }
        var link = component switch
        {
            "profile" => Path.Combine(root, "profile"),
            "config" => Path.Combine(root, "profile", ".config"),
            _ => Path.Combine(root, "profile", ".config", "miki-rhino")
        };
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        LinkDirectory(link, target);
        var path = Path.Combine(root, "profile", ".config", "miki-rhino", "magpie-connection.json");
        AssertFailure(await new MagpieConnectionReader(path).ReadAsync(), MagpieConnectionReadStatus.UnsafePath, "magpie.connectionUnsafePath");
    }

    [Fact]
    public async Task PropagatesCallerCancellationBeforeFileAccess()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new MagpieConnectionReader(ConnectionPath).ReadAsync(cancellation.Token));
        Assert.False(Directory.Exists(root));
    }

    private void Write(string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ConnectionPath)!);
        File.WriteAllText(ConnectionPath, json, new UTF8Encoding(false));
    }

    private static void AssertFailure(MagpieConnectionReadResult result, MagpieConnectionReadStatus status, string key)
    {
        Assert.Equal(status, result.Status);
        Assert.Equal(key, result.ErrorKey);
        Assert.Null(result.Connection);
        Assert.DoesNotContain("private-token", result.ToString());
        Assert.DoesNotContain("private-token", JsonSerializer.Serialize(result));
    }

    private void LinkDirectory(string path, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(path, target);
            directoryLinks.Add(path);
            return;
        }
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
        {
            ArgumentList = { "/d", "/c", "mklink", "/J", path, target }, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true
        })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        directoryLinks.Add(path);
    }

    public void Dispose()
    {
        // Remove links themselves before recursively removing only the fixture's regular directories.
        foreach (var link in directoryLinks)
        {
            if (OperatingSystem.IsWindows()) Directory.Delete(link, recursive: false);
            else File.Delete(link);
        }
        foreach (var link in fileLinks) File.Delete(link);
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}
