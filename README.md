# MikiRhino

**The Open, Deterministic AI Design Workspace for Rhino & Grasshopper**

MikiRhino is an open-core (MIT) AI-aided design workspace for Rhino 9 on Windows (architected for multi-target Rhino 8 and macOS support). Unlike closed SaaS CAD copilots, MikiRhino puts architects and computational designers back in full control: **Bring Your Own Key (BYOK) & local-first privacy**, **exact NURBS/Brep geometry**, **atomic undo & viewport diff previews**, **OpenBIM / IFC4 verification**, and an **open Miki Skills ecosystem**.

---

## Why MikiRhino?

| Capability | Closed SaaS CAD Copilots (e.g., Reer AI) | MikiRhino |
|---|---|---|
| **Model & Cost Control** | Locked SaaS subscription | **BYOK** (OpenAI, Anthropic, Gemini, local Magpie gateway) + live token/latency meter |
| **Data Sovereignty** | Vendor-controlled cloud mediation | **Local-first** — secrets behind `ISecretStore` (DPAPI on Win), zero forced cloud storage |
| **Geometry Integrity** | LLM-scripted output prone to topology errors | **Exact NURBS / Extrusion / Closed Brep defaults** + mandatory readback verification |
| **Safety & Reversibility** | Post-hoc `Ctrl+Z` | **Pre-apply `DisplayConduit` visual diff preview** + single-turn atomic `UndoRecord` |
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
│   └── MikiRhino.Plugin/           # Rhino 9 Win (.rhp) In-Process Tool Host, Eto Dockable Panel & WebView
├── ui/                             # Vite + TypeScript single-file embedded frontend (en + zh-CN)
├── skills/builtin/                 # Built-in architectural Miki Skills (/sync, /drawing, /audit)
├── tests/                          # xUnit test suites + Vitest UI tests
└── docs/
    ├── ARCHITECTURE.md             # 5-layer architecture & dependency boundaries
    ├── ROADMAP.md                  # M0 -> M3 execution milestones
    ├── reference/legacy-invariants.md  # Proven invariants carried over from predecessor repos
    └── specs/                      # Sprint 1 implementation specs (S1-01 to S1-05)
```

---

## Documentation Index

- [Agent Engineering Constitution (`AGENTS.md`)](AGENTS.md)
- [System Architecture (`docs/ARCHITECTURE.md`)](docs/ARCHITECTURE.md)
- [Product Roadmap (`docs/ROADMAP.md`)](docs/ROADMAP.md)
- [Legacy Engineering Invariants (`docs/reference/legacy-invariants.md`)](docs/reference/legacy-invariants.md)
- [Sprint 1 Implementation Specs (`docs/specs/`)](docs/specs/)

---

## Predecessors & Attribution

MikiRhino consolidates and re-architects work from:
- `mikidaren/Miki-Rhino` (independent BYOK modeling panel & DPAPI settings)
- `mikidaren/Magpie-Rhino` (architectural loop, `ProjectWorkflow`, `ModelingRunMeter`, `ModelingContextProjection`, offline OCC-only IFC compliance path)
- `mikidaren/Miki-GrasshopperWarehouse` (lightweight OpenBIM kernels & verified IFC4 exchange)

---

## 中文简介

**MikiRhino** 是面向 Rhino 9（Windows 优先，架构原生预留 Rhino 8 与 macOS 多目标支持）的**开源（MIT）、确定性 AI 辅助设计与建筑工作区**。

核心定位是成为 **CAD 领域的 Cursor / Claude Code**：
- **自带密钥与模型主权（BYOK）**：原生支持 OpenAI、Anthropic（含 Prompt Caching）、Google Gemini 及本地 Magpie 网关，内置实时 Token 与延迟仪表盘；
- **进程内原生引擎**：摆脱对 Rhino 9 `RhinoAI` 反射与 `_MCPStart` 的强依赖，以 `ICadHost` 抽象直接驱动 `RhinoCommon`；
- **可逆且可预览的工程安全门**：每轮修改包裹在单一原子 `UndoRecord` 中，结构修改支持视口 `DisplayConduit` 改前预览高亮；
- **开放 Miki Skills 生态**：用标准 `SKILL.md` + Python/Grasshopper 封装可复用工作流（`/sync`、`/drawing`、`/grasshopper`、`/audit`），对标并超越闭源商业方案。

## License

MIT License. See [LICENSE](LICENSE).
