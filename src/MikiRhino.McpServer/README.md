# Embedded MCP server

`MikiRhinoMcpStart` explicitly starts a server bound to the current Rhino document.
The default listener is `http://127.0.0.1:<ephemeral-port>/mcp`; the server never
starts during plugin load. The command prints a masked `mcpServers` configuration.
Choose its **CopyConfig** option to copy the complete configuration, including the
Bearer credential, to the native clipboard. The credential changes on each server
start and is never written to settings, the WebView, or command history.

Use a client that supports Streamable HTTP URLs and custom Authorization headers.
The snippet uses the common `mcpServers` / `url` / `headers` shape; individual
clients may require importing those fields through their own settings UI. A stdio
configuration or a remote service without access to this computer's loopback
interface cannot connect directly. Live client compatibility remains a Rhino UAT
check; compilation and HTTP contract tests do not establish it.

`MikiRhinoMcpStop`, plugin shutdown, or switching the active document stops the
listener and cancels pending operations. Approvals appear in a modeless native
window with the exact tool name and arguments. Closing that window declines the
operation. After an approval has established a document preview checkpoint,
external object or unit changes also stop the server so a pending approval cannot
apply to changed geometry; restart explicitly to evaluate the updated document.

## Safety and dispatch

All tools come from the existing in-process registry, including installed validated
skills and the optional IFC tool when available. Arguments are schema-validated.
Every tool marked `!ReadOnly || Destructive` passes through `ISafetyGate`, including
geometry-read-only IFC file exports. By default these approvals are non-bypassable
by a supplied gate's YOLO mode. `RequireApprovalForWrites=false` permits the supplied
gate's ordinary `ToolWrite` policy; it still calls the gate, and destructive tools
always require its non-bypassable approval. Native commands expose no auto-approve
switch and use an independent interactive gate.

Each call retains the document serial captured at server start. Native registry
dispatch rechecks that document on Rhino's UI thread and owns each synchronous
Undo transaction. The MCP transport never opens an Undo record and never retains
one while waiting for approval. Tool execution is serialized across MCP sessions.

## Transport contract

The implementation follows the version-specific
[MCP 2025-03-26 transport](https://modelcontextprotocol.io/specification/2025-03-26/basic/transports),
[lifecycle](https://modelcontextprotocol.io/specification/2025-03-26/basic/lifecycle),
and [cancellation](https://modelcontextprotocol.io/specification/2025-03-26/basic/utilities/cancellation)
specifications:

- `initialize` negotiates `2025-03-26` and returns a random `Mcp-Session-Id`.
  Subsequent requests require that session ID; send `notifications/initialized`
  before tool requests. `ping`, `tools/list`, and `tools/call` are supported.
- POST requires `application/json` and both `application/json` and
  `text/event-stream` in Accept. JSON responses, notification/response-only `202`,
  and March 2025 JSON-RPC batches are supported. Initialization cannot be batched.
- GET returns `405` because this server does not offer an optional SSE stream.
  DELETE terminates a session. An absent session returns `400`; an unknown or
  deleted session returns `404`.
- Responses carry `MCP-Protocol-Version: 2025-03-26`. A different supplied request
  version is rejected. The request header may be omitted because the March 2025
  specification predates the later requirement to send it.
- `notifications/cancelled` cancels an in-progress request only within its own
  session. A disconnected HTTP client alone does not cancel an operation.
- Every `/mcp` request is authenticated. A 256-bit random credential is checked
  using SHA-256 to equalize comparison width and `FixedTimeEquals`. Host must match
  the actual numeric loopback authority; Origin, when supplied, must exactly match
  that HTTP origin. No CORS access is granted.
- HTTP/1.1 Content-Length and chunked bodies are supported. Ambiguous framing,
  duplicate security headers, unsupported content encodings, Expect, and chunk
  trailers are rejected. Each response closes its connection.

Defaults bound headers/chunk metadata to 16 KiB, JSON bodies to 1 MiB, JSON depth to
32, batches to 32 messages, connections to 32, sessions to 32, header reads to ten
seconds, and requests (including approval) to two minutes. Excess connections are
closed and excess sessions receive `503`; clients should DELETE sessions they no
longer need. Shutdown cancels active work and allows a two-second drain before
closing remaining sockets. A registry must honor its cancellation token: the host
can bound networking shutdown but cannot forcibly terminate arbitrary in-process
code that ignores cancellation. Existing native tools retain their own safe
transaction cleanup.

The runtime project uses only the .NET 8 BCL plus existing MikiRhino projects;
there are no ASP.NET, RhinoCommon, or new third-party runtime dependencies.
