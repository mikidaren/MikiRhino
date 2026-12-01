# MikiRhino

**The Open, Deterministic AI Design Workspace for Rhino & Grasshopper**

MikiRhino is an open-core (MIT) AI-aided design workspace for **Rhino 8.20+ (.NET 8 default) and Rhino 9** on Windows (architected for macOS cross-platform support). The default `net8.0-windows` build uses `RhinoCommon 8.21.25188.17001`; `-p:RhinoTarget=rh9` verifies `RhinoCommon 9.0.26300.9401`. The default SDK and Yak distribution target Rhino 8.21+. MikiRhino gives architects and computational designers **Bring Your Own Key (BYOK) & local-first privacy**, **exact NURBS/Brep geometry**, **atomic undo & viewport diff previews**, and an **open Miki Skills ecosystem**. OpenBIM / IFC4 verification remains on the product roadmap.

---

## Why MikiRhino?

| Capability | Closed SaaS CAD Copilots (e.g., Reer AI) | MikiRhino |
|---|---|---|
| **Model & Cost Control** | Locked SaaS subscription | **BYOK** (OpenAI, Anthropic, Gemini, local Magpie gateway) + live token/latency meter |
| **Data Sovereignty** | Vendor-controlled cloud mediation | **Local-first** — secrets behind `ISecretStore` (DPAPI on Win), zero forced cloud storage |
| **Geometry Integrity** | LLM-scripted output prone to topology errors | **Exact NURBS / Extrusion / Closed Brep defaults** + mandatory readback verification |
| **Safety & Reversibility** | Post-hoc `Ctrl+Z` | **Docked `DisplayConduit` visual diff preview** + atomic `UndoRecord` per CAD commit batch and stale-preview detection |
| **Extensibility** | Proprietary skill packs | **Open Miki Skills (`SKILL.md`)** — portable Markdown + Python/Grasshopper workflows |
| **Architecture & BIM** | Connector-specific sync | **Deterministic OpenBIM kernels** + compliant OCC-only IFC4 readback verification |

---

## Repository Layout

```text
MikiRhino/
├── AGENTS.md                       # Strict engineering rules for AI contributors (ChatGPT Codex / agents)
├── Directory.Build.props           # Shared .NET 8 build & determinism settings
├── NuGet.Config                    # Locked public nuget.org source
├── src/
│   ├── MikiRhino.Core/             # Domain contracts, settings, ISecretStore, i18n keys
│   ├── MikiRhino.Providers/        # OpenAI-compatible, Anthropic, Gemini, Magpie providers
│   ├── MikiRhino.Host.Abstractions/# Zero-RhinoCommon ICadHost, ITransactionScope, IPreviewConduit
│   ├── MikiRhino.Agent/            # ModelingSession, ProjectWorkflow, ContextProjection, RunMeter, SafetyGate
│   ├── MikiRhino.Skills/           # Open Miki Skills parser, validator, catalog & slash router
│   └── MikiRhino.Plugin/           # Rhino 8 & 9 Win (.rhp) In-Process Tool Host, Eto Dockable Panel & WebView
├── ui/                             # Vite + TypeScript single-file embedded frontend (en + zh-CN)
├── skills/builtin/                 # Built-in architectural Miki Skills (/sync, /drawing, /audit)
├── tests/                          # xUnit test suites + Vitest UI tests
├── scripts/                        # Deterministic Yak staging and SHA-256 verified local installation
└── docs/
    ├── ARCHITECTURE.md             # 5-layer architecture & dependency boundaries
    ├── ROADMAP.md                  # M0 -> M3 execution milestones
    ├── reference/legacy-invariants.md  # Proven invariants carried over from predecessor repos
    └── specs/                      # Sprint implementation specifications
```

---

## Documentation Index

- [Agent Engineering Constitution (`AGENTS.md`)](AGENTS.md)
- [System Architecture (`docs/ARCHITECTURE.md`)](docs/ARCHITECTURE.md)
- [Product Roadmap (`docs/ROADMAP.md`)](docs/ROADMAP.md)
- [Legacy Engineering Invariants (`docs/reference/legacy-invariants.md`)](docs/reference/legacy-invariants.md)
- [Implementation Specs (`docs/specs/`)](docs/specs/)

## Build and Install Locally

Use Node.js 22, the .NET 8 SDK, and PowerShell 7.2+. The minimum runtime baseline is **Rhino 8.20+**, where .NET 8 is enabled by default. The pinned default Rhino 8.21 SDK produces a Yak `rh8_21` distribution; use Rhino 8.21+ for that package. Rhino 9 has a separate SDK verification target and package build.

```powershell
pwsh -NoProfile -File scripts/build-yak.ps1
pwsh -NoProfile -File scripts/install-local.ps1 -StagePath artifacts/yak/rh8

# Build and install the Rhino 9 target.
pwsh -NoProfile -File scripts/build-yak.ps1 -RhinoTarget rh9
pwsh -NoProfile -File scripts/install-local.ps1 -StagePath artifacts/yak/rh9 -RhinoVersion 9

# Also produce a native Yak package using the installed McNeel CLI.
pwsh -NoProfile -File scripts/build-yak.ps1 -YakPath 'C:\Program Files\Rhino 8\System\Yak.exe'

# Verify packaging and exercise installation without changing Rhino's directories.
pwsh -NoProfile -File scripts/test-packaging.ps1
pwsh -NoProfile -File scripts/install-local.ps1 -StagePath artifacts/yak/rh8 -InstallRoot ./artifacts/local-test
```

`build-yak.ps1` runs `npm ci`, builds the embedded single-file UI, and builds the Release plugin. It stages private managed dependencies, full built-in skill directories, both license notices, and the package manifest under `artifacts/yak/rh8` or `rh9`. `SHA256SUMS` covers every staged payload file. A sorted ZIP with fixed entry timestamps and an external SHA-256 sidecar is also produced. Identical staged bytes produce identical ZIP bytes. Passing `-YakPath` additionally runs `Yak.exe build --platform win`; native Yak output has its own SHA-256 sidecar. See [McNeel's package guide](https://developer.rhino3d.com/en/guides/yak/creating-a-rhino-plugin-package/) for distribution-tag behavior.

`install-local.ps1` validates all checksums before replacing a version, checks the copied bytes again, and restores the previous version if replacement fails. It rejects extra files, traversal paths, symbolic links and junctions. The default Windows destination is `%APPDATA%\McNeel\Rhinoceros\packages\8.0\miki-rhino\<version>` (or `9.0`), with the selected version recorded in `manifest.txt`. Close Rhino before updating and restart it afterwards. `-InstallRoot` selects an isolated test root on Windows or Linux. The checksums establish package integrity; install only staging obtained from a trusted build.

The panel remains docked during model responses and approval waits, leaving orbit, pan and zoom available. Each synchronous CAD commit batch is individually undoable. An external object edit invalidates the pending preview and requires scene re-evaluation; cancelling afterwards preserves previously committed batches and manual edits. Native Rhino 8/9 viewport interaction, Python execution and Yak installation require local smoke testing in addition to CI.

---

## Predecessors & Attribution

MikiRhino consolidates and re-architects work from:
- `mikidaren/Miki-Rhino` (independent BYOK modeling panel & DPAPI settings)
- `mikidaren/Magpie-Rhino` (architectural loop, `ProjectWorkflow`, `ModelingRunMeter`, `ModelingContextProjection`, offline OCC-only IFC compliance path)
- `mikidaren/Miki-GrasshopperWarehouse` (lightweight OpenBIM kernels & verified IFC4 exchange)

---

## 中文简介

**MikiRhino** 是面向 **Rhino 8.20+（默认启用 .NET 8）与 Rhino 9**（Windows 优先，架构预留 macOS 支持）的**开源（MIT）、确定性 AI 辅助设计与建筑工作区**。默认 SDK 为 `RhinoCommon 8.21.25188.17001`，对应 Yak 分发门槛为 Rhino 8.21+；`-p:RhinoTarget=rh9` 使用 `RhinoCommon 9.0.26300.9401` 验证 Rhino 9 目标。

核心定位是成为 **CAD 领域的 Cursor / Claude Code**：
- **自带密钥与模型主权（BYOK）**：原生支持 OpenAI、Anthropic（含 Prompt Caching）、Google Gemini 及本地 Magpie 网关，内置实时 Token 与延迟仪表盘；
- **进程内原生引擎**：摆脱对 Rhino 9 `RhinoAI` 反射与 `_MCPStart` 的强依赖，以 `ICadHost` 抽象直接驱动 `RhinoCommon`；
- **可逆且可预览的工程安全门**：每个同步 CAD 提交批次使用独立原子 `UndoRecord`；侧栏在响应和审批等待期间保持停靠，视口可自由旋转、平移和缩放。手工修改会使待应用预览失效，后续取消保留已经提交的批次与手工修改；
- **开放 Miki Skills 生态**：用标准 `SKILL.md` + Python/Grasshopper 封装可复用工作流（`/sync`、`/drawing`、`/grasshopper`、`/audit`），对标并超越闭源商业方案。

## License

MIT License. See [LICENSE](LICENSE).
