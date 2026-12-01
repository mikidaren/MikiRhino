using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MikiRhino.Host.Abstractions.Diagnostics;

public enum SelfTestStepStatus { Passed, Failed, Skipped }

/// <summary>Only stable diagnostic keys are accepted; exception text and model content are never persisted.</summary>
public sealed record SelfTestStepResult(int Number, SelfTestStepStatus Status, long ElapsedMilliseconds,
    string? DiagnosticKey = null);

public sealed record SelfTestHostInfo(string RhinoVersion, string RuntimeVersion, string SdkVersion,
    string RhinoTarget, string UnitSystem, double AbsoluteTolerance, uint DocumentSerial);

public static class SelfTestGuard
{
    public static bool CanRun(bool modified, int objectCount, bool allowNonEmpty = false)
    {
        if (objectCount < 0) throw new ArgumentOutOfRangeException(nameof(objectCount));
        return allowNonEmpty || !modified && objectCount == 0;
    }
}

public sealed class SelfTestSuiteReport
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    public SelfTestSuiteReport(IEnumerable<SelfTestStepResult> steps, long elapsedMilliseconds, int initialObjectCount,
        int finalObjectCount, bool documentUnchanged, SelfTestHostInfo? host = null)
    {
        ArgumentNullException.ThrowIfNull(steps);
        if (elapsedMilliseconds < 0 || initialObjectCount < 0 || finalObjectCount < 0)
            throw new ArgumentOutOfRangeException(nameof(elapsedMilliseconds), SelfTestI18n.Text("selfTest.invalidReport"));
        var owned = steps.ToArray();
        if (owned.Any(step => step is null || step.Number is < 1 or > 7 || step.ElapsedMilliseconds < 0 ||
                !Enum.IsDefined(step.Status) || step.DiagnosticKey is not null && !SelfTestI18n.IsDiagnostic(step.DiagnosticKey)) ||
            owned.Select(step => step.Number).Distinct().Count() != owned.Length)
            throw new ArgumentException(SelfTestI18n.Text("selfTest.invalidReport"), nameof(steps));
        Steps = Array.AsReadOnly(owned.OrderBy(step => step.Number).ToArray());
        ElapsedMilliseconds = elapsedMilliseconds;
        InitialObjectCount = initialObjectCount;
        FinalObjectCount = finalObjectCount;
        DocumentUnchanged = documentUnchanged;
        Host = host;
    }

    public string Mode => "live-rhino";
    public IReadOnlyList<SelfTestStepResult> Steps { get; }
    public long ElapsedMilliseconds { get; }
    public int InitialObjectCount { get; }
    public int FinalObjectCount { get; }
    public bool DocumentUnchanged { get; }
    public SelfTestHostInfo? Host { get; }
    public int PassedSteps => Steps.Count(step => step.Status == SelfTestStepStatus.Passed);
    public bool Passed => Steps.Count == 7 && PassedSteps == 7 && DocumentUnchanged && InitialObjectCount == FinalObjectCount;
    public bool WithinTimeTarget => ElapsedMilliseconds <= 5000;

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public string ToMarkdown(string locale = "en")
    {
        var text = new StringBuilder("# MikiRhino Self-Test\n\n");
        text.AppendLine($"`{Mode}` · {(Passed ? "PASS" : "FAIL")} · {PassedSteps}/7 · {ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture)} ms");
        text.AppendLine($"\n{SelfTestI18n.Text("selfTest.timeTarget", locale)}: {(WithinTimeTarget ? "PASS" : "FAIL")} (5000 ms)");
        text.AppendLine($"\n{SelfTestI18n.Text("selfTest.objectCounts", locale)}: {InitialObjectCount} → {FinalObjectCount}; {SelfTestI18n.Text("selfTest.documentUnchanged", locale)}: {DocumentUnchanged}");
        if (Host is { } host)
            text.AppendLine($"\nRhino {Escape(host.RhinoVersion)} · {Escape(host.RuntimeVersion)} · SDK {Escape(host.SdkVersion)} ({Escape(host.RhinoTarget)}) · {Escape(host.UnitSystem)} · {host.AbsoluteTolerance.ToString("G17", CultureInfo.InvariantCulture)}");
        text.AppendLine($"\n| # | {SelfTestI18n.Text("selfTest.check", locale)} | {SelfTestI18n.Text("selfTest.result", locale)} | ms | {SelfTestI18n.Text("selfTest.diagnostic", locale)} |\n|---|---|---|---:|---|");
        foreach (var step in Steps)
            text.AppendLine($"| {step.Number} | {SelfTestI18n.Text($"selfTest.step{step.Number}", locale)} | {step.Status} | {step.ElapsedMilliseconds} | {step.DiagnosticKey ?? ""} |");
        return text.ToString();
    }

    public void WriteTo(string path, string locale = "en")
    {
        if (!Path.IsPathFullyQualified(path) || Path.GetExtension(path).ToLowerInvariant() is not (".json" or ".md"))
            throw new ArgumentException(SelfTestI18n.Text("selfTest.invalidPath", locale), nameof(path));
        var content = Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase) ? ToJson() : ToMarkdown(locale);
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(file, new UTF8Encoding(false));
        writer.Write(content);
    }

    private static string Escape(string value) => value.Replace("|", "\\|", StringComparison.Ordinal)
        .Replace('\r', ' ').Replace('\n', ' ').Replace('<', ' ').Replace('>', ' ');
}

public static class SelfTestI18n
{
    private static readonly IReadOnlyDictionary<string, (string En, string Zh)> Messages = new Dictionary<string, (string, string)>
    {
        ["selfTest.step1"] = ("Host and SDK probe", "宿主与 SDK 探针"),
        ["selfTest.step2"] = ("Exact Brep and geometry readback", "精确 Brep 与几何回读"),
        ["selfTest.step3"] = ("Preview attach, highlight and clear", "预览挂载、高亮与清除"),
        ["selfTest.step4"] = ("Atomic rollback and residue check", "原子回滚与残留检查"),
        ["selfTest.step5"] = ("Explicitly bound Python execution", "显式绑定文档的 Python 执行"),
        ["selfTest.step6"] = ("OpenBIM, Sync and Drawing probes", "OpenBIM、Sync 与 Drawing 探针"),
        ["selfTest.step7"] = ("Embedded panel and CSP policy", "嵌入式面板与 CSP 策略"),
        ["selfTest.check"] = ("Check", "检查"), ["selfTest.result"] = ("Result", "结果"),
        ["selfTest.diagnostic"] = ("Diagnostic", "诊断"),
        ["selfTest.timeTarget"] = ("Time target", "耗时目标"),
        ["selfTest.objectCounts"] = ("Objects before / after", "运行前／后对象数"),
        ["selfTest.documentUnchanged"] = ("Document unchanged", "文档未改变"),
        ["selfTest.invalidReport"] = ("The self-test report contains invalid steps, counts or timing.", "自检报告的步骤、计数或耗时无效。"),
        ["selfTest.invalidPath"] = ("Choose an absolute, new .json or .md report path.", "请选择新的 .json 或 .md 报告绝对路径。"),
        ["selfTest.refused"] = ("Self-test refused: use a clean empty scratch document, or explicitly set AllowNonEmpty=Yes in -MikiRhinoSelfTest.", "自检已拒绝：请使用干净的空白临时文档，或在 -MikiRhinoSelfTest 中显式设置 AllowNonEmpty=Yes。"),
        ["selfTest.busy"] = ("A self-test is already pending or running.", "已有自检正在等待或运行。"),
        ["selfTest.queued"] = ("Self-test queued for the next idle cycle after this command's Undo record closes.", "自检已排队，将在此命令的撤销记录关闭后的空闲周期运行。"),
        ["selfTest.options"] = ("Self-test options; Enter to run", "自检选项；按 Enter 运行"),
        ["selfTest.reportPath"] = ("New absolute .json or .md report path (Enter for console only)", "新的 .json 或 .md 报告绝对路径（Enter 仅输出控制台）"),
        ["selfTest.no"] = ("No", "否"), ["selfTest.yes"] = ("Yes", "是"),
        ["selfTest.saved"] = ("Self-test report saved.", "自检报告已保存。"),
        ["selfTest.reportFailed"] = ("The self-test report could not be saved; no existing file was overwritten.", "自检报告未能保存；未覆盖任何现有文件。"),
        ["selfTest.failed"] = ("Self-test failed. See the step results.", "自检失败，请查看步骤结果。"),
        ["selfTest.hostFailed"] = ("The bound Rhino host, SDK, units or Undo state is unavailable.", "绑定的 Rhino 宿主、SDK、单位或撤销状态不可用。"),
        ["selfTest.geometryFailed"] = ("Exact Brep creation or independent volume readback failed.", "精确 Brep 建置或独立体积回读失败。"),
        ["selfTest.previewFailed"] = ("The preview lifecycle did not complete.", "预览生命周期未完成。"),
        ["selfTest.rollbackFailed"] = ("Rollback failed or the document differs from its initial state.", "回滚失败或文档与初始状态不同。"),
        ["selfTest.pythonFailed"] = ("Bound Python execution or its cleanup failed.", "绑定文档的 Python 执行或清理失败。"),
        ["selfTest.adaptersFailed"] = ("An adapter schema or dry-run probe failed.", "适配器模式或试运行探针失败。"),
        ["selfTest.panelFailed"] = ("The embedded panel or its CSP policy failed verification.", "嵌入式面板或其 CSP 策略未通过验证。"),
        ["selfTest.prerequisiteFailed"] = ("A required earlier check failed; this check was not executed.", "必要的先前检查失败；未执行本步骤。")
    };

    public static string Text(string key, string locale = "en") => Messages.TryGetValue(key, out var value)
        ? locale == "zh-CN" ? value.Zh : value.En : key;
    internal static bool IsDiagnostic(string key) => key is "selfTest.failed" or "selfTest.hostFailed" or "selfTest.geometryFailed" or
        "selfTest.previewFailed" or "selfTest.rollbackFailed" or "selfTest.pythonFailed" or "selfTest.adaptersFailed" or
        "selfTest.panelFailed" or "selfTest.prerequisiteFailed";
}
