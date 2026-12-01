using System.Text.Json;
using MikiRhino.Host.Abstractions.Diagnostics;

namespace MikiRhino.Host.Tests;

public sealed class SelfTestReportTests
{
    [Theory]
    [InlineData(false, 0, false, true)]
    [InlineData(true, 0, false, false)]
    [InlineData(false, 1, false, false)]
    [InlineData(true, 5, false, false)]
    [InlineData(false, 1, true, true)]
    [InlineData(true, 5, true, true)]
    public void GuardRequiresExplicitConsentForExistingOrModifiedWork(bool modified, int objects, bool allowed, bool expected)
    {
        Assert.Equal(expected, SelfTestGuard.CanRun(modified, objects, allowed));
    }

    [Fact]
    public void GuardNeverTreatsInvalidObjectCountsAsAnEmptyDocument() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => SelfTestGuard.CanRun(false, -1));

    [Fact]
    public void AllSevenLiveStepsAndUnchangedObjectCountAreRequiredForSuccess()
    {
        Assert.True(Report(PassingSteps()).Passed);
        Assert.False(Report([]).Passed);
        Assert.False(Report(PassingSteps().Take(6)).Passed);
        Assert.False(Report(PassingSteps(), finalCount: 1).Passed);
        Assert.False(Report(PassingSteps(), documentUnchanged: false).Passed);
        Assert.False(Report(PassingSteps().Select(s => s.Number == 3 ? s with { Status = SelfTestStepStatus.Skipped } : s)).Passed);
        Assert.False(Report(PassingSteps().Select(s => s.Number == 4 ? s with { Status = SelfTestStepStatus.Failed } : s)).Passed);
    }

    [Fact]
    public void DuplicateStepCannotMasqueradeAsSevenChecks() =>
        Assert.Throws<ArgumentException>(() => Report(PassingSteps().Select(s => s.Number == 7 ? s with { Number = 1 } : s)));

    [Fact]
    public void UnsupportedStepAndNegativeTimingAreRejected()
    {
        Assert.Throws<ArgumentException>(() => Report([new(8, SelfTestStepStatus.Passed, 1)]));
        Assert.Throws<ArgumentException>(() => Report([new(1, SelfTestStepStatus.Passed, -1)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => Report(PassingSteps(), elapsed: -1));
    }

    [Fact]
    public void SlowRunIsReportedWithoutInventingATimePass()
    {
        var report = Report(PassingSteps(), elapsed: 5001);
        Assert.True(report.Passed);
        Assert.False(report.WithinTimeTarget);
        using var json = JsonDocument.Parse(report.ToJson());
        Assert.False(json.RootElement.GetProperty("withinTimeTarget").GetBoolean());
        Assert.Equal(5001, json.RootElement.GetProperty("elapsedMilliseconds").GetInt64());
    }

    [Fact]
    public void JsonAndMarkdownExposeRealFailuresAndLiveMode()
    {
        var steps = PassingSteps().Select(s => s.Number == 2 ? s with { Status = SelfTestStepStatus.Failed, DiagnosticKey = "selfTest.geometryFailed" } : s);
        var report = Report(steps);
        using var json = JsonDocument.Parse(report.ToJson());
        Assert.Equal("live-rhino", json.RootElement.GetProperty("mode").GetString());
        Assert.False(json.RootElement.GetProperty("passed").GetBoolean());
        Assert.Equal("Failed", json.RootElement.GetProperty("steps")[1].GetProperty("status").GetString());
        Assert.Contains("6/7", report.ToMarkdown());
        Assert.Contains("selfTest.geometryFailed", report.ToMarkdown());
        Assert.Contains("FAIL", report.ToMarkdown());
        Assert.Contains("Brep", report.ToMarkdown("zh-CN"));
    }

    [Fact]
    public void ReportsDoNotAcceptUnboundedOrUntrustedExceptionText()
    {
        Assert.Throws<ArgumentException>(() => Report([new(1, SelfTestStepStatus.Failed, 1, "secret-api-key\n| injected |") ]));
        var steps = PassingSteps().ToArray();
        var report = Report(steps);
        steps[0] = steps[0] with { Status = SelfTestStepStatus.Failed };
        Assert.True(report.Passed);
    }

    [Fact]
    public void ReportWritesUtf8JsonOrMarkdownAndNeverOverwrites()
    {
        var directory = Path.Combine(Path.GetTempPath(), "miki-selftest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var report = Report(PassingSteps());
            var jsonPath = Path.Combine(directory, "report.json");
            var markdownPath = Path.Combine(directory, "report.md");
            report.WriteTo(jsonPath);
            report.WriteTo(markdownPath, "zh-CN");
            Assert.Equal((byte)'{', File.ReadAllBytes(jsonPath)[0]);
            Assert.Contains("Brep", File.ReadAllText(markdownPath));
            Assert.Throws<IOException>(() => report.WriteTo(jsonPath));
            Assert.Equal(report.ToJson(), File.ReadAllText(jsonPath));
            Assert.Throws<ArgumentException>(() => report.WriteTo(Path.Combine(directory, "report.txt")));
            Assert.Throws<ArgumentException>(() => report.WriteTo("relative.json"));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static IEnumerable<SelfTestStepResult> PassingSteps() =>
        Enumerable.Range(1, 7).Select(number => new SelfTestStepResult(number, SelfTestStepStatus.Passed, 10));

    private static SelfTestSuiteReport Report(IEnumerable<SelfTestStepResult> steps, int finalCount = 0,
        bool documentUnchanged = true, long elapsed = 70) => new(steps, elapsed, 0, finalCount, documentUnchanged);
}
