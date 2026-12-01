# Changelog

Changes are grouped by release and milestone. **Unreleased** entries describe source and packages prepared for maintainer sign-off.

## 0.2.0 — Unreleased

### Added

**Milestone 0 — Foundation** ([Sprint 1 specs](docs/specs/S1-01-solution-and-providers.md))

- .NET 8 solution with separate domain, provider, host-abstraction, agent, skills, and Rhino plugin projects.
- BYOK OpenAI-compatible, Anthropic (including prompt-cache usage), Gemini, and Magpie routing; OS-isolated credentials and validated endpoints.
- Modeling sessions with design-basis approval, project planning, readback/failure tracking, viewport-image deduplication, and observed usage/timing counters.
- Validated `SKILL.md` catalog, slash-command/tool projection, and an embedded English/Simplified Chinese panel.

**Milestone 1 — Rhino reliability and packaging** ([S2-01](docs/specs/S2-01-nonmodal-ux-rh820-and-yak.md))

- Separate Rhino 8 and Rhino 9 SDK build targets with in-process RhinoCommon tools and explicit document binding.
- Docked preview/approval workflow, external-edit invalidation, and atomic undo per synchronous CAD commit batch.
- Python skill bridge, deterministic staged ZIPs, optional native Yak packaging, SHA-256 inventory checks, and rollback-capable local installation.

**Milestone 2 — CAD, drawing, and Grasshopper tools** ([S2-02](docs/specs/S2-02-sync-audit-and-metrics.md), [S2-03](docs/specs/S2-03-drawing-sheets-and-pdf.md), [S2-04](docs/specs/S2-04-grasshopper-inspector-and-bridge.md))

- `/sync` layer/block audits and controlled cleanup, naming presets, gross floor area and window-to-wall ratio measurements with completeness evidence.
- `/drawing` section cuts, styled Make2D curves, physically scaled Layout/Detail views, and verified vector PDF export.
- `/grasshopper` graph/diagnostic inspection, validated parameter batches, reviewed script patches, and Grasshopper-backed skills.
- `/audit` read-only exact-geometry inspection with object IDs, tolerance, closure, dimensions, and available volume evidence.

**Milestone 3 — OpenBIM, project context, and release validation** ([S3-01](docs/specs/S3-01-openbim-and-spatial-reviewer.md), [S3-02](docs/specs/S3-02-optional-ifc4-addon.md), [S3-03](docs/specs/S3-03-project-context-and-render.md), [S3-04](docs/specs/S3-04-benchmarks-and-release-kit.md))

- `/openbim` multi-storey polygonal project synchronization and deterministic area, opening, clash, and circulation/reachability review.
- Optional external OCC-only IFC4 export/readback integration with runtime provenance and license validation.
- Project-relative `.3dm` references, local metadata queries, `/render` viewport styles, and named-view PNG captures.
- Six offline benchmark cases, quickstart/listing documentation, and full release gates for licenses, UI integrity, both Rhino targets, and test suites.

**Milestone 4 — Interoperability, panel polish, and native diagnostics** ([S4-01](docs/specs/S4-01-ps51-and-macos-readiness.md), [S4-02](docs/specs/S4-02-embedded-mcp-server.md), [S4-03](docs/specs/S4-03-commercial-panel-ux.md), [S4-04](docs/specs/S4-04-live-rhino-selftest.md))

- Stock Windows PowerShell 5.1 support across release/packaging scripts, plus macOS Keychain implementation and platform-selecting secret-store factory.
- Opt-in document-bound MCP server using loopback Streamable HTTP, Bearer authentication, and native write approval.
- XSS-safe Markdown tables/code copy, viewport lightbox, Skills Explorer, Undo Last Turn, and sanitized per-document session history.
- `MikiRhinoSelfTest`: seven guarded checks covering the native host, geometry, preview lifecycle, rollback, explicit Python binding, tool adapters, and panel resource/CSP.

### Release preparation

- Windows automation for matching `v*` tags: packaging/release gates, SHA-256-verified pinned McNeel Yak CLI, both Rhino distributions, archive sidecars, and combined `SHA256SUMS.txt`.
- GitHub drafts with generated notes; PR/manual dry runs produce artifacts only. Public release, Yak upload, and Food4Rhino publication remain maintainer actions.
- English-first README, capability comparison, six-skill reference, client-specific MCP guidance, contribution guide, and security policy.

### Security and compatibility

- Design-basis and destructive approvals remain mandatory in YOLO mode; each CAD batch retains its own undo/rollback boundary and requires readback.
- Stored provider credentials stay behind `ISecretStore`; remote endpoints require HTTPS and provider clients disable automatic redirects/proxies.
- MCP uses fixed-time token-hash comparison, loopback/Host/Origin validation, bounded requests, session checks, and approval independent of panel execution mode.
- Minimum runtime baseline is Rhino 8.20 with .NET 8; the default 8.21 SDK/Yak distribution requires **Rhino 8.21+**. Rhino 9 uses a separate Windows build.

### Verification boundaries

- Native Rhino 8/9 installation, viewport behavior, Grasshopper solves, drawing output, Python execution, and each advertised MCP client need recorded release UAT.
- macOS plugin distribution and native panel validation are not included; Keychain implementation alone does not establish macOS support.
- IFC4 requires the optional audited external runtime. OpenBIM review is conceptual design evidence and provides no statutory or structural certification.
- Offline benchmark fixtures exercise production workflow/domain logic without paid model calls. Their synthetic token data and local timings are not live-provider or competitor results.
- Generated PDF/PNG files and external script effects are outside CAD undo; cancellation preserves earlier committed batches.

See [CONTRIBUTING.md](CONTRIBUTING.md#release-workflow) for release evidence and [README.md](README.md#build-and-install-locally) for checksum-verified installation.
