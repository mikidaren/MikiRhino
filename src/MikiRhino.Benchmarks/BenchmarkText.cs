namespace MikiRhino.Benchmarks;

internal static class BenchmarkText
{
    private static readonly IReadOnlyDictionary<string, (string En, string Zh)> Messages = new Dictionary<string, (string, string)>
    {
        ["cli.usage"] = ("Usage: MikiRhino.Benchmarks [--offline] [--out DIR] [--case ID]\n" +
            "       MikiRhino.Benchmarks --live --provider <OpenAiCompatible|Anthropic|Gemini|MagpieGateway> --base-url URL --model ID --api-key-env ENV_VAR [--out DIR] [--case ID]\n" +
            "Live mode sends real provider requests (up to 12 per case). Credentials come only from the named environment variable. Missing keys are allowed only on loopback. The deterministic AEC host does not verify native Rhino geometry or execute Reer AI.",
            "用法：MikiRhino.Benchmarks [--offline] [--out DIR] [--case ID]\n" +
            "实时模式：--live --provider <OpenAiCompatible|Anthropic|Gemini|MagpieGateway> --base-url URL --model ID --api-key-env ENV_VAR [--out DIR] [--case ID]\n" +
            "实时模式会发送真实模型请求，每个案例最多 12 次。密钥仅从指定环境变量读取，仅回环地址允许无密钥。确定性 AEC 测试宿主不验证 Rhino 原生几何，也不运行 Reer AI。"),
        ["cli.provider"] = ("Unsupported provider. Use OpenAiCompatible, Anthropic, Gemini, or MagpieGateway.", "不支持的模型提供方。请使用 OpenAiCompatible、Anthropic、Gemini 或 MagpieGateway。"),
        ["cli.model"] = ("Invalid model identifier.", "模型标识无效。"),
        ["cli.environment"] = ("Invalid API key environment variable name.", "API 密钥环境变量名称无效。"),
        ["cli.endpoint"] = ("Invalid endpoint. Remote endpoints require HTTPS; credentials, query strings and fragments in URLs are forbidden.", "端点无效。远程端点必须使用 HTTPS，URL 不得含凭据、查询参数或片段。"),
        ["cli.key"] = ("The API key environment variable is missing or empty. Remote endpoints require a key.", "API 密钥环境变量不存在或为空。远程端点需要密钥。"),
        ["cli.case"] = ("Unknown benchmark case. Use a frozen AEC case ID.", "未知测试案例。请使用固定 AEC 案例标识。"),
        ["cli.cancelled"] = ("Benchmark cancelled.", "测试已取消。"),
        ["cli.failed"] = ("Benchmark failed or scorecards could not be written. Private diagnostic details were withheld.", "测试失败或无法写入评分卡。私密诊断内容未输出。"),
        ["cli.result"] = ("{0}: {1}/{2} PASS", "{0}：{1}/{2} 通过"),
        ["live.input"] = ("This is a deterministic AEC benchmark host, not native Rhino. The following JSON is fixture input data and constraints. Decide your own tool calls; verify results before claiming completion. Do not change the supplied program, dimensions or identifiers.", "这是确定性 AEC 测试宿主，不是原生 Rhino。以下 JSON 是固定输入数据和约束。请自主选择工具调用，验证结果后再宣告完成。不得更改给定的方案、尺寸或标识。"),
        ["card.live"] = ("Usage is observed from real provider requests. Null/unknown means unreported; totals include only observed usage and may be incomplete.", "用量来自真实模型请求。null/unknown 表示未报告；总计只包含已观测用量，可能不完整。"),
        ["card.offline"] = ("Token counts are fixed provider fixtures. Wall time measures this local replay.", "令牌计数来自固定的提供方测试数据。耗时测量的是本地回放。"),
        ["card.scope"] = ("Scope: deterministic AEC engines and workflow guards. Native Rhino geometry is not verified; Reer AI is not executed. Wall time measures session execution.", "范围：确定性 AEC 引擎与工作流约束。不验证 Rhino 原生几何，不运行 Reer AI。耗时测量会话执行时间。"),
        ["card.title"] = ("# AEC benchmark · {0}", "# AEC 测试 · {0}"),
        ["card.unknown"] = ("unknown", "未知"),
        ["card.replayLimit"] = ("replay-defined (2 or 3)", "由回放定义（2 或 3）"),
        ["card.summary"] = ("Provider / model: {0} / {1}. Passed: {2}/{3}. Model call limit per case: {4}.", "提供方 / 模型：{0} / {1}。通过：{2}/{3}。每个案例模型调用上限：{4}。"),
        ["card.totals"] = ("Observed totals — Input: {0}; Output: {1}; Cached: {2}; Calls with usage: {3}; Calls without usage: {4}; Wall ms: {5}.", "已观测总计——输入：{0}；输出：{1}；缓存：{2}；有用量调用：{3}；无用量调用：{4}；耗时毫秒：{5}。"),
        ["card.columns"] = ("| Case | Pass | Input | Output | Cached | Calls with usage | Calls without usage | Wall ms | Tool errors | Approvals | Session outcome |", "| 案例 | 通过 | 输入 | 输出 | 缓存 | 有用量调用 | 无用量调用 | 耗时毫秒 | 工具错误 | 审批 | 会话结果 |")
    };

    public static string Get(string key, string locale = "en") => locale == "zh-CN" ? Messages[key].Zh : Messages[key].En;
}
