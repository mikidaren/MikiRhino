using MikiRhino.Core.Configuration;

namespace MikiRhino.Core.Tests;

public sealed class MikiConfigurationDirectoryTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "miki-config-directory-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> directoryLinks = [];

    [Fact]
    public void CreatesTheDefaultShapeIdempotentlyWithoutCreatingFiles()
    {
        Assert.True(MikiConfigurationDirectory.TryEnsureExists(root));
        Assert.True(MikiConfigurationDirectory.TryEnsureExists(root));
        Assert.True(Directory.Exists(Path.Combine(root, ".config", "miki-rhino")));
        Assert.Empty(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void InvalidOrBlockedPathsReturnFalseWithoutThrowing()
    {
        Assert.False(MikiConfigurationDirectory.TryEnsureExists("private-token\0"));
        Assert.False(MikiConfigurationDirectory.TryEnsureExists(""));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, ".config"), "existing-user-file");
        Assert.False(MikiConfigurationDirectory.TryEnsureExists(root));
        Assert.Equal("existing-user-file", File.ReadAllText(Path.Combine(root, ".config")));
    }

    [Theory]
    [InlineData("profile", false)]
    [InlineData("config", false)]
    [InlineData("app", false)]
    [InlineData("profile", true)]
    [InlineData("config", true)]
    [InlineData("app", true)]
    public void NeverCreatesDirectoriesThroughParentOrDestinationLinks(string component, bool dangling)
    {
        Directory.CreateDirectory(root);
        var target = Path.Combine(root, "target");
        if (!dangling) Directory.CreateDirectory(target);
        var profile = Path.Combine(root, "profile");
        var link = component switch
        {
            "profile" => profile,
            "config" => Path.Combine(profile, ".config"),
            _ => Path.Combine(profile, ".config", "miki-rhino")
        };
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        LinkDirectory(link, target);
        Assert.False(MikiConfigurationDirectory.TryEnsureExists(profile));
        if (!dangling) Assert.Empty(Directory.EnumerateFileSystemEntries(target));
        else Assert.False(Directory.Exists(target));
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
        // Unlink explicitly: Windows recursive deletion fails on these live/dangling junction fixtures.
        foreach (var link in directoryLinks)
        {
            if (OperatingSystem.IsWindows()) Directory.Delete(link, recursive: false);
            else File.Delete(link);
        }
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}
