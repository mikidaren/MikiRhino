# Your first five minutes with MikiRhino

## Open the panel

1. On Windows, open Rhino's `PackageManager`. When the package is available in your feed, search for `miki-rhino`, install the version matching your Rhino major version, and restart Rhino. The default Yak distribution targets Rhino 8.21 or later. Rhino 9 uses a separate build.
2. For a local installation, close Rhino and follow the verified staging instructions in the [build guide](../README.md#build-and-install-locally). The minimum runtime baseline is Rhino 8.20 on .NET 8. An 8.20 installation needs a compatible local build.
3. Open a model or a blank document and run `MikiRhino` at the Rhino command line.

## Connect a provider

In **Provider settings**, choose a provider, enter the base URL, a model ID your account can access, and the API key. Select **Save settings**. Use **Refresh models** to check what the configured endpoint offers. The host protects the saved key with Windows DPAPI for the current user. Leaving the key field blank preserves the saved key.

| Provider | Base URL |
|---|---|
| OpenAI-compatible | `https://api.openai.com/v1` for OpenAI, or the compatible service's documented API prefix |
| Anthropic | `https://api.anthropic.com` |
| Gemini | `https://generativelanguage.googleapis.com` |
| Magpie gateway | Your gateway's OpenAI-compatible base URL, including its API prefix. HTTP is supported on loopback only. |

Choose English or 简体中文 under **Language**. Your selected provider receives the request and relevant document context.

## Try a read-only task

Select a closed solid. Type `/audit` and request its validity, dimensions and closure. Compare the reported object ID with your selection. For an architectural edit, review the proposed units, dimensions and plan before approving the design basis. Read back the result after a commit. YOLO mode still asks for design-basis and destructive approvals.

| Slash command | First task |
|---|---|
| `/sync` | Audit the scene or calculate window-to-wall ratio on a tagged facade. |
| `/drawing` | Compose an A1 sheet from named drawing views. |
| `/grasshopper` | Inspect the active definition and preview slider bounds. |
| `/openbim` | Review reachability and room areas in a synchronized space program. |
| `/render` | Apply a viewport style and capture named views. |

## Add a custom Miki Skill

Create `.miki-rhino/skills/office-audit/SKILL.md` beside a saved model. Copy [the audit skill](../skills/builtin/audit/SKILL.md) as a working template. Change its `id`, `slashCommand`, English and Chinese names/descriptions, and the instructions below the frontmatter. For a read-only office check, retain `executionMode: prompt`, `readOnly: true` and `entryScript: null`. Open a new panel session and find the new command in the skills drawer. To share a skill across projects, use `~/.config/miki-rhino/skills/<skill>/SKILL.md`. Python and Grasshopper skill entries use paths relative to their skill folder.

## Reproduce the offline scorecard

From the repository root with the .NET 8 SDK:

```sh
dotnet run --project src/MikiRhino.Benchmarks -c Release -- --offline --out artifacts/benchmarks
```

Read `scorecard.json` or `scorecard.md` for the six results. Each case uses a scripted provider and an in-memory host with the production modeling session, safety gate and domain engines. Token usage comes from synthetic fixture deltas, and wall time measures local execution. The infeasible program runs a pre-apply spatial review. The slider rejection intentionally leaves a failed write unresolved at the call limit. A passing safety assertion can therefore have a declined or limited session outcome. Use Windows Rhino to check native surfaces, viewports and Grasshopper solves. Live model comparisons require separately collected BYOK runs.

## 中文速用

Windows 用户可在 Rhino 的 `PackageManager` 中搜索 `miki-rhino`（发布到相应源后可用），安装与版本匹配的软件包并重启。默认 Yak 包适用于 Rhino 8.21+，Rhino 9 使用独立构建。打开模型后运行 `MikiRhino`，在设置中选择供应商、基础 URL 和模型 ID，输入密钥并保存。选择「简体中文」可切换界面。

先选中实体，用 `/audit` 检查尺寸与闭合性。建模前确认单位、尺度和计划，提交后按对象 ID 核验结果。将自定义 `SKILL.md` 放在模型旁的 `.miki-rhino/skills/<名称>/`。离线基准无需密钥，两个计分卡记录测试断言和计量数据。实际 Rhino 几何与视口效果需在 Windows 中验证。
