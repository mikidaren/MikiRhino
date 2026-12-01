# Spec S9-01: Magpie Bidirectional Auto-Handshake & Marketplace Bridge Contract

**Status**: Ready to Execute (Sprint 9 — Wave 1, parallel with `S9-02` & `S9-03`)  
**Branch**: `feat/s9-01-magpie-handshake-bridge` (base: `main`)  
**Dependencies**: Merged Sprint 4 (`S4-02` MCP Server) & Sprint 8 (`S8-03` Provider Presets)  
**Target PR Scope**:
- `src/MikiRhino.McpServer/` (`McpBridgeDescriptor.cs` [new], `McpBridgeDiscovery.cs` [new], `McpServerHost.cs`)
- `src/MikiRhino.Core/Configuration/` (`WorkspaceSettings.cs` [additive `AutoStartMcpBridge`], `ProviderPresets.json` / `ProviderPresets.cs` [add `MagpieGateway` preset])
- `src/MikiRhino.Providers/` (`Discovery/MagpieGatewayDiscovery.cs` [new])
- `src/MikiRhino.Host.Abstractions/Bridge/` (`MagpieBridgeContracts.cs` [new], additive `UiBridgeEnvelope.cs`)
- `src/MikiRhino.Plugin/` (`Commands/MikiRhinoMcpCommands.cs`, `UI/MikiRhinoPanel.MagpieBridge.cs` [new], `UI/MikiRhinoPanel.cs` [additive])
- `ui/` (`src/components/SettingsModal.ts`, `src/bridge/protocol.ts`, `src/bridge/hostBridge.ts`, `src/state/store.ts`, `src/i18n/en.ts`, `src/i18n/zh-CN.ts`, `tests/`)
- `docs/architecture/MAGPIE-BRIDGE.md` [new]
- `tests/MikiRhino.McpServer.Tests/McpBridgeDiscoveryTests.cs`, `tests/MikiRhino.Providers.Tests/MagpieGatewayDiscoveryTests.cs`, `tests/MikiRhino.Host.Tests/MagpieBridgeCodecTests.cs`

---

## 1. Objective

Make **Magpie <-> MikiRhino** work together out of the box with zero manual port/token copying, while defining the clean architectural contract for replacing legacy `mikidaren/Magpie-Rhino` (0.3.4/0.4.2) with a thin Magpie Marketplace bridge adapter pointing directly to MikiRhino:
1. **Inbound Auto-Discovery (`mcp-bridge.json`)**: When MikiRhino's built-in loopback MCP bridge runs (manually or via optional auto-start on Rhino launch), it writes an atomic, current-user-ACL-protected discovery descriptor so Magpie or a thin `Magpie-Rhino` Marketplace plugin immediately discovers the live loopback endpoint, active Rhino document, PID, and Bearer token.
2. **Outbound Magpie Gateway Integration**: First-class `Magpie Gateway (Local)` preset in `ProviderPresets` + `MagpieGatewayDiscovery` probing the running local Magpie service to sync available models / model groups without exposing any credentials.
3. **Architecture Contract (`docs/architecture/MAGPIE-BRIDGE.md`)**: Complete specification enabling `mikidaren/Magpie-Rhino` to drop legacy CAD/OpenBIM duplication and operate purely as a Magpie Marketplace bridge forwarding directly to MikiRhino.

---

## 2. Out of Scope & Architectural Redlines

- **NEVER leak the MCP Bearer token into WebView / `UiBridgeEnvelope` / logs / `SettingsSummary`!** The UI bridge receives ONLY sanitized metadata (`Running`, `AutoStart`, `EndpointUrl`, `ActiveDocumentName`, `Pid`) via `McpBridgeStatus`.
- **Loopback-Only & User-Only ACL**:
  - `McpBridgeDiscovery` MUST reject non-loopback `endpointUrl` (`127.0.0.1` / `localhost` / `[::1]` only);
  - Refuse symlinks / reparse points along the directory and target file path;
  - Write atomically (`temp` -> `File.Move(overwrite: true)`) and lock permissions strictly to the **current user** (Windows `FileSecurity` removing inheritance & granting `FullControl` only to `WindowsIdentity.GetCurrent().User`; Unix `0600`).
- **Default Safe Behavior**: `WorkspaceSettings.AutoStartMcpBridge` defaults to `false` so zero surprise background HTTP listeners open until opted-in or started via `MikiRhinoMcpStart`.
- **Minimal Conflict Discipline**: Isolate new logic in `McpBridgeDiscovery.cs`, `MagpieGatewayDiscovery.cs`, `MagpieBridgeContracts.cs`, and `MikiRhinoPanel.MagpieBridge.cs`; keep shared edits (`WorkspaceSettings.cs`, `UiBridgeEnvelope.cs`, `MikiRhinoPanel.cs`, `SettingsModal.ts`, `protocol.ts`, `hostBridge.ts`, `store.ts`, `en.ts`, `zh-CN.ts`) strictly additive.

---

## 3. Exact Contracts & Component Specifications

### 3.1 Loopback Discovery Descriptor (`McpBridgeDescriptor.cs` & `McpBridgeDiscovery.cs`)
- Default path: `%APPDATA%\MikiRhino\mcp-bridge.json` on Windows (`~/.config/miki-rhino/mcp-bridge.json` elsewhere; path injectable for deterministic tests).
- Schema v1 JSON (`McpBridgeDescriptor`):
  - `int SchemaVersion` (`1`)
  - `string Product` (`"MikiRhino"`)
  - `string Version`
  - `int Pid` (`Environment.ProcessId`)
  - `string RhinoVersion` (`"8.30"` / `"9.0"` / runtime string)
  - `string EndpointUrl` (`"http://127.0.0.1:<port>/mcp"`)
  - `string AuthScheme` (`"Bearer"`)
  - `string Token`
  - `string ActiveDocumentName`
  - `uint ActiveDocumentSerial`
  - `IReadOnlyList<string> Capabilities` (e.g., `["cad", "site", "grasshopper", "openbim", "analysis", "drawing", "options"]`)
  - `DateTimeOffset UpdatedAtUtc`
- Operations:
  - `Write(McpBridgeDescriptor descriptor, string? path = null)`: validates loopback URL & positive PID/non-empty token -> verifies non-reparse parent dir -> atomic write with user-only ACL.
  - `TryReadLive(string? path = null, Func<int, bool>? isPidAlive = null)`: reads safely without following symlinks, validates `SchemaVersion == 1` & loopback URL & live PID (returns `null` for stale dead-PID descriptors).
  - `Clear(int? onlyIfPid = null, string? path = null)`: deletes `mcp-bridge.json` cleanly when stopped/unloaded (only removing if owned by current PID when `onlyIfPid` specified).

### 3.2 Native Host Bridge Lifecycle (`MikiRhinoMcpCommands.cs` & `MikiRhinoPanel.MagpieBridge.cs`)
- `MikiRhinoMcpStart` / `NativeMcpServer`:
  - On start -> writes `mcp-bridge.json` via `McpBridgeDiscovery`.
  - Subscribes cleanly to `RhinoDoc.ActiveDocumentChanged` (while running) -> refreshes `ActiveDocumentName` & `ActiveDocumentSerial` inside `mcp-bridge.json`.
  - On `MikiRhinoMcpStop` / AppDomain unload / dispose -> removes `mcp-bridge.json` cleanly (never throwing during shutdown).
- `WorkspaceSettings.AutoStartMcpBridge` (`bool`, default `false`):
  - When toggled on in `SettingsModal` (via `SetMcpBridgeAutoStartRequest` / `StartMcpBridgeRequest` / `StopMcpBridgeRequest` in `MagpieBridgeContracts.cs`), starts/stops `NativeMcpServer` cleanly and emits `McpBridgeStatusUpdatedEvent` (`{ Running, AutoStart, EndpointUrl?, ActiveDocumentName?, Pid? }`, NEVER containing `Token`!).

### 3.3 Outbound Magpie Gateway Preset & Discovery (`ProviderPresets` & `MagpieGatewayDiscovery.cs`)
- Add **`Magpie Gateway (Local)`** to `ProviderPresets.json`:
  - `id`: `"magpie-gateway"`, `label`: `"Magpie Gateway (Local)"`, `labelZh`: `"Magpie 网关（本机）"`, `providerKind`: `"MagpieGateway"`, `defaultBaseUrl`: `"http://127.0.0.1:8787/v1"`, `suggestedModelId`: `"default"`, `requiresApiKey`: `false`.
- `MagpieGatewayDiscovery.ProbeAsync(string? baseUrl, HttpMessageInvoker? http = null, CancellationToken ct = default)`:
  - Validates loopback/HTTPS policy via `EndpointValidator`;
  - Queries `<baseUrl>/models` (with bounded 2s timeout & max 1 MB JSON body cap);
  - Parses standard OpenAI `/models` list plus optional Magpie `group` / `strategy` metadata fields if present -> returns `MagpieGatewayProbeResult(bool Reachable, string NormalizedBaseUrl, IReadOnlyList<MagpieDiscoveredModel> Models, string? ErrorKey)`.

### 3.4 Bridge Contract Documentation (`docs/architecture/MAGPIE-BRIDGE.md`)
Document the exact handshake protocol so `mikidaren/Magpie-Rhino` can be rebuilt as a ultra-clean thin Magpie Marketplace plugin:
1. Discovery lookup order (`%APPDATA%\MikiRhino\mcp-bridge.json`, PID liveness check);
2. MCP Streamable HTTP handshake (`Authorization: Bearer <token>`, `initialize`, `tools/list`, `tools/call`);
3. Active document switching & approval semantics (`SafetyGate` stays enforced inside MikiRhino);
4. UX behavior when MikiRhino is not installed / Rhino was not launched with MikiRhino (clear install guidance pointing to `mikidaren/MikiRhino` releases / Yak `miki-rhino`).

---

## 4. Required Automated Tests

1. `tests/MikiRhino.McpServer.Tests/McpBridgeDiscoveryTests.cs`:
   - Atomic write + readback round-trip; rejects non-loopback URLs; ignores stale dead-PID descriptor; removes only own-PID descriptor on `Clear`; verifies Windows current-user ACL / Unix `0600` permissions; refuses symlink target.
2. `tests/MikiRhino.Providers.Tests/MagpieGatewayDiscoveryTests.cs`:
   - Parses loopback mock `/v1/models` with Magpie group metadata cleanly; enforces timeout/body caps; rejects unsafe non-HTTPS/non-loopback auto-probe targets; verifies `ProviderPresets.All` includes `magpie-gateway`.
3. `tests/MikiRhino.Host.Tests/MagpieBridgeCodecTests.cs`:
   - `UiBridgeCodec` round-trips `SetMcpBridgeRequest`, `McpBridgeStatusEvent`, and `HydratedEvent` / `SaveSettingsRequest` with `AutoStartMcpBridge`; asserts `McpBridgeStatusEvent` schema has NO `token` property (rejecting unmapped/token injection cleanly).
4. `ui/tests/`: updates/verifies `SettingsModal` Magpie preset + bridge auto-start toggle + `100%` `en`/`zh-CN` key parity.

---

## 5. Definition of Done

```bash
cd ui && npm ci && npm run typecheck && npm test && npm run build && cd ..
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh8 --no-restore
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh9 --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
```
Zero warnings, zero errors on `rh8` & `rh9`, Ubuntu + Windows CI green, single-file UI gzip `< 200 KB`.
