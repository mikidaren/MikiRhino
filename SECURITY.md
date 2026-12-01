# Security policy

MikiRhino's security boundaries protect saved credentials, bind CAD actions to a document, require approval for consequential changes, and limit the optional MCP listener to the local computer. The current maintenance target is the `0.2.x` line and `main`; fixes for older versions are assessed case by case.

## Reporting a vulnerability

Use **Report a vulnerability** on the repository's [Security tab](https://github.com/mikidaren/MikiRhino/security) when private reporting is available. If that option is unavailable, open a minimal issue asking the maintainer for a private reporting channel. Keep exploit details, credentials, confidential models, and sensitive diagnostics out of public issues.

Include the affected commit/package, OS and Rhino versions, reproduction steps with a minimal synthetic file, expected/observed behavior, and likely impact. Identify any approval, document-binding, credential, network, packaging, or input-validation boundary involved. Coordinate disclosure after a fix and verification. For a leaked provider key, revoke it with the provider. For an exposed MCP token, stop the server and start a new instance before reconnecting clients.

## Credentials and provider requests

[`ISecretStore`](src/MikiRhino.Core/Security/ISecretStore.cs) keeps stored provider credentials outside JSON settings. Windows uses DPAPI with `CurrentUser` protection. [`SecretStoreFactory`](src/MikiRhino.Core/Security/SecretStoreFactory.cs) selects macOS Keychain on macOS and rejects unsupported platforms; it never silently chooses the test-only in-memory store. The macOS store is implemented, while the distributed Rhino plugin remains Windows-only.

The Keychain implementation passes writes to `/usr/bin/security` through redirected stdin, excludes the secret from process arguments, and avoids including process output in errors. Native Keychain behavior still requires macOS validation. The panel accepts write-only secret input and never receives saved keys back from the host. Run-meter diagnostics contain counters and timings rather than prompts, tool arguments, or credentials. Non-secret settings use atomic file replacement.

Remote provider endpoints require **HTTPS**. Plain HTTP is accepted only for loopback addresses. Provider clients disable automatic redirects and ambient system proxies by default. Switching a conversation to a different endpoint requires confirmation before transmitting its history. The configured provider still receives the request and selected model context; local storage does not make remote inference offline. See [endpoint validation](src/MikiRhino.Core/Security/EndpointValidator.cs) and the [network/credential invariants](docs/reference/legacy-invariants.md#5-endpoint-network--credential-security-invariants).

## Loopback MCP

The opt-in server binds only to **`127.0.0.1`**, uses an assigned local port, and exposes `/mcp`. Its [implementation](src/MikiRhino.McpServer/McpServerHost.cs) creates a random 256-bit Bearer token for each instance. It hashes candidate tokens to a fixed width and compares them with `CryptographicOperations.FixedTimeEquals`; it also validates Host, Origin when supplied, protocol/session state, request sizes, and tool arguments.

`MikiRhinoMcpStart` prints a redacted configuration. Only the native **CopyConfig** action copies the token-bearing form. Treat that clipboard content and the receiving client's configuration as credentials: keep them out of repository files and screenshots, and clear the clipboard after configuring the client. Stopping the server invalidates its sessions/token; switching the active document stops it as well.

MCP writes pass through a separate interactive `SafetyGate` and native document/transaction checks, independently of the panel's YOLO setting. Local HTTP is appropriate to the listener's loopback boundary; it is not a public HTTPS service or an OAuth server. Do not expose it through port forwarding or a public tunnel. Client transport requirements and the Claude Desktop connector boundary are documented in the [MCP guide](README.md#connect-an-external-assistant-with-mcp).

## CAD approvals, execution, and recovery

The modeling session requires explicit design-basis/scale approval and fresh geometry readback. [`SafetyGate`](src/MikiRhino.Agent/Safety/SafetyGate.cs) can automatically approve ordinary `ToolWrite` requests in YOLO mode, but **design-basis and destructive-change approvals remain non-bypassable**. Unrelated answers do not satisfy those approvals.

Tools bind the target Rhino document explicitly. Modifying CAD batches run synchronously inside an atomic undo transaction, with rollback/cleanup on failure or cancellation. Undo records do not span model calls or approval waits. External object edits invalidate pending previews; previously committed batches and manual edits remain after a later cancellation.

Miki Skills and Grasshopper scripts are executable project content. Inspect their source and external effects before approving execution. Path/schema validation and approval gates do not make arbitrary approved code a sandbox. File exports and script network/filesystem effects are outside CAD undo. Treat model output, imported definitions, and document text as untrusted input. Native approval remains the place to review the exact requested write.

## Package and release integrity

Local installation verifies SHA-256 values and the complete file inventory before replacement, checks copied bytes, rejects traversal and links/reparse points, and restores the preceding version if installation fails. Runtime packages exclude Rhino-provided assemblies and include required license notices.

The release workflow verifies a fixed SHA-256 **before executing the pinned official Yak CLI**, runs release and packaging gates, and verifies the archive sidecars. Transfer to the draft job is checked again against the combined checksum file. PR/manual runs have no release-write permission; only a matching tag push can create a draft. Checksums establish byte integrity, not a publisher signature or proof that approved code is harmless. Obtain packages and checksum files from a trusted release/build.

The optional IFC runtime is separately installed and checked against its declared files, SHA-256 provenance, geometry-kernel restrictions, and license profile. It is not part of the core plugin package. Preserve these boundaries when contributing; see [AGENTS.md](AGENTS.md) and [CONTRIBUTING.md](CONTRIBUTING.md).
