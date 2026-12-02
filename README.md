# MikiRhino

[![CI](https://github.com/mikidaren/MikiRhino/actions/workflows/ci.yml/badge.svg)](https://github.com/mikidaren/MikiRhino/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Rhino 8.20+ and 9.0 · Windows](https://img.shields.io/badge/Rhino-8.20%2B%20%26%209.0%20%7C%20Windows-005A9C)](#supported-platforms)

**The Open, Deterministic AI Design Workspace for Rhino & Grasshopper — CAD's Cursor / Claude Code**

Plan a model, inspect exact geometry, review a viewport preview, and apply approved changes from a docked Rhino panel. MikiRhino connects your own OpenAI-compatible, Anthropic, Gemini, or Magpie endpoint to in-process RhinoCommon tools. The MIT source and portable Miki Skills let you inspect and extend the workflow.

Deterministic checks cover geometry readback, approval rules, and package integrity. Each synchronous CAD commit batch has its own undo record, so you can review and reverse changes as the model develops.

[Quickstart](#30-second-quickstart) · [Built-in skills](#built-in-slash-commands-and-tools) · [MCP](#connect-an-external-assistant-with-mcp) · [Contributing](CONTRIBUTING.md) · [Security](SECURITY.md) · [Changelog](CHANGELOG.md)

## Supported platforms

| Target | Current support |
|---|---|
| Windows / Rhino 8 | Minimum runtime baseline: Rhino 8.20 with .NET 8. The distributed `rh8` package uses the pinned 8.21 SDK and requires **Rhino 8.21+**. |
| Windows / Rhino 9 | Separate `rh9` build, compiled against `RhinoCommon 9.0.26300.9401`. |
| macOS | Keychain implementation and host abstractions are present. A macOS plugin build, Yak distribution, and native panel verification remain future work. |
| Ubuntu | Portable .NET tests, UI tests, and package/release validation; no Rhino desktop host. |

## 30-second quickstart

With Rhino installed and a matching package downloaded:

1. Get the Windows `.yak` for your Rhino major version from [GitHub Releases](https://github.com/mikidaren/MikiRhino/releases). Compare its SHA-256 with the accompanying `.sha256` file or `SHA256SUMS.txt`. Use the [local build](#build-and-install-locally) while a matching release is unavailable.
2. Close Rhino and install the downloaded file with the matching Rhino Yak CLI, then restart Rhino:

   ```powershell
   # Replace the filename with the exact .yak you downloaded; use "Rhino 9" for rh9.
   & 'C:\Program Files\Rhino 8\System\Yak.exe' install 'C:\Downloads\miki-rhino-0.2.0-rh8_21-win.yak'
   ```

3. Open a document and click the **MikiRhino** icon in the toolbar shown on first launch. The four buttons toggle the panel, start/stop the MCP bridge, and run Self Test in an empty document (temporary test geometry is rolled back). If you close the toolbar, it stays closed on later launches; run **`MikiRhinoToolbar`** to show it again. In **Provider settings**, follow an existing Magpie connection, select one of 16 platform cards and test your key, or sign in with a configured public OAuth client. Save, select a solid and try **`/audit`**. See [connection and OAuth setup](docs/AUTHENTICATION.md).

Yak supports [installing a local `.yak` file](https://developer.rhino3d.com/en/guides/yak/yak-cli-reference/#install). You can also use Rhino's PackageManager once the package is published to your Yak feed.

| Provider | Base URL |
|---|---|
| OpenAI-compatible | `https://api.openai.com/v1`, or your compatible service's documented API prefix |
| Anthropic | `https://api.anthropic.com` |
| Gemini | `https://generativelanguage.googleapis.com` |
| Magpie gateway | Automatically follows Magpie's local connection file; manual gateways require literal HTTP loopback |

Choose a model your account can access, or use **Refresh models**. Saved keys are protected with Windows DPAPI and are never returned to the panel. Your selected provider receives the request and relevant document context; usage follows its terms. English and 简体中文 are available in the panel. Continue with the [five-minute guide](docs/QUICKSTART.md).

## How MikiRhino compares

MikiRhino offers an open-source workflow for Rhino and Grasshopper. Reer is a closed-source AEC copilot with a desktop application and shared project spaces. The comparison below uses MikiRhino's implemented v0.2.0 capabilities and Reer's published product and plan information, checked **December 1, 2026**.

| Capability | MikiRhino v0.2.0 | Reer |
|---|---|---|
| Source and access | MIT source that you can inspect, modify, and redistribute | Account-based software access; terms restrict modification and redistribution |
| Billing and model choice | Your provider, model, and API key; provider usage billed under your account | Free, Pro, Max, and team plans with plan-specific usage allowances |
| Reusable workflows | Portable Markdown `SKILL.md` with prompt, Python, and Grasshopper modes | Reer Jigs wrap reusable scripts, definitions, and team workflows |
| Linked design files | Local project-relative `.3dm` links and metadata queries | Native files stay on the device and are linked by file path |
| Host/platform scope | Rhino 8/9 and Grasshopper on Windows | Rhino, Grasshopper, and Revit; macOS and Windows advertised |
| Team/project context | Local project context and shareable skill directories | Shared Project Spaces, team seats, and administration |

Sources: [Reer product and FAQ](https://www.reer.co/), [pricing](https://www.reer.co/pricing), and [software terms](https://www.reer.co/legal-terms/software-terms).

## Built-in slash commands and tools

| Command | Workflow | Representative native tools |
|---|---|---|
| [`/sync`](skills/builtin/sync/SKILL.md) | Audit layers/blocks, preview cleanup, measure GFA and window-to-wall ratio | `sync_audit_scene`, `sync_plan_cleanup`, `sync_apply_cleanup`, `sync_compute_gfa`, `sync_compute_wwr` |
| [`/drawing`](skills/builtin/drawing/SKILL.md) | Create sections and Make2D curves, compose scaled sheets, export vector PDFs | `drawing_create_section_cut`, `drawing_generate_make2d`, `drawing_compose_layout`, `drawing_export_pdf` |
| [`/grasshopper`](skills/builtin/grasshopper/SKILL.md) | Inspect a definition, validate slider/panel changes, review script patches | `gh_inspect_graph`, `gh_set_parameters`, `gh_patch_script_component` |
| [`/openbim`](skills/builtin/openbim/SKILL.md) | Synchronize a multi-storey project and review spatial constraints | `openbim_catalog`, `openbim_apply`, `openbim_inspect`, `openbim_review_spatial` |
| [`/render`](skills/builtin/render/SKILL.md) | Apply a viewport style and capture reviewed views | `render_apply_viewport_style`, `render_capture_views` |
| [`/audit`](skills/builtin/audit/SKILL.md) | Read-only validity, tolerance, closure, dimensions, and volume checks | `get_scene_summary`, `inspect_geometry`, `list_objects`, `sync_audit_scene` |

OpenBIM's area, opening, clash, and reachability checks support conceptual design review. IFC4 export/readback uses a separately installed, validated OCC-only runtime. `/render` applies Rhino viewport styles and captures PNGs.

The panel stays docked during model responses and approval waits, leaving orbit, pan, and zoom available. External object edits invalidate a pending preview. Cancelling a later step preserves earlier committed batches and manual edits. Automatic execution (YOLO) still requires design-basis and destructive-change approval. File exports and external script effects have separate recovery boundaries from CAD undo.

## Connect an external assistant with MCP

Run **`MikiRhinoMcpStart`** in the intended Rhino document. It starts a document-bound server on `127.0.0.1` with an assigned port and a fresh Bearer token. The command line displays a redacted configuration; choose **`CopyConfig`** to copy the credential-bearing configuration privately. Use **`MikiRhinoMcpStop`** to stop it. Switching the active document also stops the server.

The generated configuration has this shape (the port and token below are placeholders):

```json
{
  "mcpServers": {
    "miki-rhino": {
      "url": "http://127.0.0.1:PORT/mcp",
      "headers": {
        "Authorization": "Bearer <MCP_BEARER_TOKEN>"
      }
    }
  }
}
```

The server implements **MCP 2025-03-26 Streamable HTTP with JSON responses**. Use a client on the same computer that supports that transport, protocol negotiation, and custom authorization headers. It exposes tools through `initialize`, `tools/list`, and `tools/call`; it does not provide the older HTTP+SSE transport or a bundled stdio launcher.

| Client | Configuration and compatibility |
|---|---|
| Cursor desktop | Put the copied entry in your personal `~/.cursor/mcp.json`. Cursor documents `url` and `headers` for HTTP servers. See [Cursor MCP configuration](https://cursor.com/docs/context/mcp). |
| Google Antigravity | Use its custom `mcp_config.json` configuration. The documented Streamable HTTP field is `serverUrl` (rename `url` if needed), with the same `headers`. See [Antigravity MCP](https://antigravity.google/docs/ide/mcp). |
| Claude Desktop | Its cloud-connected **custom connectors cannot reach this loopback server**. A compatible local extension or stdio-to-HTTP bridge is required for a local setup; MikiRhino does not bundle one. See [Claude's local MCP guide](https://support.claude.com/en/articles/10949351-getting-started-with-local-mcp-servers-on-claude-desktop) and [remote connector network requirements](https://support.claude.com/en/articles/11175166-get-started-with-custom-connectors-using-remote-mcp). |

Client setup follows the linked official documentation; native end-to-end checks remain part of release UAT. Verify initialization and a read-only tool call before trying a write. MCP writes require native approval independently of the panel's YOLO setting. Keep the copied token private and refresh the configuration after restarting the server. See [SECURITY.md](SECURITY.md#loopback-mcp).

## Miki Skills: bring your office workflow

A skill is a directory containing `SKILL.md` with YAML metadata, a parameter schema, and Markdown instructions. Optional scripts or Grasshopper definitions stay inside that directory. The engine validates the package and projects it into slash commands and tool definitions; loading a skill does not execute it.

| Mode | Behavior |
|---|---|
| `prompt` | Supplies workflow instructions to the modeling session |
| `python` | Executes a reviewed entry script with explicit `__rhino_doc__` binding and JSON arguments |
| `grasshopper` | Inspects or changes validated parameters in the matching definition already open on the canvas |

Skills load from the bundled `skills/builtin/`, your `~/.config/miki-rhino/skills/`, and `.miki-rhino/skills/` beside a saved model. Copy the [audit skill](skills/builtin/audit/SKILL.md) to begin with a read-only prompt workflow, give it a unique ID/slash command, then open a new panel session. Review third-party code before enabling it. The [five-layer architecture](docs/ARCHITECTURE.md) explains the host, provider, skill, orchestration, and UI boundaries.

## Build and install locally

Install the .NET 8 SDK, Node.js 22, and Windows PowerShell 5.1 or PowerShell 7+. From a repository checkout:

```powershell
# Stage the plugin and build its deterministic ZIP.
pwsh -NoProfile -File scripts/build-yak.ps1 -RhinoTarget rh8
# Close Rhino first. This verifies every staged payload before installing.
pwsh -NoProfile -File scripts/install-local.ps1 -StagePath artifacts/yak/rh8

# Separate Rhino 9 package and destination.
pwsh -NoProfile -File scripts/build-yak.ps1 -RhinoTarget rh9
pwsh -NoProfile -File scripts/install-local.ps1 -StagePath artifacts/yak/rh9 -RhinoVersion 9

# Also create a native .yak using the installed official CLI.
pwsh -NoProfile -File scripts/build-yak.ps1 -RhinoTarget rh8 -YakPath 'C:\Program Files\Rhino 8\System\Yak.exe'
```

On stock Windows PowerShell 5.1, replace `pwsh -NoProfile` with `powershell -NoProfile -ExecutionPolicy Bypass`. To install an extracted release ZIP, pass its extracted payload directory as `-StagePath`. The script checks the complete inventory and SHA-256 values, rejects links/traversal, verifies the copied bytes, and restores the previous version if replacement fails. Restart Rhino after installation. `-InstallRoot ./artifacts/local-test` selects an isolated test destination.

The default installation is `%APPDATA%\McNeel\Rhinoceros\packages\8.0\miki-rhino\<version>` (or `9.0`). Packaging includes private managed dependencies, complete built-in skill directories, and license notices while excluding Rhino's host assemblies. Identical staged bytes produce identical ZIP bytes. See [CONTRIBUTING.md](CONTRIBUTING.md) for Windows/Ubuntu tests and the full release gates.

## Releases and verification

The [release workflow](.github/workflows/release.yml) runs packaging and release gates on Windows, verifies the SHA-256 of an exact official Yak CLI download, and creates separate `rh8`/`rh9` `.yak` and `.zip` files. Each archive has a `.sha256` sidecar; `SHA256SUMS.txt` covers all eight archives/sidecars.

A matching `v*` tag creates a **draft** GitHub Release with generated notes and all nine assets. Manual `workflow_dispatch` and workflow-file PR checks produce downloadable Actions artifacts. Maintainers complete the [native Rhino checklist](CONTRIBUTING.md#native-rhino-verification), review the [release notes](CHANGELOG.md), and publish approved packages to GitHub, Yak, and Food4Rhino. See the [release procedure](CONTRIBUTING.md#release-workflow).

## Project documentation and attribution

- [Engineering rules](AGENTS.md), [architecture](docs/ARCHITECTURE.md), [roadmap](docs/ROADMAP.md), and [implementation specifications](docs/specs/)
- [Legacy modeling, safety, privacy, and metering invariants](docs/reference/legacy-invariants.md)
- [Quickstart](docs/QUICKSTART.md), [Food4Rhino listing](docs/FOOD4RHINO.md), [contribution guide](CONTRIBUTING.md), and [security policy](SECURITY.md)

MikiRhino builds on `mikidaren/Miki-Rhino` (BYOK panel and DPAPI settings), `mikidaren/Magpie-Rhino` (architectural workflows, metering, and IFC verification), and `mikidaren/Miki-GrasshopperWarehouse` (OpenBIM kernels and IFC4 exchange).

## 中文简介

MikiRhino 是面向 Rhino 与 Grasshopper 的 MIT 开源 AI 设计工作区，支持自带 OpenAI 兼容、Anthropic、Gemini 或 Magpie 端点及密钥。当前发布目标为 Windows：默认 Rhino 8 软件包要求 **8.21+**，另有 Rhino 9 构建；8.20 是采用 .NET 8 的最低运行基线，macOS 插件尚未发布。

安装匹配的 `.yak` 并重启 Rhino，首次启动会显示 **MikiRhino** 工具栏。四个图标分别用于显示/隐藏面板、启动 MCP、停止 MCP 和运行空文档健康自检（测试几何自动回滚）；手动关闭工具栏后不会再次自动弹出，可运行 `MikiRhinoToolbar` 恢复显示。保存供应商设置后先用 `/audit` 检查选中实体。内置六个工作流，支持停靠预览、按提交批次撤销与几何回读。尺度依据和破坏性操作仍需明确审批。OpenBIM 用于概念设计审查；IFC4 使用独立验证的可选运行时。

`MikiRhinoMcpStart` 可启用仅限本机的 MCP 工具服务，客户端须支持对应 HTTP 协议与 Bearer 认证。`SKILL.md` 可封装事务所工作流。发行流程生成待维护者审核的 GitHub 草稿，正式发布及 Rhino 8/9 实机验收由维护者完成。

## License

[MIT](LICENSE). Preserve third-party notices when redistributing the plugin.
