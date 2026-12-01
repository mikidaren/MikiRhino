# Magpie ↔ MikiRhino bridge contract

This document defines the S9-01 adapter boundary for a thin Magpie Marketplace plugin, including a replacement for the legacy `mikidaren/Magpie-Rhino` CAD implementation. MikiRhino owns Rhino document binding, tools, previews, transactions and approval. Magpie owns its model gateway and its client experience. The Marketplace adapter discovers and calls MikiRhino; it does not load a second CAD tool host or bypass the native safety gate.

## 1. Two independent directions

| Direction | Discovery | Credential boundary |
| --- | --- | --- |
| Magpie → Rhino tools | Current-user `mcp-bridge.json`, then authenticated MCP Streamable HTTP | Only the native adapter reads the descriptor's bearer. It goes directly into the HTTP Authorization header. |
| Rhino → Magpie models | `Magpie Gateway (Local)` preset, then `GET /v1/models` | Discovery sends no credentials. Model completions use the existing Magpie/OpenAI-compatible provider. |

MCP is opt-in. `WorkspaceSettings.AutoStartMcpBridge` defaults to `false`; loading MikiRhino alone does not open a listener. The setting is persisted atomically with the other workspace settings. Enabling it starts the bridge when a document is available and on subsequent Rhino launches. MikiRhino loads at Rhino startup so the option also works when its panel has never been opened. With no active document, it waits for document activation.

The Settings dialog also has **Start bridge** and **Stop bridge** actions. These control this run independently of the saved startup preference. Turning the auto-start setting off stops the current bridge. Closing the panel does not shut down the separate native bridge. `MikiRhinoMcpStart` and `MikiRhinoMcpStop` remain available as Rhino commands.

## 2. Inbound discovery

### Lookup and validation

1. On Windows, check `%APPDATA%\MikiRhino\mcp-bridge.json` under the current account. On other platforms, use `~/.config/miki-rhino/mcp-bridge.json`. The second path is a discovery-library contract, not a claim that the Windows Rhino plugin is distributed for macOS.
2. Inspect **every path component**, including the target. Reject symbolic links, junctions and other reparse points, including dangling links. Do not search other accounts or scan arbitrary ports. Tests may supply an explicit path.
3. Require a regular JSON file no larger than 64 KiB, schema version `1`, product `MikiRhino`, auth scheme `Bearer`, positive PID and a nonempty bearer without whitespace or control characters. Reject missing, duplicate or unknown top-level fields.
4. Require the permissions below. Reject permissive descriptors instead of accepting credentials from an untrusted file.
5. Validate the URL before opening a connection: only the literal hosts `127.0.0.1`, `localhost` and `[::1]` are accepted. Numeric abbreviations, other `127/8` addresses, mapped IPv6 aliases and remote HTTPS endpoints are not local discovery targets. User info, queries, fragments, backslashes and control characters are forbidden.
6. Check PID liveness. A dead-PID descriptor returns no endpoint and is removed only if the stored PID and token still match. Publication and compare-and-clear use a bounded cross-process mutex for the canonical path, so a newer Rhino instance's descriptor is preserved.
7. Complete the MCP handshake. A live PID alone does not authenticate a server or guarantee an open port; a failed handshake means discovery must be retried from disk. Never reuse a token from a prior descriptor after a mismatch or restart.

There is one descriptor per user. If several Rhino processes run bridges, the most recent successful publication is discoverable. Each instance removes only its own matching publication when stopping. The protocol does not select among several documents/processes or provide an account-wide process registry.

### Schema v1

JSON uses camelCase. The bearer below is a placeholder, never a value to paste into a model prompt or a UI status message.

```json
{
  "schemaVersion": 1,
  "product": "MikiRhino",
  "version": "0.2.0.0",
  "pid": 1234,
  "rhinoVersion": "8.30.0.0",
  "endpointUrl": "http://127.0.0.1:54321/mcp",
  "authScheme": "Bearer",
  "token": "<native-only bearer>",
  "activeDocumentName": "Tower.3dm",
  "activeDocumentSerial": 42,
  "capabilities": ["cad", "site", "grasshopper", "openbim", "analysis", "drawing", "options"],
  "updatedAtUtc": "2026-01-01T00:00:00+00:00"
}
```

| Field | Type | Meaning |
| --- | --- | --- |
| `schemaVersion` | integer | Exactly `1`. |
| `product` | string | Exactly `MikiRhino`. |
| `version` | string | Running plugin assembly version. |
| `pid` | positive integer | Rhino process ID. |
| `rhinoVersion` | string | Native runtime version. |
| `endpointUrl` | string | Current authenticated MCP endpoint; the built-in listener uses `http://127.0.0.1:<ephemeral-port>/mcp`. |
| `authScheme` | string | Exactly `Bearer`. |
| `token` | string | Random 256-bit listener credential, regenerated when the server is rebound or restarted. |
| `activeDocumentName` | string | Current document display name, not an implicit authority to modify it. |
| `activeDocumentSerial` | unsigned integer | Explicit native Rhino document identity bound to this listener. |
| `capabilities` | array of strings | Broad supported tool domains. Use `tools/list` for the authoritative callable schema. |
| `updatedAtUtc` | timestamp | Time of the last atomic publication. |

### Private atomic publication

The native server writes an unpredictable temporary file in the same directory and atomically replaces the descriptor with `File.Move(overwrite: true)`. Permissions are established **at file creation**, before any bearer bytes are written. The stream is flushed to disk before replacement, and failed temporary files are cleaned up. On Windows, an access-denied or sharing-conflict result from that move invokes `SetFileInformationByHandle(FileRenameInfoEx)` with only `FILE_RENAME_REPLACE_IF_EXISTS | FILE_RENAME_POSIX_SEMANTICS`. This [Windows rename operation](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/ntifs/ns-ntifs-_file_rename_information) preserves open readers on the complete old generation while new readers open the new generation. It renames the private temporary file itself and retains its DACL; it never deletes the destination first, copies over it, preserves a permissive destination DACL, or ignores read-only attributes. Unsupported filesystems and denied operations fail closed. Failure diagnostics contain only a fixed stage identifier and numeric error code, without a path, bearer or native inner exception.

On Windows, the temporary file has a protected DACL, no inherited access rules, the current `WindowsIdentity` SID as owner, and exactly one Allow ACE granting that SID `FullControl`. On Unix, creation mode is `0600`. Readback validates these permissions. The named cross-process mutex contains only a path hash, no document data or credential; its wait is bounded to two seconds.

Normal stop/disposal removes discovery synchronously before waiting for in-flight operations to finish. Plugin shutdown, AppDomain unload and process exit attempt cleanup without blocking the Rhino UI on an asynchronous approval. A crash can leave a file; the next reader validates the PID and removes a matching stale descriptor. No bearer is printed by the native status command, exception messages, status events or diagnostic `ToString()`.

The descriptor is an intentionally credential-bearing file within the current account's trust boundary. Same-account native processes that can read it can request MCP operations. Other-account access is denied by the file permissions. The adapter must retain this boundary: no telemetry, frontend state, logs, chat attachments or prompt context may contain the descriptor or its bearer.

## 3. MCP Streamable HTTP handshake

The server implements MCP protocol version **`2025-03-26`** using JSON responses. Disable automatic redirects, ambient HTTP proxies and cookies in the adapter. Connect to the descriptor's exact endpoint. Include these headers on POST requests:

```http
Authorization: Bearer <native-only bearer>
Content-Type: application/json
Accept: application/json, text/event-stream
MCP-Protocol-Version: 2025-03-26
```

The `Host` header must match the endpoint's authority. A supplied `Origin` must match the same origin. The native adapter can omit `Origin`; a browser should not be used as the credential-bearing transport.

### Initialize

Do not send a session header on the initial request:

```json
{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"magpie-mikirhino-bridge","version":"1.0.0"}}}
```

Require a successful JSON-RPC result and retain the returned HTTP `Mcp-Session-Id` header in native memory. Verify the negotiated protocol version and server name `miki-rhino`. Subsequent requests include `Mcp-Session-Id`. Then send:

```json
{"jsonrpc":"2.0","method":"notifications/initialized"}
```

Notifications are acknowledged with HTTP 202. Now enumerate the current tools:

```json
{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}
```

Forward a call using its exact advertised input schema:

```json
{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"get_scene_summary","arguments":{}}}
```

Treat tool results, structured errors and native approval outcomes as authoritative. Do not claim a write succeeded merely because a request was sent. To cancel an in-flight request, send `notifications/cancelled` with `params.requestId` matching the request ID. HTTP disconnection alone is not MCP cancellation. To close a session, send authenticated HTTP DELETE with `Mcp-Session-Id`. GET/SSE subscriptions are not provided by this JSON-response implementation.

HTTP 401 indicates a missing or stale bearer. HTTP 404 with an old session indicates that initialization must be repeated. HTTP 403 indicates an origin/authority mismatch. Read the descriptor again and establish a new session; never follow a redirect or substitute a remote address. Bound retries and present a reconnect action if Rhino is unavailable.

## 4. Document changes, approval and recovery

A listener is explicitly bound to one Rhino document serial. When the active document changes, MikiRhino retires that listener, cancels its requests and pending approvals, clears its discovery file, disposes the old host, and creates a fresh host for the latest active document. The new descriptor contains a new endpoint and bearer with the new serial. If there is temporarily no active document, no listener is advertised; activation can start the next binding. Save/rename notifications refresh the document name by atomic replacement.

The adapter must rediscover and reinitialize after this transition. Keep any UI document label paired with the same descriptor generation. Do not automatically retry modifying calls after a disconnect: first inspect the target document and recover from the authoritative state. Previously committed batches remain committed; cancellation does not undo earlier successful work or manual edits.

MikiRhino keeps `SafetyGate` and the existing transaction rules inside the native process. External modifying operations show a modeless Rhino approval with the bound document identity and exact arguments. Design-basis and destructive-change gates remain non-bypassable. Document/object changes invalidate pending work; every modifying batch uses its explicit atomic Undo transaction, and no Undo record spans network latency or approval waiting. Marketplace settings cannot grant a second route around these checks. Core tools run through `ICadHost`/RhinoCommon without reflection into RhinoAI or `_MCPStart`.

## 5. Outbound Magpie Gateway

The provider preset is:

| Setting | Value |
| --- | --- |
| Preset ID | `magpie-gateway` |
| English label | `Magpie Gateway (Local)` |
| Chinese label | `Magpie 网关（本机）` |
| Provider kind | `MagpieGateway` |
| Base URL | `http://127.0.0.1:8787/v1` |
| Suggested model | `default` |
| API key required | `false` |

`MagpieGatewayDiscovery.ProbeAsync` uses the existing endpoint normalization rules, then enforces the stricter local discovery host allowlist. A root URL becomes `/v1`; an explicit custom path prefix is preserved. It requests `<normalized-base>/models`, using no authorization header, no system proxy, no cookies and no redirects. The two-second deadline covers both headers and body. Content-Length and streaming reads both enforce a maximum of 1 MiB, with bounded JSON depth and at most 4,096 models.

The accepted response is the standard OpenAI model list, with optional string `group` and `strategy` fields on each model:

```json
{"object":"list","data":[{"id":"default","group":"architecture","strategy":"fallback"},{"id":"direct-model"}]}
```

IDs must be nonempty and unique. IDs, groups and strategies are bounded to 256 characters and must not contain control characters. Extra standard OpenAI fields are ignored; malformed supported fields fail the probe. Discovery returns only selected model metadata and a local error key, never raw response text or headers. The injected `HttpMessageInvoker` overload is a test/native transport seam; production uses the hardened transport.

The Settings dialog probes when this preset is chosen and offers an explicit discovery button. Saving or refreshing a saved Magpie provider synchronizes the model list. Model groups and strategies remain available in the displayed choices; their exact IDs are retained for requests. Model discovery does not send conversation history or reuse a provider API key. The existing endpoint-switch approval still controls subsequent history transmission for actual model requests.

| Error key | Meaning |
| --- | --- |
| `magpie.unsafeEndpoint` | The URL is outside the local discovery policy. |
| `magpie.unreachable` | Connection failed or the HTTP result was unsuccessful, including redirects. |
| `magpie.timeout` | The two-second deadline expired. |
| `magpie.responseTooLarge` | The response exceeded 1 MiB. |
| `magpie.invalidResponse` | The JSON or model metadata was malformed. |

All settings, status and errors have English and Simplified Chinese translations.

## 6. Frontend boundary

`McpBridgeStatus` and the flattened `mcpBridgeStatusUpdated` event allow only `running`, `autoStart`, optional `endpointUrl`, optional `activeDocumentName`, and optional `pid`. A running status requires a local endpoint and PID. Neither the status nor `SettingsSummary` can carry a bearer, auth header or descriptor object. Both the C# codec and TypeScript decoder reject unknown/token-bearing fields, including a nested status in `hydrated`. The reducer copies only the allowed fields.

Requests are `setMcpBridgeAutoStart { autoStart }`, `startMcpBridge {}`, `stopMcpBridge {}` and `probeMagpieGateway { baseUrl? }`. The S9-01 short aliases `setMcpBridge` and `mcpBridgeStatus` are also accepted. `saveSettings` accepts optional `autoStartMcpBridge`, and hydration returns that saved preference in `settingsSummary`, plus the current sanitized `mcpBridge` status. `magpieGatewayProbed` is correlated to its probe request ID so late replies cannot overwrite a newer input.

The WebView does not read discovery files or make network requests. The API-key password input is never copied into a gateway discovery request. Rendering uses text nodes for document names and remote model metadata.

## 7. Marketplace adapter responsibilities and installation UX

The thin adapter needs only a native descriptor reader/validator, hardened loopback MCP client, session reconnect logic, tool-schema forwarding and clear connection status. It must remove the legacy duplicate CAD/OpenBIM server implementation and avoid adding another listener, geometry interpreter or approval system. This specification implements the MikiRhino side; it does not modify or publish the separate `Magpie-Rhino` repository or Marketplace package.

When no valid descriptor is available, show these distinct next steps:

1. **MikiRhino missing:** install from [MikiRhino releases](https://github.com/mikidaren/MikiRhino/releases), or install the Yak package `miki-rhino` through Rhino's PackageManager, then restart Rhino.
2. **Rhino not running or the plugin unavailable:** launch supported Rhino with MikiRhino enabled and open a document.
3. **Bridge stopped:** run `MikiRhinoMcpStart` or enable/start the bridge in MikiRhino Settings. The default is deliberately off.
4. **Permission/schema/handshake failure:** ask the user to stop and restart the bridge in Rhino, then retry discovery. Do not display the file contents, relax its ACL or ask the user to paste the bearer into chat.

If only outbound model discovery fails, ask the user to start Magpie Gateway and confirm its local port. That failure does not imply the inbound Rhino MCP bridge has failed.

## 8. Verification and native boundaries

Automated tests cover atomic publication/readback, strict endpoint rejection, stale-PID cleanup, matching-process removal, target/ancestor links, Unix mode and Windows protected owner-only ACLs, complete-file visibility during replacement, retirement while approval is pending, credential rotation on a new document binding, gateway deadlines/body caps/redirect rejection, model groups, settings persistence, closed C#/TypeScript schemas and bilingual UI behavior.

Linux tests do not prove native Rhino startup timing, Eto delivery, document switching or Windows ACL behavior. Windows CI must execute its actual ACL branch. Before release, smoke-test Rhino 8 and 9: enable auto-start and restart with the panel closed; discover and initialize from the native adapter; switch documents during an approval and confirm the old write cannot execute; verify the new descriptor's serial/name and new session; stop/unload and confirm file removal; then test local Magpie model groups with the running gateway. Record those observations separately from unit/contract test results.
